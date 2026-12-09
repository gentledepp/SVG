#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Svg;
using Svg.Editor.Extensions;
using Svg.Editor.Gestures;
using Svg.Editor.Interfaces;
using Svg.Editor.UndoRedo;
using Svg.Interfaces;
using Svg.Transforms;
using PointF = Svg.Interfaces.PointF;
using SvgColor = Svg.Interfaces.Color;

namespace Svg.Editor.Tools;

/// <summary>
/// The text tool, writing on the canvas itself where the view can show the text being written
/// (<see cref="WritesInline"/>): a tap where there is no text starts a new one there; a tap on a text selects it
/// (and it can be dragged), a tap on the selected text or a double tap writes in it again; a tap beside it is done.
/// Without that view it asks with a dialog, as the text tool does.
/// </summary>
/// <remarks>
/// The text tool's double tap also reached the label of a pin, which is a text too, and crashed asking for a font
/// size the tool does not know; neither way of writing touches a pin's label here.
/// </remarks>
public sealed class CanvasTextTool(IDictionary<string, object> properties, IUndoRedoService undoRedoService)
    : TextTool(properties, undoRedoService), ISupportMoving
{
    /// <summary>The distance between the lines of a text, in multiples of its font size.</summary>
    public const float LineHeight = 1.25f;

    private SvgText? _editing;
    private bool _editingIsNew;
    private string _formerContent = "";

    // A new text is put on the canvas when it is done, as one step to undo ("Add text"); while it is written the
    // view shows it. On the canvas from the start, the colour tool's colouring of it and every size or colour picked
    // while writing were steps to undo of their own, before the text itself.
    private SvgDocument? _newTextDocument;

    /// <summary>Set by the view when it shows the text being written; else the dialog asks for it.</summary>
    public bool WritesInline { get; set; }

    /// <summary>The text being written in; hidden on the canvas while the view shows it.</summary>
    public SvgText? Editing => _editing;

    /// <summary>Whether the text being written is a new one, not on the canvas until it is done.</summary>
    public bool EditingIsNew => _editing != null && _editingIsNew;

    /// <summary>Where the text being written starts on the canvas (its top left corner).</summary>
    public PointF? Anchor { get; private set; }

    /// <summary>What has been written so far; lines are separated by "\n".</summary>
    public string Content { get; set; } = "";

    /// <summary>Writing has started or ended.</summary>
    public event EventHandler? EditingChanged;

    // another tool taken up, or the tool put away, ends the writing
    public override bool IsActive
    {
        get => base.IsActive;
        set
        {
            if (!value)
                EndEditing();
            base.IsActive = value;
        }
    }

    protected override async Task OnTap(TapGesture tap)
    {
        if (!WritesInline)
        {
            if (!PinTextUnder(tap.Position))
                await base.OnTap(tap);
            return;
        }

        if (!IsActive)
            return;

        var hit = TextUnder(tap.Position);
        if (_editing is { } editing)
        {
            EndEditing();
            if (hit != null && !ReferenceEquals(hit, editing))
                Select(hit);
            return;
        }

        if (hit != null)
        {
            if (Canvas.SelectedElements.Contains(hit))
                StartEditing(hit);
            else
                Select(hit);
            return;
        }

        if (Canvas.SelectedElements.Count > 0)
        {
            Canvas.SelectedElements.Clear();
            Canvas.FireInvalidateCanvas();
            return;
        }

        StartNew(tap.Position);
    }

    protected override async Task OnDoubleTap(DoubleTapGesture doubleTap)
    {
        var hit = TextUnder(doubleTap.Position);
        if (hit is null)
            return;

        if (!WritesInline)
        {
            if (!PinTextUnder(doubleTap.Position))
                await base.OnDoubleTap(doubleTap);
            return;
        }

        if (!IsActive)
        {
            if (Canvas.ActiveTool?.ToolType != ToolType.Select)
                return;
            Canvas.ActiveTool = this;
            Canvas.FireToolCommandsChanged();
        }

        if (!ReferenceEquals(_editing, hit))
            StartEditing(hit);
    }

    /// <summary>Starts writing in <paramref name="text"/> (one already on the canvas).</summary>
    public void StartEditing(SvgText text)
    {
        EndEditing();
        var box = text.GetBoundingBox(null);
        Begin(text, isNew: false, PointF.Create(box.X, box.Y));
    }

    /// <summary>Ends the writing: what was written is kept (and can be undone), an empty text is removed.</summary>
    public void EndEditing()
    {
        if (_editing is not { } text)
            return;

        _editing = null;
        Anchor = null;
        text.Visible = true;

        var content = Content.Replace("\r\n", "\n").TrimEnd('\n');
        var parent = text.Parent;
        if (_editingIsNew)
        {
            // an empty one was never on the canvas, and one begun on a document that has been replaced since stays off it
            var document = _newTextDocument;
            _newTextDocument = null;
            if (!string.IsNullOrWhiteSpace(content) && document != null && ReferenceEquals(document, Canvas.Document))
            {
                SetContent(text, content);
                // the colour and stroke tools style it as it is added, within this step
                UndoRedoService.ExecuteCommand(new UndoableActionCommand("Add text", _ =>
                {
                    if (!document.Children.Contains(text))
                        document.Children.Add(text);
                    Canvas.FireInvalidateCanvas();
                }, _ =>
                {
                    document.Children.Remove(text);
                    Canvas.FireInvalidateCanvas();
                }));
            }
        }
        else if (string.IsNullOrWhiteSpace(content))
        {
            // undone, it goes back where it was among the others, not on top of them
            var index = parent?.Children.IndexOf(text) ?? -1;
            UndoRedoService.ExecuteCommand(new UndoableActionCommand("Remove text", _ =>
            {
                parent?.Children.Remove(text);
                Canvas.FireInvalidateCanvas();
            }, _ =>
            {
                if (parent != null && !parent.Children.Contains(text))
                    parent.Children.Insert(Math.Clamp(index, 0, parent.Children.Count), text);
                Canvas.FireInvalidateCanvas();
            }));
        }
        else if (content != _formerContent)
        {
            var former = _formerContent;
            UndoRedoService.ExecuteCommand(new UndoableActionCommand("Edit text", _ =>
            {
                SetContent(text, content);
                Canvas.FireInvalidateCanvas();
            }, _ =>
            {
                SetContent(text, former);
                Canvas.FireInvalidateCanvas();
            }));
        }

        Canvas.FireInvalidateCanvas();
        Canvas.FireToolCommandsChanged();
        EditingChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Gives <paramref name="text"/> another font size, its lines moving apart or together with it.</summary>
    public void SetFontSize(SvgText text, float size) => SetFontSize([text], size);

    /// <summary>
    /// Sizes every one of <paramref name="texts"/>, as one step to undo; a new text being written (not on the canvas
    /// yet) takes the size as it is, the step to undo it is its "Add text".
    /// </summary>
    public void SetFontSize(IReadOnlyList<SvgText> texts, float size)
    {
        var fontSize = new SvgUnit(SvgUnitType.Pixel, size);
        if (EditingIsNew && texts.Contains(_editing))
            ApplyFontSize(_editing!, fontSize);

        var placed = texts.Where(t => !(EditingIsNew && ReferenceEquals(t, _editing))).ToList();
        if (placed.Count == 0)
            return;

        var former = placed.Select(t => (Text: t, t.FontSize)).ToList();
        UndoRedoService.ExecuteCommand(new UndoableActionCommand("Change font size", _ =>
        {
            foreach (var text in placed)
                ApplyFontSize(text, fontSize);
        }, _ =>
        {
            foreach (var (text, formerSize) in former)
                ApplyFontSize(text, formerSize);
        }));
    }

    /// <summary>
    /// Colours the new text being written (not on the canvas yet, so not the colour tool's to colour); false when no
    /// new text is being written.
    /// </summary>
    public bool ColourNewText(string hex)
    {
        if (!EditingIsNew)
            return false;

        _editing!.Fill = new SvgColourServer(SvgColor.Create(hex));
        return true;
    }

    private void StartNew(PointF position)
    {
        var at = Canvas.ScreenToCanvas(position);
        var size = FontSizes.Length == 0 ? 16f : FontSizes[Math.Clamp(SelectedFontSizeIndex, 0, FontSizes.Length - 1)];
        // in the colour the colour tool will give it when it is put on the canvas
        var colour = Canvas.Tools.OfType<ColorTool>().FirstOrDefault()?.HexColor is { Length: > 0 } hex
            ? SvgColor.Create(hex)
            : SvgColor.Create(0, 0, 0);
        var text = new SvgText
        {
            FontSize = new SvgUnit(SvgUnitType.Pixel, size),
            Fill = new SvgColourServer(colour),
            Stroke = SvgPaintServer.None
        };
        // the first line's baseline one font size below where it was tapped: the text starts there
        text.Transforms.Add(new SvgTranslate(at.X, at.Y + size));
        _newTextDocument = Canvas.Document;
        Begin(text, isNew: true, at);
    }

    private void Begin(SvgText text, bool isNew, PointF anchor)
    {
        _editing = text;
        _editingIsNew = isNew;
        Anchor = anchor;
        _formerContent = isNew ? "" : ContentOf(text);
        Content = _formerContent;
        text.Visible = false;
        Canvas.SelectedElements.Clear();
        Canvas.FireInvalidateCanvas();
        Canvas.FireToolCommandsChanged();
        EditingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Select(SvgText text)
    {
        Canvas.SelectedElements.Clear();
        Canvas.SelectedElements.Add(text);
        Canvas.FireInvalidateCanvas();
    }

    // the text (not one of its lines) under the pointer; a pin's label or a text that may not change is none
    private SvgText? TextUnder(PointF position) =>
        Canvas.GetElementsUnderPointer<SvgTextBase>(position, (SelectionType)1, int.MaxValue)
            .Select(Outermost)
            .OfType<SvgText>()
            .FirstOrDefault(t => !CanvasPinTool.IsPinOrInPin(t) && !IsConstrained(t));

    private bool PinTextUnder(PointF position) =>
        Canvas.GetElementsUnderPointer<SvgTextBase>(position, (SelectionType)1, int.MaxValue)
            .Any(t => CanvasPinTool.IsPinOrInPin(t));

    private static SvgTextBase Outermost(SvgTextBase text)
    {
        while (text.Parent is SvgTextBase parent)
            text = parent;
        return text;
    }

    private static bool IsConstrained(SvgElement element) =>
        element.HasConstraints(ImmutableTextConstraint) || element.Children.Any(IsConstrained);

    /// <summary>The text's lines, separated by "\n".</summary>
    public static string ContentOf(SvgText text) =>
        !string.IsNullOrWhiteSpace(text.Text)
            ? text.Text
            : string.Join("\n", text.Children.OfType<SvgTextSpan>().Select(span => span.Text));

    // One line is the text's own; more are lines (tspans) a font size and a quarter apart. A text read from a saved
    // sketch keeps what it says in its nodes (its words, or its lines), and the writer writes only those when there
    // are any: they go, or the old words are what is saved.
    private static void SetContent(SvgText text, string content)
    {
        var lines = content.Split('\n');
        text.Nodes.Clear();
        text.Children.Clear();
        if (lines.Length == 1)
        {
            text.Text = lines[0];
            return;
        }

        text.Text = null;
        var size = text.FontSize.Value;
        for (var i = 0; i < lines.Length; i++)
        {
            var span = new SvgTextSpan
            {
                Text = lines[i],
                X = [0f],
                Y = [size * LineHeight * i]
            };
            span.Nodes.Add(new SvgContentNode { Content = lines[i] });
            text.Children.Add(span);
        }
    }

    private void ApplyFontSize(SvgText text, SvgUnit size)
    {
        // the first line's top stays where it is and the text grows downwards, as the text box it is written in
        // does: its baseline, one font size below that top, moves with the size
        var grows = size.Value - text.FontSize.Value;
        if (grows != 0)
        {
            var last = text.Transforms.Count > 0 ? text.Transforms[^1] as SvgTranslate : null;
            if (last != null)
                text.Transforms.Remove(last);
            text.Transforms.Add(new SvgTranslate(last?.X ?? 0, (last?.Y ?? 0) + grows));
        }

        text.FontSize = size;
        var spans = text.Children.OfType<SvgTextSpan>().ToList();
        var top = spans.FirstOrDefault()?.Y.FirstOrDefault().Value ?? 0;
        for (var i = 0; i < spans.Count; i++)
        {
            if (spans[i].FontSize.Value > 0)
                spans[i].FontSize = size;
            if (spans.Count > 1)
                spans[i].Y = [top + size.Value * LineHeight * i];
        }
        Canvas.FireInvalidateCanvas();
    }
}
