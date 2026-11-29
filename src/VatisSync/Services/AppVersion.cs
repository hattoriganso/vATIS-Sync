using System.Reflection;

namespace VatisSync.Services;

public static class AppVersion
{
    /// <summary>The version of this build, such as "1.0.0+3f2a1c9" (the part after the plus is the commit).</summary>
    public static string Full { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>The version without the commit, such as "1.0.0".</summary>
    public static string Number => Full.Split('+')[0];
}
