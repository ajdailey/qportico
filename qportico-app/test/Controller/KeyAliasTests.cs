using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user reads about a key that is kept under a <c>HostKeyAlias</c>.</summary>
public sealed class KeyAliasTests : IDisposable
{
    private readonly ConfigScene _scene = new();

    public void Dispose() => _scene.Dispose();

    /// <summary>The answer counts for more hosts than the one in the question.</summary>
    [Theory]
    [InlineData("new")]
    [InlineData("other")]
    [InlineData("changed")]
    public void A_key_under_an_alias_is_said_to_be_that_of_every_host_with_it(string kind)
    {
        var key = FakeSsh.HostKey with { KeyName = "fa\u202e\nrm" };
        _scene.Services.Ssh.Login = async (questions, cancel) =>
        {
            switch (kind)
            {
                case "new":
                    await questions.TrustHostAsync(key, hasAuthority: false, cancel);
                    break;
                case "other":
                    await questions.TrustOtherKeyAsync(new(key, [], null), cancel);
                    break;
                default:
                    throw new SshException(SshFailure.HostKeyChanged, "mock") { HostKey = key };
            }
        };
        _scene.Open();
        _scene.Until(() =>
            _scene.Tab.Question is not null || _scene.Tab.Message?.Severity == MessageSeverity.Error
        );

        Assert.Contains(
            Messages.Format(UiText.HostKeyAlias, "fa rm"),
            _scene.Tab.Question?.Hint ?? _scene.Tab.Message!.Text,
            StringComparison.Ordinal
        );
    }
}
