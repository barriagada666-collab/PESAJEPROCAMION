using System.Diagnostics;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using Microsoft.Win32;

namespace PesajeProCamion.Hardware.Scale;

public enum ComPortAvailability
{
    Unknown,
    Available,
    OwnedByCurrentApp,
    InUseByOtherProcess,
    NotPresent
}

public sealed record ComPortEntry(
    int PortNumber,
    string PortName,
    string FriendlyName,
    string DriverService,
    bool IsPresent,
    ComPortAvailability Availability,
    string Detail);

public sealed record ComPortReport(
    IReadOnlyList<ComPortEntry> PresentPorts,
    IReadOnlyList<int> PhantomComDbNumbers,
    IReadOnlyList<string> ConflictingProcesses,
    string SummaryText);

/// <summary>Diagnóstico no destructivo de puertos COM en Windows (SERIALCOMM, PnP Enum, ComDB y procesos activos).</summary>
public static class ComPortDiagnostics
{
    private static readonly string[] KnownSerialProcessNames =
    [
        "PesajeProCamion.App",
        "WeighMaster",
        "WMGestion",
        "putty",
        "ttermpro",
        "teraterm",
        "hercules",
        "realterm",
        "hypertrm",
        "CoolTerm",
        "SerialPortMonitor"
    ];

    public static string FormatPortName(int comNumber)
        => string.Create(CultureInfo.InvariantCulture, $"COM{Math.Clamp(comNumber, 1, 256)}");

    public static int? TryParsePortNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string upper = raw.Trim().ToUpperInvariant();
        int idx = upper.IndexOf("COM", StringComparison.Ordinal);
        if (idx < 0)
        {
            return null;
        }

        int pos = idx + 3;
        int end = pos;
        while (end < upper.Length && char.IsAsciiDigit(upper[end]))
        {
            end++;
        }

        return end > pos && int.TryParse(upper[pos..end], NumberStyles.None, CultureInfo.InvariantCulture, out int num) && num is >= 1 and <= 256
            ? num
            : null;
    }

    public static IReadOnlyList<string> FindConflictingProcesses(bool excludeCurrentPid = true)
    {
        int myPid = Environment.ProcessId;
        var found = new List<string>();
        try
        {
            foreach (Process proc in Process.GetProcesses())
            {
                try
                {
                    if (excludeCurrentPid && proc.Id == myPid)
                    {
                        continue;
                    }

                    string name = proc.ProcessName;
                    if (KnownSerialProcessNames.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                    {
                        found.Add($"{name} (PID {proc.Id})");
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // Proceso terminado o sin permisos de consulta
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Sin enumeración de procesos disponible
        }

        return found;
    }

    public static ComPortReport InspectAllPorts(string? ownedPortName = null, bool probeOpen = false)
    {
        string[] rawNames = SerialPort.GetPortNames();
        var presentNames = rawNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => TryParsePortNumber(n) ?? int.MaxValue)
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Dictionary<string, (string FriendlyName, string Service)> pnpMap = ReadWindowsPnpComMetadata();
        var entries = new List<ComPortEntry>(presentNames.Count);

        foreach (string port in presentNames)
        {
            int num = TryParsePortNumber(port) ?? 0;
            (string friendly, string service) = pnpMap.TryGetValue(port, out (string FriendlyName, string Service) meta)
                ? meta
                : (port, string.Empty);

            ComPortAvailability avail = ComPortAvailability.Unknown;
            string detail = "Detectado en Windows";

            if (!string.IsNullOrWhiteSpace(ownedPortName) && port.Equals(ownedPortName, StringComparison.OrdinalIgnoreCase))
            {
                avail = ComPortAvailability.OwnedByCurrentApp;
                detail = "Abierto actualmente por esta aplicación";
            }
            else if (probeOpen)
            {
                (avail, detail) = ProbeSinglePort(port);
            }

            entries.Add(new ComPortEntry(num, port, friendly, service, IsPresent: true, avail, detail));
        }

        IReadOnlyList<int> phantoms = ReadPhantomComDbNumbers(presentNames);
        IReadOnlyList<string> procs = FindConflictingProcesses(excludeCurrentPid: true);

        var sb = new StringBuilder();
        sb.AppendLine($"Puertos presentes en Windows: {(entries.Count == 0 ? "Ninguno" : string.Join(", ", entries.Select(e => e.PortName)))}");
        foreach (ComPortEntry e in entries)
        {
            string svcTag = string.IsNullOrWhiteSpace(e.DriverService) ? string.Empty : $" [{e.DriverService}]";
            sb.AppendLine($"  • {e.PortName}: {e.FriendlyName}{svcTag} -> {e.Detail}");
        }
        if (phantoms.Count > 0)
        {
            sb.AppendLine($"  • ComDB Windows marcados 'en uso' sin hardware conectado (fantasmas en devmgmt): {string.Join(", ", phantoms.Select(FormatPortName))}");
        }
        if (procs.Count > 0)
        {
            sb.AppendLine($"  • Procesos activos relacionados con báscula/serial: {string.Join(", ", procs)}");
        }

        return new ComPortReport(entries, phantoms, procs, sb.ToString().TrimEnd());
    }

    public static string DiagnoseOpenFailure(string portName, string rawError, string? ownedPortName = null)
    {
        ComPortReport report = InspectAllPorts(ownedPortName, probeOpen: false);
        var details = new StringBuilder();
        details.Append(rawError);

        if (report.ConflictingProcesses.Count > 0)
        {
            details.Append($" | Procesos activos posibles bloqueando {portName}: {string.Join(", ", report.ConflictingProcesses)}");
        }

        List<string> others = report.PresentPorts
            .Where(p => !p.PortName.Equals(portName, StringComparison.OrdinalIgnoreCase))
            .Select(p => string.IsNullOrWhiteSpace(p.FriendlyName) ? p.PortName : $"{p.PortName} ({p.FriendlyName})")
            .ToList();
        if (others.Count > 0)
        {
            details.Append($" | Otros puertos detectados: {string.Join(", ", others)}");
        }
        else if (report.PresentPorts.Count == 0)
        {
            details.Append(" | Windows no detecta puertos COM activos en SERIALCOMM");
        }

        if (report.PhantomComDbNumbers.Count > 0)
        {
            details.Append($" | ComDB devmgmt con puertos en uso no presentes: {string.Join(", ", report.PhantomComDbNumbers.Select(FormatPortName))}");
        }

        return details.ToString();
    }

    private static (ComPortAvailability Availability, string Detail) ProbeSinglePort(string portName)
    {
        try
        {
            using var test = new SerialPort(portName, 9600, Parity.None, 8, StopBits.One)
            {
                ReadTimeout = 60,
                WriteTimeout = 60
            };
            test.Open();
            test.Close();
            return (ComPortAvailability.Available, "Disponible (libre para conectar)");
        }
        catch (UnauthorizedAccessException)
        {
            return (ComPortAvailability.InUseByOtherProcess, "EN USO / Acceso denegado por otro proceso o driver");
        }
        catch (IOException ex)
        {
            return (ComPortAvailability.Unknown, $"Error de E/S driver: {ex.Message}");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return (ComPortAvailability.Unknown, ex.Message);
        }
    }

    private static Dictionary<string, (string FriendlyName, string Service)> ReadWindowsPnpComMetadata()
    {
        var map = new Dictionary<string, (string FriendlyName, string Service)>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows())
        {
            return map;
        }

        try
        {
            using RegistryKey? enumKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum");
            if (enumKey is null)
            {
                return map;
            }

            foreach (string busName in enumKey.GetSubKeyNames())
            {
                using RegistryKey? busKey = SafeOpenSubKey(enumKey, busName);
                if (busKey is null) continue;

                foreach (string devName in busKey.GetSubKeyNames())
                {
                    using RegistryKey? devKey = SafeOpenSubKey(busKey, devName);
                    if (devKey is null) continue;

                    foreach (string instName in devKey.GetSubKeyNames())
                    {
                        using RegistryKey? instKey = SafeOpenSubKey(devKey, instName);
                        if (instKey is null) continue;

                        string? classGuid = instKey.GetValue("ClassGUID") as string;
                        string? friendly = instKey.GetValue("FriendlyName") as string;
                        bool isPortsClass = string.Equals(classGuid, "{4d36e978-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase);
                        if (!isPortsClass && (friendly is null || !friendly.Contains("(COM", StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }

                        using RegistryKey? paramKey = SafeOpenSubKey(instKey, "Device Parameters");
                        string? portName = (paramKey?.GetValue("PortName") as string)?.Trim();
                        if (string.IsNullOrWhiteSpace(portName) && friendly is not null)
                        {
                            int? parsed = TryParsePortNumber(friendly);
                            if (parsed.HasValue) portName = FormatPortName(parsed.Value);
                        }
                        if (string.IsNullOrWhiteSpace(portName))
                        {
                            continue;
                        }

                        string service = (instKey.GetValue("Service") as string)?.Trim() ?? string.Empty;
                        map[portName] = (string.IsNullOrWhiteSpace(friendly) ? portName : friendly.Trim(), service);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Acceso restringido al registro HKLM
        }

        return map;
    }

    private static IReadOnlyList<int> ReadPhantomComDbNumbers(IReadOnlyCollection<string> presentPorts)
    {
        var phantoms = new List<int>();
        if (!OperatingSystem.IsWindows())
        {
            return phantoms;
        }

        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\COM Name Arbiter");
            if (key?.GetValue("ComDB") is not byte[] comDb || comDb.Length == 0)
            {
                return phantoms;
            }

            var presentSet = new HashSet<string>(presentPorts, StringComparer.OrdinalIgnoreCase);
            int maxBytes = Math.Min(comDb.Length, 8); // COM1..COM64
            for (int b = 0; b < maxBytes; b++)
            {
                byte mask = comDb[b];
                if (mask == 0) continue;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((mask & (1 << bit)) == 0) continue;
                    int comNum = b * 8 + bit + 1;
                    string name = FormatPortName(comNum);
                    if (!presentSet.Contains(name))
                    {
                        phantoms.Add(comNum);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Sin permisos sobre ComDB
        }

        return phantoms;
    }

    private static RegistryKey? SafeOpenSubKey(RegistryKey parent, string name)
    {
        try
        {
            return parent.OpenSubKey(name);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }
}
