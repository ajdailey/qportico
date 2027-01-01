using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// Collects once in the middle of a derivation. That moves every array that is not pinned and leaves the old bytes;
/// a second collection could write over them. The derivation runs while its first working buffer has something in
/// it and is not cleared, so no clock is needed, and a collection outside of it fails the test.
/// </summary>
internal sealed class CollectionInside
{
    /// <summary>The memory of Argon2 in the test files.</summary>
    internal const int ArgonKilobytes = 1_024;

    private readonly string _format;
    private readonly bool _isLate;
    private readonly bool _isArgon;
    private readonly bool _isShort;
    private readonly int _size;
    private Func<bool>? _isFilled;
    private Task<bool>? _collected;
    private volatile bool _isAsked;
    private volatile bool _isWatched;
    private volatile bool _isOver;

    /// <summary>Starts to watch the secrets of the caller and of what it starts.</summary>
    /// <param name="format">The format of the key.</param>
    /// <param name="isLate">Collects after the derivation, to show that this fails.</param>
    internal CollectionInside(string format, bool isLate)
    {
        (_format, _isLate) = (format, isLate);
        _isArgon = format == "ppk aes";
        _isShort = format.StartsWith("legacy", StringComparison.Ordinal);
        _size = format switch
        {
            // The hash that is repeated.
            "pkcs8 pkcs12" => 20,
            // The sum of PBKDF2, a block of bcrypt-pbkdf, the two hashes of the older PEM format.
            _ => 32,
        };
        if (_isArgon)
        {
            SecretWords.Made.Value = MadeWords;
        }
        else
        {
            Secret.Made = Made;
        }
    }

    /// <summary>Runs after the collection, while the derivation still runs.</summary>
    internal Action? Collected { get; init; }

    /// <summary>The passphrase comes next, and then the derivation.</summary>
    internal void Asked() => _isAsked = true;

    /// <summary>Call it when the key is there. A file without a passphrase has no derivation.</summary>
    internal async Task CheckAsync()
    {
        Secret.Made = null;
        SecretWords.Made.Value = null;
        _isOver = true;
        if (_isAsked)
        {
            Assert.True(
                _collected is not null && await _collected.Bounded(),
                $"The collection was not inside the derivation of \"{_format}\"."
            );
        }
    }

    /// <summary>Runs on the thread that derives.</summary>
    private void Made(Secret secret)
    {
        if (!_isAsked || _collected is not null)
        {
            return;
        }
        if (_isFilled is null)
        {
            if (secret.Length == _size)
            {
                Watch(() => secret.Span.ContainsAnyExcept((byte)0));
            }
        }
        else if (_isShort && IsRunning != _isLate)
        {
            // Two runs of MD5 are too short for another thread.
            _collected = Task.FromResult(MoveAndLook());
        }
    }

    /// <summary>The first words are the blocks of Argon2. The first hash is in memory as long as they are.</summary>
    private void MadeWords(ulong[] words)
    {
        if (_isAsked && _isFilled is null)
        {
            Watch(() => words.AsSpan().ContainsAnyExcept(0UL));
        }
    }

    private void Watch(Func<bool> isFilled)
    {
        _isFilled = isFilled;
        if (!_isShort)
        {
            _collected = Task.Run(Collect, CancellationToken.None);
            // The derivation goes on once the other thread is there to look at it.
            Assert.True(SpinWait.SpinUntil(() => _isWatched, TestSettings.Bound));
        }
    }

    private bool Collect()
    {
        _isWatched = true;
        SpinWait.SpinUntil(() => _isOver || IsRunning, TestSettings.Bound);
        if (_isLate)
        {
            SpinWait.SpinUntil(() => !IsRunning, TestSettings.Bound);
        }
        return MoveAndLook();
    }

    /// <summary>Whether the derivation still ran after the collection, and so all through it.</summary>
    private bool MoveAndLook()
    {
        Move();
        var isInside = IsRunning;
        Collected?.Invoke();
        return isInside;
    }

    private bool IsRunning
    {
        get
        {
            try
            {
                return _isFilled!();
            }
            catch (ObjectDisposedException)
            {
                // The derivation has cleared its buffer: it is over.
                return false;
            }
        }
    }

    internal static void Move() =>
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
}
