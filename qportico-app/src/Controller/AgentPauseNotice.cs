using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Controller;

/// <summary>
/// Tells that the host gets no signature for a while, and lets the user end that. Runs on the UI thread.
/// </summary>
/// <param name="changed">Called when <see cref="Message"/> has changed.</param>
internal sealed class AgentPauseNotice(Action changed)
{
    private SshAgentPause? _pause;

    /// <summary>The message while a pause lasts, or null.</summary>
    internal SessionMessage? Message => _pause is null ? null : AgentTexts.Paused(_pause);

    internal void Show(SshAgentPause pause)
    {
        _pause = pause;
        changed();
    }

    /// <summary>A pause has ended. An older one than the one that shows does not count.</summary>
    internal void End(SshAgentPause pause)
    {
        if (ReferenceEquals(_pause, pause))
        {
            _pause = null;
            changed();
        }
    }

    /// <summary>The user wants to be asked again. The message goes when the pause has ended.</summary>
    internal void Resume() => _pause?.Resume();
}
