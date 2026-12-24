using System.Reflection;

namespace PesajeProCamion.App.Services;

/// <summary>Información centralizada de versión de aplicación derivada del ensamblado compilado.</summary>
public static class AppVersionInfo
{
    private static readonly Lazy<string> VersionValue = new(() =>
    {
        Assembly asm = typeof(AppVersionInfo).Assembly;
        string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plusIdx = info.IndexOf('+', StringComparison.Ordinal);
            return plusIdx > 0 ? info[..plusIdx] : info;
        }
        Version? ver = asm.GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}" : "3.0.0";
    });

    public static string Number => VersionValue.Value;
    public static string Tag => $"v{Number}";
}
