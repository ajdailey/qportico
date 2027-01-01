namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Runs the system's OpenSSH programs.</summary>
internal static class Tool
{
    /// <summary>Returns a program's path, or null.</summary>
    internal static string? Find(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator)
            .Append("/usr/sbin")
            .Where(folder => folder.Length > 0)
            .Select(folder => Path.Combine(folder, name))
            .FirstOrDefault(File.Exists);

    /// <summary>Writes a key pair to a path and the same path with <c>.pub</c>.</summary>
    /// <param name="path">The private key's path.</param>
    /// <param name="passphrase">
    /// Encrypts it, unless empty. <c>ssh-keygen</c> gets it from a program, as other accounts can
    /// read a command line.
    /// </param>
    internal static async Task GenerateKeyAsync(string path, string passphrase)
    {
        string[] arguments = ["-q", "-t", "ed25519", "-C", "test", "-f", path];
        if (passphrase.Length == 0)
        {
            await RunAsync("ssh-keygen", ["-N", "", .. arguments]);
            return;
        }
        Assert.DoesNotContain('\'', passphrase);
        var answer = path + ".askpass";
        await WriteProgramAsync(answer, $"#!/bin/sh\necho '{passphrase}'\n");
        await RunAsync(
            "ssh-keygen",
            arguments,
            ("SSH_ASKPASS", answer),
            ("SSH_ASKPASS_REQUIRE", "force")
        );
        File.Delete(answer);
    }

    /// <summary>Writes a script that this account can start.</summary>
    internal static async Task WriteProgramAsync(string path, string text)
    {
        await File.WriteAllTextAsync(path, text.ReplaceLineEndings("\n"));
        await RunAsync("chmod", ["700", path]);
    }

    /// <summary>Runs a program, which has to succeed, and returns its output.</summary>
    internal static Task<string> RunAsync(
        string name,
        string[] arguments,
        params (string Name, string Value)[] environment
    ) => ChildTest.OutputAsync(name, arguments, environment);

    /// <summary>Runs a program, which can fail, and returns its exit code and what it wrote.</summary>
    internal static Task<(int Code, string Output, string Errors)> TryAsync(
        string name,
        string[] arguments,
        params (string Name, string Value)[] environment
    ) => ChildTest.TryAsync(name, arguments, environment);
}
