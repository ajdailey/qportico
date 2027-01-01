# Security policy

## Report a vulnerability

Report a security problem privately, not in a public issue:

1. Open the [Security tab](https://github.com/ajdailey/qportico/security) of the
   repository.
2. Select **Report a vulnerability**.
3. Describe the problem, the QPortico version, your system and the steps that
   show it. **Help > About QPortico > Copy Details** copies the version and
   system lines.

Leave passwords, private keys and names of your own hosts out of the report.

Only the maintainer and the people added to the report can read it. The report
is published as an advisory after a fix is available.

## Supported versions

QPortico has no release yet. Fixes go to the `main` branch.

## Known limits

QPortico does not protect you in these cases. They need no report.

| Limit | What you can do |
|---|---|
| Programs that run under your account can read your keys and settings, and what you type | Run only programs that you trust |
| Nothing proves the key of a host the first time you connect | Compare the fingerprint with the administrator |
| Text in the terminal can imitate a question for a password | Look for the panel over the terminal: QPortico asks only there |
| On Linux, a desktop can keep showing the last picture of a minimized window, with the text in the terminal and a password that showed | Hide the password and clear the terminal before you minimize the window |
| Every account on your computer can use an open tunnel | Close the session when you do not need the tunnel |
| If an error in a system or graphics library ends QPortico on Windows, or you close it while it does not respond, a report or memory dump of the system can contain parts of passwords and keys | Do not give these files to others |

For other limits, see [Protect your sessions](docs/user-guide.md#protect-your-sessions) in the user guide.
