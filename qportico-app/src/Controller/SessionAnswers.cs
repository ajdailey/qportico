using System.Runtime.InteropServices;
using System.Security.Cryptography;
using QPortico.App.Session;
using QPortico.Core.Security;
using QPortico.Core.Ssh;

namespace QPortico.App.Controller;

/// <summary>
/// Passes the user's answers to the questions of a session, and gives those that the user gave for good. Runs on the UI
/// thread.
/// </summary>
/// <param name="owner">Has the answers for good.</param>
/// <param name="clock">Measures the time to read a question.</param>
/// <param name="ask">Shows a question again.</param>
/// <param name="cancel">Ends the attempt.</param>
/// <param name="told">Called when the user has read a question about the route.</param>
internal sealed class SessionAnswers(
    SessionsController owner,
    TimeProvider clock,
    Action<SessionQuestion> ask,
    Action cancel,
    Action<RouteQuestion> told
)
{
    /// <summary>Answers a question that the user has answered for good.</summary>
    /// <returns>False when the user has to answer it.</returns>
    internal bool TryAnswer(SessionQuestion question)
    {
        switch (question)
        {
            case ProgramQuestion program when owner.Commands.Contains(program.Program):
                program.Answer(true);
                return true;
            case RouteQuestion route when owner.Routes.Contains(route.Doubt):
                route.Answer(true);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Passes the answer on. Declining a login's question ends the attempt.</summary>
    internal void Answer(SessionQuestion question, IReadOnlyList<SecretText>? answers)
    {
        switch (question)
        {
            case TrustQuestion trust:
                trust.Answer(answers is null ? SshTrust.No : SshTrust.Always);
                break;
            case RouteQuestion route:
                told(route);
                if (answers is not null)
                {
                    owner.Routes.Add(route.Doubt);
                }
                route.Answer(answers is not null);
                break;
            case ProgramQuestion program:
                program.Answer(answers is not null);
                break;
            case PassphraseQuestion passphrase:
                passphrase.Answer(answers?[0]);
                break;
            case PasswordQuestion password when answers is not null:
                password.Answer(answers[0]);
                break;
            case ProxyPasswordQuestion password when answers is not null:
                password.Answer(answers[0]);
                break;
            case NewPasswordQuestion fresh when answers is not null:
                Answer(fresh, answers[0], answers[1]);
                break;
            case AgentUseQuestion agent:
                if (!agent.TryAnswer(answers is not null, clock))
                {
                    ask(agent);
                }
                break;
            case HostQuestion host when answers is not null:
                host.Answer(answers);
                break;
            default:
                cancel();
                break;
        }
    }

    /// <summary>Trusts the host's key for this connection, or allows a command for good.</summary>
    internal void AnswerAlternative(SessionQuestion question)
    {
        if (question is ProgramQuestion program)
        {
            owner.Commands.Add(program.Program);
            program.Answer(true);
            return;
        }
        ((TrustQuestion)question).Answer(SshTrust.Once);
    }

    /// <summary>Takes the new password when both fields have the same one, and asks again if not.</summary>
    private void Answer(NewPasswordQuestion question, SecretText first, SecretText second)
    {
        using (second)
        {
            if (
                CryptographicOperations.FixedTimeEquals(
                    MemoryMarshal.AsBytes(first.Span),
                    MemoryMarshal.AsBytes(second.Span)
                )
            )
            {
                question.Answer(first);
                return;
            }
        }
        first.Dispose();
        question.Differed = true;
        ask(question);
    }
}
