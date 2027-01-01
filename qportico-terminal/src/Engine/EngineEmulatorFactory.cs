using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>Creates terminals of our own. The pictures of all of them share one limit.</summary>
public sealed class EngineEmulatorFactory : ITerminalEmulatorFactory
{
    private readonly PictureBudget _pictures;

    /// <summary>Creates a factory whose terminals share the standard limit.</summary>
    public EngineEmulatorFactory()
        : this(new PictureBudget()) { }

    /// <summary>Creates a factory.</summary>
    /// <param name="pictures">The limit for the pictures of all its terminals.</param>
    internal EngineEmulatorFactory(PictureBudget pictures) => _pictures = pictures;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The scrollback is negative.</exception>
    /// <exception cref="ArgumentException">The palette does not have 16 colors.</exception>
    public ITerminalEmulator Create(
        TerminalSize size,
        int scrollback,
        TerminalColors colors,
        ITerminalEmulatorEvents events,
        WordCharacters? words = null,
        bool answersColors = false
    ) =>
        new EngineEmulator(
            size,
            scrollback,
            colors,
            events,
            words,
            answersColors: answersColors,
            pictures: _pictures
        );
}
