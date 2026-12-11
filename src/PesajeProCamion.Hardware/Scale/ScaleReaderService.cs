using System.IO.Ports;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using PesajeProCamion.Domain.Diagnostics;
using PesajeProCamion.Domain.Entities;

namespace PesajeProCamion.Hardware.Scale;

public sealed class ScaleReadingEventArgs : EventArgs
{
    public ScaleReadingEventArgs(int weightKg, bool stable, bool isZero, bool isDynamic, bool commError, bool dataError, string rawData)
    {
        WeightKg = weightKg;
        Stable = stable;
        IsZero = isZero;
        IsDynamic = isDynamic;
        CommError = commError;
        DataError = dataError;
        RawData = rawData;
    }

    public int WeightKg { get; }
    public bool Stable { get; }
    public bool IsZero { get; }
    public bool IsDynamic { get; }
    public bool CommError { get; }
    public bool DataError { get; }
    public string RawData { get; }
}

/// <summary>Servicio unificado de visor RS-232 con liberación PnP para Device Manager, reintento DTR/RTS y simulación segura.</summary>
public sealed class ScaleReaderService : IDisposable
{
    private const int WmDeviceChange = 0x0219;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceQueryRemove = 0x8001;
    private const int DbtDeviceQueryRemoveFailed = 0x8002;
    private const int DbtDeviceRemovePending = 0x8003;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private const int DbtDevTypPort = 0x00000003;
    private const int DbtDevTypDeviceInterface = 0x00000005;
    private const int DbtDevTypHandle = 0x00000006;
    private const uint DeviceNotifyWindowHandle = 0x00000000;
    private static readonly Guid GuidDevInterfaceComPort = new("86E0D1E0-8089-11D0-9CE4-08003E301F73");

    private readonly Lock _sync = new();
    private readonly SerialFrameParser _parser = new();
    private SerialPort? _port;
    private string? _activePortName;
    private IntPtr _activeRawHandle;
    private IntPtr _windowHandle;
    private IntPtr _devNotifyInterfaceHandle;
    private IntPtr _devNotifyPortHandle;
    private HardwareSetup? _lastOpenedSetup;
    private int? _pnpReconnectComNumber;
    private bool _userReleasedPort;
    private long _lastClosedTick;
    private ConfiguracionSistema _config = new();
    private CancellationTokenSource? _demoCts;
    private bool _disposed;
    private int _currentWeightKg;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevBroadcastDeviceInterface
    {
        public int Size;
        public int DeviceType;
        public int Reserved;
        public Guid ClassGuid;
        public char Name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevBroadcastHandle
    {
        public int Size;
        public int DeviceType;
        public int Reserved;
        public IntPtr Handle;
        public IntPtr HDevNotify;
        public Guid EventGuid;
        public int NameOffset;
        public byte Data;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr RegisterDeviceNotification(IntPtr hRecipient, IntPtr notificationFilter, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool UnregisterDeviceNotification(IntPtr handle);

    public event EventHandler<ScaleReadingEventArgs>? ReadingReceived;

    public int ActiveSubscriberCount => ReadingReceived?.GetInvocationList().Length ?? 0;

    public bool IsOpen
    {
        get { lock (_sync) { return _port?.IsOpen == true || IsSimulationActive; } }
    }

    public bool IsSerialOpen
    {
        get { lock (_sync) { return _port?.IsOpen == true; } }
    }

    public string? ActivePortName
    {
        get { lock (_sync) { return _port?.IsOpen == true ? _activePortName : null; } }
    }

    public bool IsSimulationActive { get; private set; }
    public int CurrentWeightKg => _currentWeightKg;
    public long BytesReceived { get; private set; }
    public long FramesParsed { get; private set; }
    public string LastRawFrame { get; private set; } = string.Empty;
    public string? LastOpenError { get; private set; }
    public string? LastOpenDiagnostic { get; private set; }
    public string StatusDescription { get; private set; } = "DESCONECTADO";

    public static string[] GetAvailablePorts() => SerialPort.GetPortNames()
        .Where(n => !string.IsNullOrWhiteSpace(n))
        .OrderBy(n => ComPortDiagnostics.TryParsePortNumber(n) ?? int.MaxValue)
        .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public void AttachWindowHandle(IntPtr hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed || _windowHandle == hwnd)
            {
                return;
            }
            DetachWindowHandleLocked();
            _windowHandle = hwnd;

            var dbi = new DevBroadcastDeviceInterface
            {
                Size = Marshal.SizeOf<DevBroadcastDeviceInterface>(),
                DeviceType = DbtDevTypDeviceInterface,
                ClassGuid = GuidDevInterfaceComPort
            };
            IntPtr ptr = Marshal.AllocHGlobal(dbi.Size);
            try
            {
                Marshal.StructureToPtr(dbi, ptr, false);
                _devNotifyInterfaceHandle = RegisterDeviceNotification(hwnd, ptr, DeviceNotifyWindowHandle);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }

            if (_port?.IsOpen == true)
            {
                RegisterActivePortNotificationLocked();
            }
        }
    }

    public void DetachWindowHandle()
    {
        lock (_sync)
        {
            DetachWindowHandleLocked();
        }
    }

    public bool HandleWindowMessage(int msg, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (msg != WmDeviceChange || !OperatingSystem.IsWindows())
        {
            return false;
        }

        int evt = (int)wParam.ToInt64();
        if (evt is not (DbtDeviceQueryRemove or DbtDeviceQueryRemoveFailed or DbtDeviceRemovePending or DbtDeviceRemoveComplete or DbtDeviceArrival))
        {
            return false;
        }

        if (evt is DbtDeviceQueryRemove or DbtDeviceRemovePending or DbtDeviceRemoveComplete)
        {
            bool matchesActivePort = ShouldReleaseForDeviceChange(evt, lParam);
            if (matchesActivePort)
            {
                HardwareSetup? reconnectSetup = null;
                lock (_sync)
                {
                    if (!_userReleasedPort && _lastOpenedSetup is not null)
                    {
                        _pnpReconnectComNumber = _lastOpenedSetup.ComNumber;
                        reconnectSetup = _lastOpenedSetup;
                    }
                    CloseInternalLocked("COM LIBERADO POR WINDOWS / DEVMGMT", clearPnpReconnect: false);
                }

                string msgTxt = evt == DbtDeviceQueryRemove
                    ? "Puerto COM liberado limpiamente para Administrador de dispositivos (devmgmt.msc)."
                    : "Puerto COM desconectado del sistema; handle liberado sin bloqueo.";
                AppLogger.Info("VisorCOM", msgTxt);
                ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(0, false, true, false, true, false, msgTxt));
                if (evt == DbtDeviceQueryRemove)
                {
                    result = (IntPtr)1; // TRUE: autoriza a PnP a deshabilitar/renumerar el puerto sin warning "en uso"
                    return true;
                }
            }
            return false;
        }

        if (evt is DbtDeviceArrival or DbtDeviceQueryRemoveFailed)
        {
            string? arrivedPort = TryReadBroadcastPortName(lParam);
            HardwareSetup? setupToRestore = null;
            ConfiguracionSistema cfgCopy;
            lock (_sync)
            {
                cfgCopy = _config;
                if (!_userReleasedPort && _pnpReconnectComNumber.HasValue && _lastOpenedSetup is not null && !_disposed && _port is null)
                {
                    string expected = ComPortDiagnostics.FormatPortName(_pnpReconnectComNumber.Value);
                    if (arrivedPort is null || arrivedPort.Equals(expected, StringComparison.OrdinalIgnoreCase) ||
                        GetAvailablePorts().Contains(expected, StringComparer.OrdinalIgnoreCase))
                    {
                        setupToRestore = _lastOpenedSetup;
                    }
                }
            }

            if (setupToRestore is not null)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(450).ConfigureAwait(false);
                    lock (_sync)
                    {
                        if (_disposed || _userReleasedPort || _port is not null || !_pnpReconnectComNumber.HasValue)
                        {
                            return;
                        }
                    }
                    TryOpenSerial(setupToRestore, cfgCopy, out _);
                });
            }
        }

        return false;
    }

    public void UpdateConfig(ConfiguracionSistema cfg)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        _config = cfg;
    }

    public void FeedRawAsciiTestFrame(string asciiFrame)
    {
        ArgumentNullException.ThrowIfNull(asciiFrame);
        byte[] bytes = Encoding.ASCII.GetBytes(asciiFrame);
        ProcessIncomingBytes(bytes);
    }

    public bool TrySendCommand(string command)
    {
        lock (_sync)
        {
            if (_port is null || !_port.IsOpen)
            {
                return false;
            }
            try
            {
                _port.Write(command);
                AppLogger.Serial("VisorCOM", $"Comando enviado a {_port.PortName}: {command.Trim()}");
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or UnauthorizedAccessException)
            {
                AppLogger.Error("VisorCOM", $"Error enviando comando a {_port.PortName}", ex);
                return false;
            }
        }
    }

    public bool TryOpenSerial(HardwareSetup setup, ConfiguracionSistema cfg, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(cfg);

        string portName = ComPortDiagnostics.FormatPortName(setup.ComNumber);
        ScaleReadingEventArgs? notifyEvent = null;

        lock (_sync)
        {
            if (_disposed)
            {
                errorMessage = "Servicio de visor liberado.";
                return false;
            }

            CloseInternalLocked("DESCONECTADO", clearPnpReconnect: true);
            _userReleasedPort = false;
            _config = cfg;
            _parser.Reset();
            LastOpenError = null;
            LastOpenDiagnostic = null;

            long sinceCloseMs = Environment.TickCount64 - _lastClosedTick;
            if (_lastClosedTick > 0 && sinceCloseMs is >= 0 and < 180)
            {
                Thread.Sleep((int)(180 - sinceCloseMs));
            }

            string[] detectedPorts = GetAvailablePorts();
            if (detectedPorts.Length > 0 && !detectedPorts.Contains(portName, StringComparer.OrdinalIgnoreCase))
            {
                string missingMsg = $"El puerto {portName} no existe o está desconectado en Windows. Puertos detectados: {string.Join(", ", detectedPorts)}.";
                StatusDescription = $"PUERTO {portName} NO DETECTADO";
                LastOpenError = missingMsg;
                LastOpenDiagnostic = ComPortDiagnostics.DiagnoseOpenFailure(portName, missingMsg);
                AppLogger.Warn("VisorCOM", missingMsg);
                errorMessage = missingMsg;
                notifyEvent = new ScaleReadingEventArgs(0, false, true, false, true, false, missingMsg);
                goto AfterLock;
            }

            Parity parity = setup.ParityIndex switch
            {
                1 => Parity.Even,
                2 => Parity.Odd,
                3 => Parity.Space,
                4 => Parity.Mark,
                _ => Parity.None
            };
            StopBits stopBits = (setup.StopBitsIndex ?? 0) switch
            {
                1 => StopBits.OnePointFive,
                2 => StopBits.Two,
                _ => StopBits.One
            };

            Exception? lastEx = null;
            bool openedWithoutDtrRts = false;
            (bool dtr, bool rts)[] attempts = [(true, true), (false, false)];

            for (int i = 0; i < attempts.Length; i++)
            {
                (bool dtr, bool rts) = attempts[i];
                SerialPort? candidate = null;
                try
                {
                    candidate = new SerialPort(portName, setup.BaudRateReal, parity, setup.DataBitsReal, stopBits)
                    {
                        ReadTimeout = 500,
                        WriteTimeout = 500,
                        Handshake = Handshake.None,
                        DtrEnable = dtr,
                        RtsEnable = rts
                    };
                    candidate.DataReceived += OnSerialDataReceived;
                    candidate.ErrorReceived += OnSerialErrorReceived;
                    candidate.Open();

                    _port = candidate;
                    _activePortName = portName;
                    _lastOpenedSetup = new HardwareSetup
                    {
                        Device = setup.Device,
                        ComNumber = setup.ComNumber,
                        BaudRateIndex = setup.BaudRateIndex,
                        ParityIndex = setup.ParityIndex,
                        DataBitsIndex = setup.DataBitsIndex,
                        StopBitsIndex = setup.StopBitsIndex,
                        Printer = setup.Printer
                    };
                    openedWithoutDtrRts = !dtr && !rts;
                    RegisterActivePortNotificationLocked();

                    IsSimulationActive = false;
                    StatusDescription = openedWithoutDtrRts
                        ? $"VISOR DIRECTO ({portName} @ {setup.BaudRateReal} bps | 3-hilos)"
                        : $"VISOR DIRECTO ({portName} @ {setup.BaudRateReal} bps)";
                    AppLogger.Serial("VisorCOM", StatusDescription);
                    errorMessage = null;
                    lastEx = null;
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    lastEx = ex;
                    if (candidate is not null)
                    {
                        candidate.DataReceived -= OnSerialDataReceived;
                        candidate.ErrorReceived -= OnSerialErrorReceived;
                        try { if (candidate.IsOpen) candidate.Close(); } catch { /* liberar recurso fallido */ }
                        candidate.Dispose();
                    }

                    if (i == 0 && (ex is UnauthorizedAccessException or IOException))
                    {
                        Thread.Sleep(160);
                    }
                }
            }

            if (lastEx is not null)
            {
                StatusDescription = $"SIN INDICADOR EN {portName}";
                LastOpenError = lastEx.Message;
                LastOpenDiagnostic = ComPortDiagnostics.DiagnoseOpenFailure(portName, lastEx.Message);
                AppLogger.Warn("VisorCOM", $"No se pudo abrir {portName}: {LastOpenDiagnostic}");
                errorMessage = lastEx.Message;
                notifyEvent = new ScaleReadingEventArgs(0, false, true, false, true, false, lastEx.Message);
            }
            else
            {
                errorMessage = null;
                return true;
            }
        }

    AfterLock:
        if (notifyEvent is not null)
        {
            ReadingReceived?.Invoke(this, notifyEvent);
        }
        return false;
    }

    public void EnableSimulation(ConfiguracionSistema cfg, int initialWeightKg = 0, string? statusOverride = null)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        lock (_sync)
        {
            CloseInternalLocked("MODO SIMULACIÓN / PRUEBA", clearPnpReconnect: true);
            _userReleasedPort = true;
            _config = cfg;
            IsSimulationActive = true;
            StatusDescription = string.IsNullOrWhiteSpace(statusOverride) ? "MODO SIMULACIÓN / PRUEBA" : statusOverride;
        }
        EmitSimulatedWeight(initialWeightKg, stable: true);
    }

    public void ReleasePortForExternalTool()
    {
        lock (_sync)
        {
            _userReleasedPort = true;
            CloseInternalLocked("COM LIBERADO PARA WINDOWS / DEVMGMT", clearPnpReconnect: true);
        }
        AppLogger.Info("VisorCOM", "Puerto COM liberado manualmente por el usuario (handle cerrado).");
        ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(_currentWeightKg, false, _currentWeightKg == 0, false, false, false, "COM liberado para devmgmt.msc / otros"));
    }

    public void EmitSimulatedWeight(int weightKg, bool stable = true)
    {
        if (!IsSimulationActive)
        {
            IsSimulationActive = true;
            StatusDescription = "MODO SIMULACIÓN / PRUEBA";
        }
        _currentWeightKg = weightKg;
        bool isZero = Domain.Services.WeighingCalculator.EstaEnCero(weightKg, _config);
        ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(weightKg, stable, isZero, false, false, false, $"SIM:{weightKg:D6}"));
    }

    public async Task PlayDemoCurveAsync(IReadOnlyList<DemoMuestra> samples, int intervalMs = 60, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(samples);
        StopDemo();
        _demoCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IsSimulationActive = true;
        StatusDescription = "REPRODUCCIÓN DEMO DINÁMICO";
        try
        {
            foreach (DemoMuestra sample in samples)
            {
                _demoCts.Token.ThrowIfCancellationRequested();
                int peso = (int)Math.Round(sample.PesoKg);
                _currentWeightKg = peso;
                bool stable = _parser.UpdateStability(peso, _config);
                bool isZero = Domain.Services.WeighingCalculator.EstaEnCero(peso, _config);
                ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(peso, stable, isZero, true, false, false, sample.Hora));
                await Task.Delay(Math.Max(10, intervalMs), _demoCts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Detención normal solicitada por el usuario
        }
    }

    public void StopDemo()
    {
        if (_demoCts is not null)
        {
            _demoCts.Cancel();
            _demoCts.Dispose();
            _demoCts = null;
        }
    }

    private void OnSerialErrorReceived(object sender, SerialErrorReceivedEventArgs e)
    {
        AppLogger.Serial("VisorCOM", $"Evento SerialError en {_activePortName ?? "COM"}: {e.EventType}");
        if (e.EventType is SerialError.Frame or SerialError.RXOver or SerialError.Overrun or SerialError.RXParity)
        {
            ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(_currentWeightKg, false, false, false, false, true, $"ERR:{e.EventType}"));
        }
    }

    private void OnSerialDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        SerialPort? port;
        string portLabel;
        lock (_sync)
        {
            port = _port;
            portLabel = _activePortName ?? "COM";
            if (port is null || !port.IsOpen || !ReferenceEquals(port, sender))
            {
                return;
            }
        }

        try
        {
            int count = port.BytesToRead;
            if (count <= 0)
            {
                return;
            }
            byte[] buf = System.Buffers.ArrayPool<byte>.Shared.Rent(count);
            try
            {
                int read = port.Read(buf, 0, count);
                ProcessIncomingBytes(buf.AsSpan(0, read));
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(buf);
            }
        }
        catch (TimeoutException)
        {
            AppLogger.Warn("VisorCOM", $"Timeout leyendo puerto serial {portLabel}.");
            ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(_currentWeightKg, false, false, false, true, false, "Timeout"));
        }
        catch (InvalidOperationException)
        {
            // Puerto cerrado o liberado concurrentemente (incluye ObjectDisposedException)
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_sync)
            {
                if (ReferenceEquals(_port, sender))
                {
                    CloseInternalLocked($"PUERTO {portLabel} DESCONECTADO", clearPnpReconnect: false);
                }
            }
            AppLogger.Warn("VisorCOM", $"Puerto {portLabel} liberado tras desconexión física/PnP: {ex.Message}");
            ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(0, false, true, false, true, false, $"Desconexión {portLabel}: {ex.Message}"));
        }
    }

    private void ProcessIncomingBytes(ReadOnlySpan<byte> span)
    {
        BytesReceived += span.Length;
        ParsedWeightFrame? frame = _parser.TryFeedBytes(span, _config);
        while (frame is not null)
        {
            LastRawFrame = frame.RawFrame;
            if (!frame.Valid)
            {
                AppLogger.Serial("VisorCOM", $"Trama inválida: {frame.Error} ({frame.RawFrame})");
                ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(_currentWeightKg, false, false, false, false, true, frame.RawFrame));
            }
            else
            {
                FramesParsed++;
                _currentWeightKg = frame.PesoKg;
                bool stable = _parser.UpdateStability(frame.PesoKg, _config);
                bool isZero = Domain.Services.WeighingCalculator.EstaEnCero(frame.PesoKg, _config);
                ReadingReceived?.Invoke(this, new ScaleReadingEventArgs(frame.PesoKg, stable, isZero, _config.DinamicoActivo, false, false, frame.RawFrame));
            }
            frame = _parser.TryFeedBytes([], _config);
        }
    }

    public void Close()
    {
        StopDemo();
        lock (_sync)
        {
            CloseInternalLocked("DESCONECTADO", clearPnpReconnect: true);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            DetachWindowHandleLocked();
            CloseInternalLocked("DESCONECTADO", clearPnpReconnect: true);
        }
        StopDemo();
    }

    private void CloseInternalLocked(string statusDescription, bool clearPnpReconnect)
    {
        UnregisterPortNotificationLocked();

        if (_port is not null)
        {
            _port.DataReceived -= OnSerialDataReceived;
            _port.ErrorReceived -= OnSerialErrorReceived;
            try { if (_port.IsOpen) { _port.DiscardInBuffer(); _port.DiscardOutBuffer(); } } catch { /* ignorar error de buffer en desconexión */ }
            try { if (_port.IsOpen) _port.Close(); } catch { /* asegurar cierre */ }
            _port.Dispose();
            _port = null;
            _lastClosedTick = Environment.TickCount64;
        }

        _activePortName = null;
        _activeRawHandle = IntPtr.Zero;
        if (clearPnpReconnect)
        {
            _pnpReconnectComNumber = null;
        }
        IsSimulationActive = false;
        StatusDescription = statusDescription;
    }

    private void RegisterActivePortNotificationLocked()
    {
        UnregisterPortNotificationLocked();
        if (!OperatingSystem.IsWindows() || _windowHandle == IntPtr.Zero || _port is null)
        {
            return;
        }

        try
        {
            Stream baseStream = _port.BaseStream;
            FieldInfo? handleField = baseStream.GetType().GetField("_handle", BindingFlags.Instance | BindingFlags.NonPublic);
            if (handleField?.GetValue(baseStream) is not SafeFileHandle safeHandle || safeHandle.IsInvalid || safeHandle.IsClosed)
            {
                return;
            }

            bool addedRef = false;
            try
            {
                safeHandle.DangerousAddRef(ref addedRef);
                IntPtr raw = safeHandle.DangerousGetHandle();
                var dbh = new DevBroadcastHandle
                {
                    Size = Marshal.SizeOf<DevBroadcastHandle>(),
                    DeviceType = DbtDevTypHandle,
                    Handle = raw
                };
                IntPtr ptr = Marshal.AllocHGlobal(dbh.Size);
                try
                {
                    Marshal.StructureToPtr(dbh, ptr, false);
                    _devNotifyPortHandle = RegisterDeviceNotification(_windowHandle, ptr, DeviceNotifyWindowHandle);
                    if (_devNotifyPortHandle != IntPtr.Zero)
                    {
                        _activeRawHandle = raw;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
            finally
            {
                if (addedRef)
                {
                    safeHandle.DangerousRelease();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or MissingMemberException)
        {
            // Fallback sin DEV_BROADCAST_HANDLE si el driver no expone handle estándar
        }
    }

    private void UnregisterPortNotificationLocked()
    {
        if (_devNotifyPortHandle != IntPtr.Zero)
        {
            _ = UnregisterDeviceNotification(_devNotifyPortHandle);
            _devNotifyPortHandle = IntPtr.Zero;
        }
        _activeRawHandle = IntPtr.Zero;
    }

    private void DetachWindowHandleLocked()
    {
        UnregisterPortNotificationLocked();
        if (_devNotifyInterfaceHandle != IntPtr.Zero)
        {
            _ = UnregisterDeviceNotification(_devNotifyInterfaceHandle);
            _devNotifyInterfaceHandle = IntPtr.Zero;
        }
        _windowHandle = IntPtr.Zero;
    }

    private bool ShouldReleaseForDeviceChange(int evt, IntPtr lParam)
    {
        string? activePort;
        IntPtr activeHandle;
        lock (_sync)
        {
            if (_port is null)
            {
                return false;
            }
            activePort = _activePortName;
            activeHandle = _activeRawHandle;
        }

        if (lParam != IntPtr.Zero)
        {
            int devType = Marshal.ReadInt32(lParam, sizeof(int));
            if (devType == DbtDevTypHandle && activeHandle != IntPtr.Zero)
            {
                DevBroadcastHandle dbh = Marshal.PtrToStructure<DevBroadcastHandle>(lParam);
                return dbh.Handle == activeHandle;
            }

            if (devType == DbtDevTypPort && activePort is not null)
            {
                string? portName = TryReadBroadcastPortName(lParam);
                return portName is not null && portName.Equals(activePort, StringComparison.OrdinalIgnoreCase);
            }

            if (devType == DbtDevTypDeviceInterface && activePort is not null)
            {
                DevBroadcastDeviceInterface dbi = Marshal.PtrToStructure<DevBroadcastDeviceInterface>(lParam);
                if (dbi.ClassGuid == GuidDevInterfaceComPort)
                {
                    return !GetAvailablePorts().Contains(activePort, StringComparer.OrdinalIgnoreCase);
                }
            }

            return false;
        }

        // Si Windows avisa remoción sin lParam y nuestro puerto desapareció de SERIALCOMM, liberar de inmediato
        if (evt == DbtDeviceRemoveComplete && activePort is not null)
        {
            return !GetAvailablePorts().Contains(activePort, StringComparer.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string? TryReadBroadcastPortName(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero || Marshal.ReadInt32(lParam, sizeof(int)) != DbtDevTypPort)
        {
            return null;
        }

        // DEV_BROADCAST_PORT_W: dbcp_size(4), dbcp_devicetype(4), dbcp_reserved(4), dbcp_name[1] en offset 12
        string? raw = Marshal.PtrToStringUni(IntPtr.Add(lParam, 12));
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }
}
