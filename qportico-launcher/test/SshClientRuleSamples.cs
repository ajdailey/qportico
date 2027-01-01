using Mono.Cecil;

namespace QPortico.Launcher.Tests;

/// <summary>
/// Code for <see cref="SshClientRules"/> that never runs. A class whose name starts with <c>Foreign</c> uses a library
/// the SSH module may not use, one with <c>Allowed</c> does not.
/// </summary>
internal static class SshClientRuleSamples
{
    internal static class ForeignCall
    {
        internal static string Run(string path)
        {
            using var module = ModuleDefinition.ReadModule(path);
            return module.Name;
        }
    }

    internal static class ForeignCallInAsync
    {
        internal static async Task<string> RunAsync(string path)
        {
            await Task.Yield();
            return ModuleDefinition.ReadModule(path).Name;
        }
    }

    internal static class ForeignCallInLambda
    {
        internal static Func<string, string> Run() =>
            path => ModuleDefinition.ReadModule(path).Name;
    }

    internal static class ForeignTypeArgument
    {
        internal static object Make() => new List<ModuleDefinition[]>();
    }

    internal sealed class ForeignBase : DefaultAssemblyResolver;

    internal static class AllowedCall
    {
        internal static async Task<int> RunAsync(string path)
        {
            await Task.Yield();
            return path.Length;
        }
    }
}
