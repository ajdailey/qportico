using System.Diagnostics;
using System.IO.Compression;
using System.Linq.Expressions;
using System.Net.Security;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace QPortico.Launcher.Tests;

/// <summary>
/// Code that breaks the rules of <see cref="SecurityRules"/> and never runs. The first word of a
/// name is the rule it breaks; <c>Allowed</c> breaks none.
/// </summary>
internal static class SecurityRuleSamples
{
    internal static string FilesRead(string path) => File.ReadAllText(path);

    internal static bool FilesAsked(string path) => Directory.Exists(path);

    internal static FileInfo FilesDescribed(string path) => new(path);

    internal static FileStream FilesOpened(string path) => new(path, FileMode.Open);

    internal static FileStream CreatesWithOptions(string path, FileStreamOptions options) =>
        new(path, options);

    internal static StreamReader FilesOpenedAsText(string path) => new(path);

    internal static void CreatesWithText(string path) => File.WriteAllText(path, "");

    internal static void CreatesByCopy(string path) => File.Copy(path, path);

    internal static FileStream CreatesFile(string path) => File.Create(path);

    internal static DirectoryInfo CreatesFolder(string path) => Directory.CreateDirectory(path);

    internal static StreamWriter CreatesWriter(string path) => new(path, append: true);

    internal static void CreatesFromArchive(string path) => ZipFile.ExtractToDirectory(path, path);

    internal static FileStream FolderAccessCreated(Core.Util.Os.OsTraits os, string path) =>
        os.CreateWithFolderAccess(path, path);

    internal static void FolderAccessWritten(Core.Util.Os.OsTraits os, string path) =>
        Core.IO.AtomicFile.WriteWithFolderAccess(path, _ => { }, os, default);

    internal static Process? StartsProgram(ProcessStartInfo start) => Process.Start(start);

    internal static ProcessStartInfo StartsLater(string path) => new(path, ["argument"]);

    internal static ProcessStartInfo ShellArguments(string text) => new("tool", text);

    internal static void ShellProperty(ProcessStartInfo start) => start.UseShellExecute = true;

    internal static void ShellText(ProcessStartInfo start, string text) => start.Arguments = text;

    internal static Process ShellStart(string text) => Process.Start("tool", text);

    internal static HttpClientHandler CertificateAcceptedByHandler() =>
        new() { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };

    internal static HttpClientHandler CertificateAcceptedByName() =>
        new()
        {
            ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        };

#pragma warning disable CA5359 // The defect the rule must find.
    internal static SslStream CertificateAcceptedByStream(Stream stream) =>
        new(stream, leaveInnerStreamOpen: false, (_, _, _, _) => true);
#pragma warning restore CA5359

    internal static void CertificateFlags(X509ChainPolicy policy) =>
        policy.VerificationFlags = X509VerificationFlags.AllFlags;

    internal static void CertificateTrust(X509ChainPolicy policy) =>
        policy.TrustMode = X509ChainTrustMode.CustomRootTrust;

    internal static void CertificateOfOwnAuthority(X509ChainPolicy policy, X509Certificate2 own) =>
        policy.CustomTrustStore.Add(own);

    internal static void CertificateIntoTheStore(X509Store store, X509Certificate2 own) =>
        store.Add(own);

    internal static void CertificateAcceptedByOptions(SslClientAuthenticationOptions options) =>
        options.RemoteCertificateValidationCallback = (_, _, _, errors) =>
            errors == SslPolicyErrors.None;

    internal static SslStream TlsElsewhere(Stream stream) => new(stream);

#pragma warning disable CA5351 // The defect the rule must find.
    internal static byte[] BrokenHash(byte[] bytes) => MD5.HashData(bytes);

    internal static byte[] BrokenMac(byte[] key, byte[] bytes) => HMACMD5.HashData(key, bytes);
#pragma warning restore CA5351

    internal static IncrementalHash BrokenHashByName() =>
        IncrementalHash.CreateHash(HashAlgorithmName.MD5);

    internal static nint NativeMemory(int size) => Marshal.AllocHGlobal(size);

    internal static nint NativeLibraryByName(string name) => NativeLibrary.Load(name);

    internal static byte NativeReference(ReadOnlySpan<byte> bytes) =>
        MemoryMarshal.GetReference(bytes);

    internal static Vector128<byte> NativeVector(ref byte first) => Vector128.LoadUnsafe(ref first);

    internal static void NativeVectorTarget(Vector128<byte> value, ref byte first) =>
        value.StoreUnsafe(ref first);

    internal static object? DynamicType(string name) =>
        Activator.CreateInstance(Type.GetType(name)!);

    internal static Assembly DynamicAssembly(string path) => Assembly.LoadFrom(path);

    internal static object? DynamicCall(MethodInfo method) => method.Invoke(null, null);

    internal static Delegate DynamicExpression(LambdaExpression code) => code.Compile();

    internal static StreamWriter CreatesWriterWithOptions(string path, FileStreamOptions options) =>
        new(path, options);

    internal static StreamReader AllowedText(Stream stream) => new(stream);

    internal static string AllowedPath(string folder) => Path.Combine(folder, "logs");

    internal static T AllowedCreation<T>()
        where T : new() => new();
}
