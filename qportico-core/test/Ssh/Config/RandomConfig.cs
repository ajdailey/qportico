using System.Text;

namespace QPortico.Core.Tests.Ssh.Config;

/// <summary>Writes random files that OpenSSH takes.</summary>
/// <param name="random">Chooses the lines.</param>
/// <param name="folder">Gets the included files.</param>
internal sealed class RandomConfig(SeededRandom random, TemporaryFolder folder)
{
    private static readonly string[] _patterns =
    [
        "*",
        "alpha",
        "Alpha",
        "a*",
        "*a",
        "!alpha",
        "!*.example",
        "10.0.0.?",
        "be??.*",
        "real*",
        "alpha,real",
        "\"beta.example\"",
        "nothing",
    ];

    private static readonly string[] _lists =
    [
        "*",
        "alpha",
        "ALPHA",
        "real*",
        "*,!alpha",
        "beta.*,real.alpha",
        "!nothing",
    ];

    /// <summary>The ends of the patterns for included files, whose names end with a number.</summary>
    private static readonly string[] _names =
    [
        "*",
        "?",
        "[0-9]",
        "[!0-4]*",
        "[^1-3]?",
        "[13-5][!7-9]",
        "[0-9][]0-46-]",
        "[24]*[!13579]",
    ];

    /// <summary>A file that OpenSSH takes, with included ones beside it.</summary>
    internal string File(int depth)
    {
        var text = new StringBuilder();
        for (var lines = random.Next(3, 16); lines > 0; lines--)
        {
            text.Append(new string(' ', random.Next(3))).Append(Line(depth)).Append('\n');
        }
        return text.ToString();
    }

    private string Line(int depth)
    {
        var number = random.Next(1, 60);
        switch (random.Next(depth == 2 ? 19 : 21))
        {
            case 0 or 1 or 2:
                return "Host " + string.Join(' ', random.GetItems(_patterns, random.Next(1, 4)));
            case 3 or 4 or 5:
                return Match();
            case 6:
                return $"User u{number}";
            case 7:
                return $"port={number}";
            case 8:
                return random.Next(2) == 0 ? "Hostname real.%h" : $"HOSTNAME real{number}";
            case 9 or 10:
                return $"IdentityFile /mock/{number % 9}";
            case 11:
                return random.Next(3) switch
                {
                    0 => "ProxyJump none",
                    1 => $"ProxyJump j{number},u@k:{number}",
                    _ => $"ProxyCommand nc {number} %h",
                };
            case 12:
                return random.Next(3) == 0 ? "ProxyCommand none" : "IdentitiesOnly yes";
            case 13:
                return $"LocalForward {number} h:{number}";
            case 14:
                return $"DynamicForward 127.0.0.1:{number}";
            case 15:
                return $"SetEnv A={number} B=\"b {number}\"";
            case 16:
                return $"ConnectTimeout {number}m";
            case 17:
                return $"Tag t{number % 3}";
            case 18:
                return "# Host *";
            default:
                // Those of the first file match no name of those they include, or they would include themselves.
                var name = depth == 0 ? "inc" : "deep";
                System.IO.File.WriteAllText(folder.File($"{name}{number}"), File(depth + 1));
                return $"Include {folder.File(name + _names[random.Next(_names.Length)])}";
        }
    }

    private string Match()
    {
        List<string> conditions = [];
        for (var count = random.Next(1, 4); count > 0; count--)
        {
            var not = random.Next(4) == 0 ? "!" : "";
            conditions.Add(
                random.Next(7) switch
                {
                    0 or 1 => $"{not}host {_lists[random.Next(_lists.Length)]}",
                    2 => $"{not}originalhost {_lists[random.Next(_lists.Length)]}",
                    3 => $"{not}user u*,!u1*",
                    4 => $"{not}tagged t{random.Next(3)}",
                    5 => "final",
                    _ => "canonical",
                }
            );
        }
        return random.Next(8) == 0 ? "Match all" : "Match " + string.Join(' ', conditions);
    }
}
