using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Login;

/// <summary>Whatever the host asks, in its own words (RFC 4256).</summary>
/// <param name="dialog">Sends the requests.</param>
/// <param name="questions">Asks the user.</param>
/// <param name="cancel">Ends the login.</param>
internal sealed class InteractiveLogin(
    LoginDialog dialog,
    ISshQuestions questions,
    CancellationToken cancel
) : ILoginMethod
{
    internal const int MostRounds = 3;

    /// <summary>The most times a host can ask before it refuses or accepts.</summary>
    internal const int MostRequests = 20;

    private int _round;

    public string Name => "keyboard-interactive";

    public bool Spent { get; private set; }

    public async Task<bool> TryAsync()
    {
        Spent = ++_round == MostRounds;
        var answer = await dialog
            .RequestAsync(
                dialog.User,
                static (ref writer, user) => LoginRequests.WriteInteractive(ref writer, user),
                continues: true
            )
            .ConfigureAwait(false);
        for (var requests = 1; answer.Result == LoginResult.Continues; requests++)
        {
            if (requests > MostRequests)
            {
                throw new ProtocolException($"The host asks more than {MostRequests} times.");
            }
            var request = QuestionRequest.Parse(answer.Payload.Span);
            var answers = await AskAsync(request).ConfigureAwait(false);
            if (answers is null)
            {
                Spent = true;
                return false;
            }
            try
            {
                answer = await AnswerAsync(request, answers).ConfigureAwait(false);
            }
            finally
            {
                foreach (var each in answers)
                {
                    each.Dispose();
                }
            }
        }
        Spent |= answer.Result == LoginResult.Partial;
        return answer.Result == LoginResult.Accepted;
    }

    private Task<LoginAnswer> AnswerAsync(
        QuestionRequest request,
        IReadOnlyList<SecretText> answers
    ) =>
        answers.Count == request.Questions.Count
            ? dialog.RequestAsync(
                answers,
                static (ref writer, all) => LoginRequests.WriteAnswers(ref writer, all),
                continues: true,
                secret: true
            )
            : throw new InvalidOperationException(
                "The number of answers is not that of the questions."
            );

    private async Task<IReadOnlyList<SecretText>?> AskAsync(QuestionRequest request)
    {
        // Hosts send an empty request as the last step.
        if (request is { Title: "", Instruction: "", Questions: [] })
        {
            return [];
        }
        return await questions
            .AnswerAsync(
                new SshInteractiveRequest(
                    request.Title,
                    request.Instruction,
                    [
                        .. request.Questions.Select(each => new SshInteractiveQuestion(
                            each.Text,
                            Secret: !each.Echo
                        )),
                    ]
                ),
                cancel
            )
            .ConfigureAwait(false);
    }
}
