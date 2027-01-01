using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Helpers from the thread pool, as the program's workers have them.</summary>
internal static class Pool
{
    internal static Argon2 Argon2(VectorForm form) => new(form) { Start = Start };

    internal static Argon2 Argon2() => new() { Start = Start };

    internal static void Start(IThreadPoolWorkItem helper) =>
        ThreadPool.UnsafeQueueUserWorkItem(helper, preferLocal: false);
}
