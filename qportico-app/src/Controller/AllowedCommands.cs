using QPortico.App.Config;
using QPortico.Core.Ssh;

namespace QPortico.App.Controller;

/// <summary>
/// The <c>ProxyCommand</c> lines that the user allowed for good, for every host that uses them. A changed line is
/// another one, and so is one whose program is found in another place. UI thread only.
/// </summary>
/// <param name="saved">The hashes in the settings.</param>
/// <param name="save">Saves a change of them. It gets the saved ones, which another program can have changed.</param>
internal sealed class AllowedCommands(
    CommandHashes saved,
    Action<Func<CommandHashes, CommandHashes>> save
)
{
    private CommandHashes _allowed = saved;

    internal bool Contains(SshProgram program) => _allowed.Contains(program.Line, program.Path);

    internal void Add(SshProgram program)
    {
        _allowed = _allowed.With(program.Line, program.Path);
        save(now => now.With(program.Line, program.Path));
    }
}
