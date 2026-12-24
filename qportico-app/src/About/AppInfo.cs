using System.Reflection;

namespace QPortico.App.About;

/// <summary>The program's name and version.</summary>
public static class AppInfo
{
    /// <summary>The display name.</summary>
    public const string Name = "QPortico";

    /// <summary>The version the build stamped, for example <c>0.1.0-SNAPSHOT</c>.</summary>
    public static string Version { get; } =
        typeof(AppInfo)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion;
}
