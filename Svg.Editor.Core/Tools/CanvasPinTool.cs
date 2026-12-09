#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Svg;
using Svg.Editor.Gestures;
using Svg.Editor.Interfaces;
using Svg.Editor.UndoRedo;
using Svg.Interfaces;
using Svg.Transforms;
using PointF = Svg.Interfaces.PointF;

namespace Svg.Editor.Tools;

/// <summary>
/// The pin tool as people expect it: a tap where there is no pin places one (and selects it), a tap on a pin
/// selects it. A selected pin takes the size and colour picked in the panel and can be dragged to another place.
/// The pin tool itself places a pin only on a long press.
/// </summary>
public sealed class CanvasPinTool(IDictionary<string, object> properties, IUndoRedoService undoRedoService)
    : PinTool(properties, undoRedoService)
{
    protected override async Task OnTap(TapGesture tap)
    {
        if (!IsActive || IsOnPin(tap.Position))
        {
            await base.OnTap(tap);
            return;
        }

        var before = Canvas.Document.Children.Count;
        await base.OnLongPress(new LongPressGesture(tap.Position));
        if (Canvas.Document.Children.Count > before && Canvas.Document.Children[^1] is SvgVisualElement pin)
        {
            Canvas.SelectedElements.Clear();
            Canvas.SelectedElements.Add(pin);
            Canvas.FireInvalidateCanvas();
        }
    }

    /// <summary>
    /// The SVG writer leaves out an empty text, so a pin saved with a sketch comes back without its empty label,
    /// which the pin tool takes for granted: resizing such a pin crashed (ArgumentOutOfRangeException in
    /// ChangePinSize), and colouring or labelling it reads the label too. Opened again, a pin gets its label back.
    /// </summary>
    public override void OnDocumentChanged(SvgDocument oldDocument, SvgDocument newDocument)
    {
        base.OnDocumentChanged(oldDocument, newDocument);
        if (newDocument is null)
            return;

        foreach (var pin in newDocument.Children.Where(c => c.CustomAttributes.ContainsKey(PinSizeAttributeKey) && c.Children.Count == 1))
        {
            // as the pin tool makes it: in the pin's colour, 10 high on a small pin up to 40 on an extra large one
            var size = Enum.TryParse<PinSize>(pin.CustomAttributes[PinSizeAttributeKey], out var pinSize) ? pinSize : PinSize.Medium;
            pin.Children.Add(new SvgText
            {
                TextAnchor = SvgTextAnchor.Middle,
                FontSize = 10f * ((int)size + 1),
                Fill = pin.Children[0].Fill,
                Stroke = pin.Children[0].Stroke
            });
        }
    }

    /// <summary>
    /// The pin tool resizes a pin to small with the medium pin's offset, so its tip leaves the point it was placed
    /// on (10 to the left, 28 up). This puts a small pin's tip back on its point; any other pin is left as it is.
    /// </summary>
    public static void KeepSmallPinOnItsPoint(SvgElement pin)
    {
        if (pin.CustomAttributes.GetValueOrDefault(PinSizeAttributeKey) != nameof(PinSize.Small) ||
            pin.CustomAttributes.GetValueOrDefault(PinFillAttributeKey) != "Holey" || pin.Children.Count == 0)
            return;

        // as the pin tool places a new small pin: the shape (20 x 28) with its tip on the pin's point
        var shape = pin.Children[0];
        foreach (var translate in shape.Transforms.OfType<SvgTranslate>().ToList())
            shape.Transforms.Remove(translate);
        shape.Transforms.Add(new SvgTranslate(-10, -28));
    }

    /// <summary>
    /// Resizes <paramref name="pins"/> (those not that size already) as one step to undo. The pin tool's own command
    /// resizes the first pin selected only, from an <c>async void</c>, and registers an empty step: undo did not take
    /// a size back, and a pin selected behind something else crashed it. Its resizing itself is used as it is.
    /// </summary>
    public void Resize(IReadOnlyList<SvgElement> pins, PinSize size)
    {
        var changing = pins.Where(p => SizeOf(p) != size && p.Parent != null).ToList();
        if (changing.Count == 0)
            return;

        // the tool resizes a pin in place and puts it on top: undo puts each back at its place, lowest first
        var before = changing.Select(PinLook.Of).ToList();
        var places = changing.Select(p => (Pin: p, Parent: p.Parent, Index: p.Parent.Children.IndexOf(p)))
            .OrderBy(p => p.Index).ToList();
        List<PinLook>? after = null;

        UndoRedoService.ExecuteCommand(new UndoableActionCommand("Change pin size", _ =>
        {
            if (after is null)
            {
                foreach (var pin in changing)
                {
                    ChangePinSize(pin, size);
                    KeepSmallPinOnItsPoint(pin);
                }
                after = changing.Select(PinLook.Of).ToList();
            }
            else
            {
                foreach (var look in after)
                {
                    look.Apply();
                    look.Pin.Parent?.Children.Remove(look.Pin);
                    places.First(p => ReferenceEquals(p.Pin, look.Pin)).Parent.Children.Add(look.Pin);
                }
            }
            Canvas.FireInvalidateCanvas();
        }, _ =>
        {
            foreach (var look in before)
                look.Apply();
            foreach (var (pin, parent, index) in places)
            {
                pin.Parent?.Children.Remove(pin);
                parent.Children.Insert(Math.Min(index, parent.Children.Count), pin);
            }
            Canvas.FireInvalidateCanvas();
        }));
    }

    /// <summary>The size of a pin; null for anything else.</summary>
    public static PinSize? SizeOf(SvgElement element) =>
        element.CustomAttributes.TryGetValue(PinSizeAttributeKey, out var value) && Enum.TryParse<PinSize>(value, out var size)
            ? size
            : null;

    /// <summary>Whether <paramref name="element"/> is a pin (the group, not a part of it).</summary>
    public static bool IsPin(SvgElement element) => element.CustomAttributes.ContainsKey(PinSizeAttributeKey);

    /// <summary>What resizing a pin changes: its shape, its label's size and place, its size and fill attributes.</summary>
    private sealed record PinLook(SvgElement Pin, SvgElement Shape, SvgUnit? LabelSize, List<SvgTransform>? LabelTransforms,
        Dictionary<string, string> Attributes)
    {
        public static PinLook Of(SvgElement pin)
        {
            var label = pin.Children.Count > 1 ? pin.Children[1] : null;
            return new PinLook(pin, pin.Children[0], label?.FontSize, label?.Transforms.ToList(),
                pin.CustomAttributes.ToDictionary(a => a.Key, a => a.Value));
        }

        public void Apply()
        {
            if (!ReferenceEquals(Pin.Children[0], Shape))
                Pin.Children[0] = Shape;
            if (Pin.Children.Count > 1 && LabelSize is { } size && LabelTransforms != null)
            {
                var label = Pin.Children[1];
                label.FontSize = size;
                label.Transforms.Clear();
                foreach (var transform in LabelTransforms)
                    label.Transforms.Add(transform);
            }
            foreach (var (key, value) in Attributes)
                Pin.CustomAttributes[key] = value;
        }
    }

    /// <summary>Whether <paramref name="element"/> is a pin, or part of one.</summary>
    public static bool IsPinOrInPin(SvgElement? element)
    {
        for (var e = element; e != null; e = e.Parent)
            if (e.CustomAttributes.ContainsKey(PinSizeAttributeKey))
                return true;
        return false;
    }

    private bool IsOnPin(PointF position) =>
        Canvas.GetElementsUnder<SvgVisualElement>(Canvas.GetPointerRectangle(position), (SelectionType)0,
                (HitTestResultMode)1, int.MaxValue, int.MaxValue)
            .Any(e => IsPinOrInPin(e));
}
