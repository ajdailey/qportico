using System.Net.Sockets;
using System.Security.Cryptography;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// Ports for tests that use one twice. The system gives none of them to a socket by itself, so no other program takes
/// a free one in between.
/// </summary>
internal static class UnusedPort
{
    /// <summary>Listens at a port below those that Linux, macOS and Windows give to sockets without one.</summary>
    /// <param name="listen">Listens at a port, or fails when a program of this computer has it.</param>
    internal static async Task<T> OpenAsync<T>(Func<int, Task<T>> listen)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                return await listen(RandomNumberGenerator.GetInt32(20_000, 32_000));
            }
            catch (Exception e)
                when (tries < 20 && (e is SocketException || e.InnerException is SocketException))
            {
                // A program has it.
            }
        }
    }
}
