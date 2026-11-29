using System.Reflection;

namespace GammaSandbox.Services;

internal static class AppVersion
{
    internal static string Informational { get; } = ResolveInformationalVersion();

    private static string ResolveInformationalVersion()
    {
        var assembly = typeof(AppVersion).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
               ?? assembly.GetName().Version?.ToString()
               ?? "1.0.0";
    }
}
