using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Terminal;

/// <summary>
/// Shows a session's frames and passes keys, text and the mouse to it. It holds no screen of its
/// own: what the user does shows with the next frame.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The painter is freed when the control leaves the window."
)]
internal sealed class TerminalControl : Control
{
    /// <summary>The space around the cells.</summary>
    private const double _padding = 4;

    private readonly OsTraits _os;
    private readonly UiActivity _activity;
    private readonly ISessionInput _input;
    private readonly PictureCache _pictures;
    private readonly KeyMapper _mapper;
    private readonly KeyInput _keys;
    private readonly PointerInput _pointer;
    private readonly TerminalInputMethod _inputMethod;
    private TopLevel? _window;
    private FramePainter? _painter;
    private TerminalLook? _look;
    private TerminalSize? _size;
    private CellPixels _cell;
    private Rect _cursor;
    private string? _preedit;

    static TerminalControl()
    {
        FocusableProperty.OverrideDefaultValue<TerminalControl>(true);
        ClipToBoundsProperty.OverrideDefaultValue<TerminalControl>(true);
        ModifiedKeys.TakesAllProperty.OverrideDefaultValue<TerminalControl>(true);
#pragma warning disable CA2000 // Every terminal shows this cursor until the program ends.
        CursorProperty.OverrideDefaultValue<TerminalControl>(new Cursor(StandardCursorType.Ibeam));
#pragma warning restore CA2000
    }

    /// <summary>Creates a terminal.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="input">Receives what the user does.</param>
    /// <param name="activity">The trail of UI operations.</param>
    /// <param name="pictures">The bitmaps of the pictures in the frames.</param>
    internal TerminalControl(
        OsTraits os,
        ISessionInput input,
        UiActivity activity,
        PictureCache pictures
    )
    {
        _pictures = pictures;
        _os = os;
        _activity = activity;
        _input = input;
        _mapper = new KeyMapper(os.HasCommandKey);
        _keys = new KeyInput(input, _mapper, os.HasCommandKey);
        _pointer = new PointerInput(this, input, _mapper, activity);
        _inputMethod = new TerminalInputMethod(this);
        // Also those that the window handled, which are the presses and releases of Alt.
        const RoutingStrategies Bubble = RoutingStrategies.Bubble;
        AddHandler(KeyDownEvent, (_, e) => _keys.ModifierDown(e), Bubble, handledEventsToo: true);
        AddHandler(KeyUpEvent, (_, e) => _keys.Up(e), Bubble, handledEventsToo: true);
        TextInputMethodClientRequested += (_, request) => request.Client = _inputMethod;
    }

    /// <summary>The frame shown, or null before the first.</summary>
    internal TerminalFrame? Frame { get; private set; }

    /// <summary>True when the left Option key of macOS works as Alt.</summary>
    internal bool LeftOptionAsAlt { get; set; }

    /// <summary>The place of the cursor.</summary>
    internal Rect CursorBounds => _cursor;

    /// <summary>The size in cells, or null before the first layout.</summary>
    internal TerminalSize? Cells => _size;

    /// <summary>The font in use, once the control is in a window.</summary>
    internal CellFont? Font => _painter?.Font;

    /// <summary>Draws the frames, once the control is in a window.</summary>
    internal FramePainter? Painter => _painter;

    /// <summary>The place of the first cell.</summary>
    internal Point Origin =>
        Font is { } font
            ? new Point(
                Math.Round(_padding * font.Scaling) / font.Scaling,
                Math.Round(_padding * font.Scaling) / font.Scaling
            )
            : default;

    /// <summary>Applies the font and the colors.</summary>
    /// <param name="look">The font and colors.</param>
    internal void SetLook(TerminalLook look)
    {
        var sameFont =
            _look is { } old
            && (old.FontFamily, old.FontPoints) == (look.FontFamily, look.FontPoints);
        _look = look;
        if (!sameFont)
        {
            DropPainter();
            Fit();
        }
        InvalidateVisual();
    }

    /// <summary>Shows a frame.</summary>
    /// <param name="frame">The frame.</param>
    internal void Show(TerminalFrame frame)
    {
        Frame = frame;
        _pictures.Show(frame);
        MoveCursor();
        InvalidateVisual();
        (ControlAutomationPeer.FromElement(this) as TerminalPeer)?.FrameChanged();
    }

    /// <summary>
    /// Shows empty frames for the pictures until the next frame, which frees the memory of a terminal that is
    /// hidden.
    /// </summary>
    internal void DropPictures() => Frame = Frame?.WithoutPictures();

    /// <summary>Shows the text an input method composes.</summary>
    /// <param name="text">The text, or null.</param>
    internal void ShowPreedit(string? text)
    {
        _preedit = text;
        InvalidateVisual();
    }

    /// <summary>Returns the visible cell at a place, or the nearest one.</summary>
    /// <param name="place">The place.</param>
    internal (int Column, int Row) CellAt(Point place)
    {
        if (Font is not { } font)
        {
            return (0, 0);
        }
        var size = Frame?.Size ?? _size ?? new TerminalSize(1, 1);
        var at = place - Origin;
        return (
            (int)Math.Clamp(at.X / font.Width, 0, size.Columns - 1),
            (int)Math.Clamp(at.Y / font.Height, 0, size.Rows - 1)
        );
    }

    /// <summary>Returns the picture that shows at a place, or null.</summary>
    /// <param name="place">The place.</param>
    internal TerminalPicture? PictureAt(Point place)
    {
        if (Font is not { } font)
        {
            return null;
        }
        var at = place - Origin;
        return PictureChoice.At(
            Frame,
            (int)Math.Floor(at.X / font.Width),
            (int)Math.Floor(at.Y / font.Height)
        );
    }

    /// <summary>
    /// Returns how many rows a place is above the first row, or, negative, below the last; 0 within.
    /// </summary>
    /// <param name="place">The place.</param>
    internal int RowsPastEdge(Point place)
    {
        if (Font is not { } font || Frame is not { } frame)
        {
            return 0;
        }
        var y = place.Y - Origin.Y;
        var bottom = frame.Size.Rows * font.Height;
        return y < 0 ? 1 + (int)(-y / font.Height)
            : y > bottom ? -1 - (int)((y - bottom) / font.Height)
            : 0;
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context) =>
        _activity.Run("paint-terminal", () => Paint(context));

    private void Paint(DrawingContext context)
    {
        if (_look is not { } look)
        {
            return;
        }
        var background = Frame?.Background ?? look.Background;
        context.FillRectangle(
            new SolidColorBrush(Color.FromRgb(background.R, background.G, background.B)),
            new Rect(Bounds.Size)
        );
        if (_painter is not { } painter || Frame is not { } frame)
        {
            return;
        }
        painter.Draw(context, frame, look, Origin, IsFocused);
        if (!string.IsNullOrEmpty(_preedit))
        {
            painter.DrawPreedit(context, _preedit, frame, _cursor.Position);
        }
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this)!;
        _window.ScalingChanged += Rescale;
        Fit();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window!.ScalingChanged -= Rescale;
        _window = null;
        // Attaching it again measures the font again.
        DropPainter();
        DropPictures();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc/>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Fit();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // An accent that waits for its letter, or an input method, takes the next key.
        _mapper.LeftOptionAsAlt = LeftOptionAsAlt && string.IsNullOrEmpty(_preedit);
        e.Handled = e.Handled || _keys.Down(e);
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        // The toolkit opens the context menu when Shift+F10 goes up, but the program got the key.
        if (e.Key != Key.F10)
        {
            base.OnKeyUp(e);
        }
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (!e.Handled && e.Text is { Length: > 0 } text && !char.IsControl(text[0]))
        {
            _keys.Type(text);
            e.Handled = true;
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        _pointer.Pressed(e);
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer.Moved(e);
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        // First, as the toolkit opens the context menu for a release that is not handled.
        _pointer.Released(e);
        base.OnPointerReleased(e);
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pointer.Stop();
    }

    /// <inheritdoc/>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _pointer.Wheel(e);
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _input.Focus(true);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _preedit = null;
        _keys.ReleaseAll();
        _input.Focus(false);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new TerminalPeer(this);

    private void Rescale(object? sender, EventArgs e)
    {
        DropPainter();
        Fit();
        InvalidateVisual();
    }

    private void DropPainter()
    {
        _painter?.Dispose();
        _painter = null;
    }

    /// <summary>Measures the font when needed and reports the sizes when one changed.</summary>
    private void Fit()
    {
        if (_look is not { } look || _window is not { } window)
        {
            return;
        }
        if (_painter is null)
        {
            IEnumerable<string> families = look.FontFamily is { } family
                ? [family, .. _os.TerminalFonts]
                : _os.TerminalFonts;
            _painter = new FramePainter(
                new CellFont(families, look.FontPoints * _os.UnitsPerPoint, window.RenderScaling),
                _pictures
            );
            MoveCursor();
        }
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }
        var size = new TerminalSize(
            CellCount(Bounds.Width - (2 * Origin.X), _painter.Font.Width),
            CellCount(Bounds.Height - (2 * Origin.Y), _painter.Font.Height)
        );
        var cell = _painter.Font.Pixels;
        if (size != _size || cell != _cell)
        {
            (_size, _cell) = (size, cell);
            _input.Resize(size, cell);
        }
    }

    private static int CellCount(double length, double cell) =>
        (int)Math.Clamp((length / cell) + 0.001, 1, TerminalSize.Largest);

    private void MoveCursor()
    {
        if (Font is not { } font || Frame is not { } frame)
        {
            return;
        }
        var cursor = new Rect(
            Origin.X + (frame.Cursor.Column * font.Width),
            Origin.Y + (frame.Cursor.Row * font.Height),
            font.Width,
            font.Height
        );
        if (cursor != _cursor)
        {
            _cursor = cursor;
            _inputMethod.CursorMoved();
        }
    }
}
