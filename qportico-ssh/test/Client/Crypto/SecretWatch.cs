using System.Collections;
using System.Reflection;
using QPortico.Core.Security;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>
/// Keeps the array of each secret made by the caller and by what it starts, so that a test can look at
/// the bytes after the program has let go of them.
/// </summary>
internal sealed class SecretWatch : IDisposable
{
    private readonly List<byte[]> _made = [];

    internal SecretWatch() => Start();

    /// <summary>Watches what is made and started from here on.</summary>
    internal void Start()
    {
        SecretBytes.Made.Value = Add;
    }

    private void Add(byte[] bytes)
    {
        lock (_made)
        {
            _made.Add(bytes);
        }
    }

    /// <summary>Ends that for the caller. What it has started stays watched.</summary>
    internal static void Stop()
    {
        SecretBytes.Made.Value = null;
    }

    internal IReadOnlyList<byte[]> Made
    {
        get
        {
            lock (_made)
            {
                return [.. _made];
            }
        }
    }

    /// <summary>Whether any array still, or already, holds something.</summary>
    internal bool HoldsAnything => Made.Any(bytes => bytes.AsSpan().ContainsAnyExcept((byte)0));

    public void Dispose() => Stop();

    /// <summary>Finds every secret an object of ours holds.</summary>
    internal static IEnumerable<Secret> Held(object value, HashSet<object> seen)
    {
        if (!seen.Add(value))
        {
            yield break;
        }
        if (value is Secret secret)
        {
            yield return secret;
            yield break;
        }
        if (value is Secret[] several)
        {
            foreach (var each in several)
            {
                yield return each;
            }
            yield break;
        }
        if (value.GetType().Assembly != typeof(Secret).Assembly)
        {
            yield break;
        }
        for (var type = value.GetType(); type != typeof(object) && type is not null; )
        {
            const BindingFlags own =
                BindingFlags.Instance
                | BindingFlags.NonPublic
                | BindingFlags.Public
                | BindingFlags.DeclaredOnly;
            foreach (var field in type.GetFields(own))
            {
                if (field.GetValue(value) is { } held and (Secret[] or not IEnumerable))
                {
                    foreach (var found in Held(held, seen))
                    {
                        yield return found;
                    }
                }
            }
            type = type.BaseType;
        }
    }
}
