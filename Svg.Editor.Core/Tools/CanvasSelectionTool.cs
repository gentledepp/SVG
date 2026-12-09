#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.ComponentModel;
using Svg;
using Svg.Editor;
using Svg.Editor.Gestures;
using Svg.Editor.Interfaces;
using Svg.Interfaces;
using PointF = Svg.Interfaces.PointF;
using RectangleF = Svg.Interfaces.RectangleF;
using SizeF = Svg.Interfaces.SizeF;

namespace Svg.Editor.Tools;

/// <summary>
/// The select tool of the canvas editor. What is selected is framed by a thin line striped black and white, which
/// shows on any picture. A rectangle, an ellipse or a line selected with a tap can be changed straight away: its
/// own tool takes it, as after the select tool's double tap (a tap beside it goes back to selecting).
/// </summary>
public sealed class CanvasSelectionTool(IUndoRedoService undoRedoService) : SelectionTool(undoRedoService)
{
    /// <summary>How wide the frame is, in screen pixels.</summary>
    private const float FrameWidth = 1.5f;

    /// <summary>How long each stripe of the frame is, in screen pixels.</summary>
    private const float StripeLength = 5f;

    private Pen? _black, _white;

    // the area being dragged open to select what is in it, on the screen
    private RectangleF? _area;

    // The shape tool a tap handed the selected shape to, and the kind of shape: a tap beside a shape of that kind
    // comes back here. The shape tools' own way back (their double tap's) is noted where only a tap on empty canvas
    // clears it, so a tool handed a shape once went back to selecting any time later; this one ends with the tool.
    private (ITool Tool, Type Shape)? _handedTo;

    public override async Task Initialize(ISvgDrawingCanvas ws)
    {
        await base.Initialize(ws);
        if (ws is INotifyPropertyChanged canvas)
        {
            canvas.PropertyChanged -= OnCanvasPropertyChanged;
            canvas.PropertyChanged += OnCanvasPropertyChanged;
        }
    }

    protected override async Task OnTap(TapGesture tap)
    {
        await base.OnTap(tap);
        if (!IsActive)
        {
            BackFromHandedTool(tap);
            return;
        }
        if (Canvas.SelectedElements.Count != 1)
            return;

        var shape = Canvas.SelectedElements[0];
        ITool? shapeTool = shape switch
        {
            SvgRectangle => Canvas.Tools.OfType<RectangleTool>().FirstOrDefault(),
            SvgEllipse => Canvas.Tools.OfType<EllipseTool>().FirstOrDefault(),
            SvgLine => Canvas.Tools.OfType<LineTool>().FirstOrDefault(),
            _ => null
        };
        if (shapeTool is null)
            return;

        // the tool takes up the selected shape as it is activated
        _handedTo = (shapeTool, shape.GetType());
        Canvas.ActiveTool = shapeTool;
        Canvas.FireToolCommandsChanged();
        Canvas.FireInvalidateCanvas();
    }

    // a tap beside any shape of the kind handed over, while its tool still has it: selecting again, nothing selected
    private void BackFromHandedTool(TapGesture tap)
    {
        if (_handedTo is not { } handed || !ReferenceEquals(Canvas.ActiveTool, handed.Tool))
            return;

        var hit = Canvas.GetElementsUnder<SvgVisualElement>(Canvas.GetPointerRectangle(tap.Position), (SelectionType)0,
                (HitTestResultMode)1, int.MaxValue, int.MaxValue)
            .Any(handed.Shape.IsInstanceOfType);
        if (hit)
            return;

        _handedTo = null;
        Canvas.SelectedElements.Clear();
        Canvas.ActiveTool = this;
        Canvas.FireToolCommandsChanged();
        Canvas.FireInvalidateCanvas();
    }

    // Another tool taken up (in the rail): the one handed a shape keeps no way back. The canvas tells of no change of
    // its active tool as such; the rail tells it the tools' commands changed.
    private void OnCanvasPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_handedTo is { } handed && Canvas.ActiveTool is { ToolUsage: ToolUsage.Explicit } active &&
            !ReferenceEquals(active, handed.Tool))
            _handedTo = null;
    }

    public override void Dispose()
    {
        if (Canvas is INotifyPropertyChanged canvas)
            canvas.PropertyChanged -= OnCanvasPropertyChanged;
        (_black as IDisposable)?.Dispose();
        (_white as IDisposable)?.Dispose();
        _black = _white = null;
        base.Dispose();
    }

    protected override async Task OnDrag(DragGesture drag)
    {
        await base.OnDrag(drag);
        if (!IsActive)
            return;

        _area = drag.State == DragState.Exit
            ? null
            : RectangleF.Create(
                PointF.Create(Math.Min(drag.Start.X, drag.Start.X + drag.Delta.Width), Math.Min(drag.Start.Y, drag.Start.Y + drag.Delta.Height)),
                SizeF.Create(Math.Abs(drag.Delta.Width), Math.Abs(drag.Delta.Height)));
    }

    public override void Reset()
    {
        base.Reset();
        _area = null;
    }

    public override void OnDocumentChanged(SvgDocument oldDocument, SvgDocument newDocument)
    {
        base.OnDocumentChanged(oldDocument, newDocument);
        _area = null;
    }

    // instead of the select tool's thick cyan frames
    public override Task OnDraw(IRenderer renderer, ISvgDrawingCanvas ws)
    {
        // the canvas is drawn zoomed: a screen pixel is 1 / zoom on it
        foreach (var element in ws.SelectedElements)
            DrawFrame(renderer, element.GetBoundingBox(null), 1 / ws.ZoomFactor);

        if (_area is { } area)
        {
            renderer.Graphics.Save();
            var toScreen = ws.GetCanvasTransformationMatrix();
            toScreen.Invert();
            renderer.Graphics.Concat(toScreen);
            DrawFrame(renderer, area, 1);
            renderer.Graphics.Restore();
        }

        return Task.CompletedTask;
    }

    // white all round, black stripes on it
    private void DrawFrame(IRenderer renderer, RectangleF box, float pixel)
    {
        _black ??= CreatePen(0);
        _white ??= CreatePen(255);
        _black.StrokeWidth = _white.StrokeWidth = FrameWidth * pixel;

        renderer.DrawRectangle(box, _white);
        var corners = new[]
        {
            PointF.Create(box.Left, box.Top), PointF.Create(box.Right, box.Top),
            PointF.Create(box.Right, box.Bottom), PointF.Create(box.Left, box.Bottom)
        };
        var stripe = StripeLength * pixel;
        for (var i = 0; i < corners.Length; i++)
        {
            var (from, to) = (corners[i], corners[(i + 1) % corners.Length]);
            var length = (float)Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2));
            if (length <= 0)
                continue;
            var (dx, dy) = ((to.X - from.X) / length, (to.Y - from.Y) / length);
            for (var at = 0f; at < length; at += 2 * stripe)
            {
                var end = Math.Min(at + stripe, length);
                renderer.DrawLine(from.X + dx * at, from.Y + dy * at, from.X + dx * end, from.Y + dy * end, _black);
            }
        }
    }

    private static Pen CreatePen(byte grey) =>
        SvgEngine.Factory.CreatePen(SvgEngine.Factory.CreateSolidBrush(SvgEngine.Factory.CreateColorFromArgb(255, grey, grey, grey)), FrameWidth);
}
