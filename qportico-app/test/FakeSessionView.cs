using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests;

/// <summary>Records what a session shows. Takes an update as soon as it is asked for.</summary>
internal sealed class FakeSessionView(FakeMainView owner) : ISessionView
{
    private Action<IReadOnlyList<SecretText>?>? _answered;
    private Action? _alternative;

    public bool IsShown => owner.SelectedSession == this;

    public IPictureCache Pictures => Bitmaps;

    /// <summary>The picture an open menu holds.</summary>
    internal TerminalPicture? Held { get; set; }

    public TerminalPicture? Picture => Held ?? PictureChoice.Lowest(Frame);

    internal FakePictures Bitmaps { get; } = new();

    internal ISessionInput Input { get; private set; } = null!;

    internal string Title { get; private set; } = "";

    internal string Destination { get; private set; } = "";

    internal bool Attention { get; private set; }

    internal TerminalLook Look { get; private set; } = null!;

    internal TerminalFrame? Frame { get; private set; }

    /// <summary>Every frame it got.</summary>
    internal List<TerminalFrame> Frames { get; } = [];

    internal SessionMessage? Message { get; private set; }

    internal IReadOnlyList<HostBanner>? Banners { get; private set; }

    /// <summary>The texts of all banners, without their marks.</summary>
    internal string? Banner =>
        Banners is null ? null : string.Join("\n\n", Banners.Select(each => each.Text));

    internal QuestionForm? Question { get; private set; }

    /// <summary>What the fake emulator has written, or empty.</summary>
    internal string Screen => Frame?.Row(0)[0].Text ?? "";

    public void Attach(ISessionInput input) => Input = input;

    public void SetTitle(string title, string destination) =>
        (Title, Destination) = (title, destination);

    public void SetAttention(bool waiting) => Attention = waiting;

    public void SetLook(TerminalLook look) => Look = look;

    internal bool LeftOptionAsAlt { get; private set; }

    public void SetLeftOptionAsAlt(bool isAlt) => LeftOptionAsAlt = isAlt;

    public void RequestUpdate() => Input.Update();

    public void ShowFrame(TerminalFrame frame)
    {
        Frame = frame;
        Frames.Add(frame);
        Input.PictureChanged();
    }

    public void ShowMessage(SessionMessage? message) => Message = message;

    public void ShowBanner(IReadOnlyList<HostBanner>? banners) => Banners = banners;

    public void Ask(
        QuestionForm form,
        Action<IReadOnlyList<SecretText>?> answered,
        Action? alternative = null
    )
    {
        (Question, _answered, _alternative) = (form, answered, alternative);
        Watch();
    }

    /// <summary>What the view tells when the tab, the window or the question has changed.</summary>
    internal void Watch()
    {
        if (Question is { ComesUnasked: true })
        {
            Input.SeeQuestion(false);
            Input.SeeQuestion(IsShown && owner.IsActive);
        }
    }

    /// <summary>How often the focus moved into the question.</summary>
    internal int Entered { get; private set; }

    public void FocusQuestion() => Entered++;

    public void EndQuestion() => (Question, _answered, _alternative) = (null, null, null);

    /// <summary>Takes the second button that goes on.</summary>
    internal void ChooseAlternative()
    {
        var alternative = _alternative!;
        EndQuestion();
        alternative();
    }

    /// <summary>Answers the question as the view does: it goes first.</summary>
    internal void Answer(params string[]? answers)
    {
        var answered = _answered!;
        EndQuestion();
        answered(answers?.Select(answer => new SecretText(answer)).ToArray());
    }
}
