using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>The user's password, and a new one when the host demands it (RFC 4252 Sec 8).</summary>
/// <param name="dialog">Sends the requests.</param>
/// <param name="questions">Asks the user.</param>
/// <param name="cancel">Ends the login.</param>
internal sealed class PasswordLogin(
    LoginDialog dialog,
    ISshQuestions questions,
    CancellationToken cancel
) : ILoginMethod
{
    internal const int MostAttempts = 3;

    /// <summary>The most new passwords asked for after one old one.</summary>
    internal const int MostChanges = 3;

    private int _attempt;

    public string Name => "password";

    public bool Spent { get; private set; }

    public async Task<bool> TryAsync()
    {
        Spent = ++_attempt == MostAttempts;
        using var password = await questions.PasswordAsync(_attempt, cancel).ConfigureAwait(false);
        if (password is null)
        {
            Spent = true;
            return false;
        }
        var answer = await dialog
            .RequestAsync(
                (dialog.User, Password: password),
                static (ref writer, state) =>
                    LoginRequests.WritePassword(ref writer, state.User, state.Password.Span),
                continues: true,
                secret: true
            )
            .ConfigureAwait(false);
        for (var change = 1; answer.Result == LoginResult.Continues; change++)
        {
            var prompt = PasswordChangeRequest.Parse(answer.Payload.Span).Prompt;
            using var fresh =
                change > MostChanges
                    ? null
                    : await questions
                        .NewPasswordAsync(prompt, change, cancel)
                        .ConfigureAwait(false);
            if (fresh is null)
            {
                Spent = true;
                return false;
            }
            answer = await ChangeAsync(password, fresh).ConfigureAwait(false);
        }
        Spent |= answer.Result == LoginResult.Partial;
        return answer.Result == LoginResult.Accepted;
    }

    private Task<LoginAnswer> ChangeAsync(SecretText password, SecretText fresh) =>
        dialog.RequestAsync(
            (dialog.User, Password: password, Fresh: fresh),
            static (ref writer, state) =>
                LoginRequests.WriteNewPassword(
                    ref writer,
                    state.User,
                    state.Password.Span,
                    state.Fresh.Span
                ),
            continues: true,
            secret: true
        );
}
