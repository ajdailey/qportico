namespace QPortico.Ssh.Client.Wire;

/// <summary>A refused login, or one step of it done (RFC 4252 Sec 5.1).</summary>
/// <param name="Methods">The methods that can go on.</param>
/// <param name="PartialSuccess">True when the request was accepted but more are needed.</param>
internal sealed record LoginFailure(IReadOnlyList<string> Methods, bool PartialSuccess)
{
    internal static LoginFailure Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.LoginFailure);
        var message = new LoginFailure(reader.ReadNameList(), reader.ReadBoolean());
        reader.End();
        return message;
    }
}

/// <summary>Text to show before the login (RFC 4252 Sec 5.4).</summary>
internal sealed record Banner(string Text)
{
    internal static Banner Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.Banner);
        var message = new Banner(reader.ReadText(WireLimits.Banner));
        reader.SkipLanguage();
        reader.End();
        return message;
    }
}

/// <summary>The host would take this key (RFC 4252 Sec 7). The caller compares both fields.</summary>
internal sealed record PublicKeyOk(string Algorithm, ReadOnlyMemory<byte> Key)
{
    internal static PublicKeyOk Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.PublicKeyOk);
        var message = new PublicKeyOk(reader.ReadName(), reader.ReadString().ToArray());
        reader.End();
        return message;
    }
}

/// <summary>The host takes a mechanism (RFC 4462 Sec 3.3).</summary>
internal static class KerberosResponse
{
    /// <summary>Requires that it is the one we named.</summary>
    internal static void Check(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.KerberosResponse);
        if (!reader.ReadString(WireLimits.Name).SequenceEqual(LoginRequests.KerberosMechanism))
        {
            throw new ProtocolException("The host picks a mechanism that was not named.");
        }
        reader.End();
    }
}

/// <summary>The host's token, which the system's library reads (RFC 4462 Sec 3.4).</summary>
internal static class KerberosToken
{
    /// <returns>The token; it points into the message.</returns>
    internal static ReadOnlySpan<byte> Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.KerberosToken);
        var token = reader.ReadString();
        reader.End();
        return token;
    }
}

/// <summary>Why the host does not take a ticket (RFC 4462 Sec 3.8).</summary>
/// <param name="Major">The status of the interface.</param>
/// <param name="Minor">The status of the mechanism.</param>
/// <param name="Text">Cleaned.</param>
internal sealed record KerberosError(uint Major, uint Minor, string Text)
{
    internal static KerberosError Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.KerberosError);
        var message = new KerberosError(
            reader.ReadUInt32(),
            reader.ReadUInt32(),
            reader.ReadText()
        );
        reader.SkipLanguage();
        reader.End();
        return message;
    }
}

/// <summary>The host demands a new password (RFC 4252 Sec 8).</summary>
internal sealed record PasswordChangeRequest(string Prompt)
{
    internal static PasswordChangeRequest Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.PasswordChangeRequest);
        var message = new PasswordChangeRequest(reader.ReadText(WireLimits.Question));
        reader.SkipLanguage();
        reader.End();
        return message;
    }
}

/// <summary>One question of the host.</summary>
/// <param name="Text">Cleaned.</param>
/// <param name="Echo">Whether the answer may show while the user types.</param>
internal sealed record Question(string Text, bool Echo);

/// <summary>Questions of the host (RFC 4256 Sec 3.2).</summary>
internal sealed record QuestionRequest(
    string Title,
    string Instruction,
    IReadOnlyList<Question> Questions
)
{
    internal static QuestionRequest Parse(ReadOnlySpan<byte> payload)
    {
        var reader = Payload.Open(payload, MessageType.QuestionRequest);
        var title = reader.ReadText();
        var instruction = reader.ReadText(WireLimits.Question);
        reader.SkipLanguage();
        var count = reader.ReadUInt32();
        if (count > WireLimits.Questions)
        {
            throw new ProtocolException($"The host asks {count} questions at once.");
        }
        var questions = new Question[count];
        for (var i = 0; i < questions.Length; i++)
        {
            var text = WireReader.Clean(
                reader.ReadString(WireLimits.Question),
                WireLimits.Question
            );
            questions[i] = new Question(text, reader.ReadBoolean());
        }
        reader.End();
        return new QuestionRequest(title, instruction, questions);
    }
}
