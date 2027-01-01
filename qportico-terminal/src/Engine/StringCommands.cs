using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>Hands an OSC to the class that acts on it. All others have no effect.</summary>
/// <param name="titles">The title.</param>
/// <param name="colors">Colors.</param>
/// <param name="links">Links.</param>
/// <param name="copies">Requests for the clipboard.</param>
internal sealed class StringCommands(
    TitleHistory titles,
    ColorCommands colors,
    LinkCommand links,
    CopyRequest copies
)
{
    private const int Link = 8;

    /// <summary>Acts on a string.</summary>
    /// <param name="command">The string.</param>
    internal void Act(SystemCommand command)
    {
        switch (command.Number)
        {
            case 0 or 2:
                titles.Set(Encoding.UTF8.GetString(command.Text));
                break;
            case 4:
                colors.SetNumbered(command);
                break;
            case Link:
                links.Act(command);
                break;
            case >= 10 and <= 12:
                colors.SetOther(command);
                break;
            case 52:
                copies.Act(command);
                break;
            case 104:
                colors.ResetNumbered(command);
                break;
            case >= 110 and <= 112:
                colors.ResetOther(command);
                break;
        }
    }

    /// <summary>Acts on a string that is too long: one that can be a link ends the link before it.</summary>
    /// <param name="number">The number, if the part that was kept shows it.</param>
    internal void ActOnLong(int number)
    {
        if (number is Link or SystemCommand.NoNumber)
        {
            links.End();
        }
    }
}
