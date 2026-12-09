#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Svg;
using Svg.Editor;
using Svg.Editor.Extensions;
using Svg.Editor.Gestures;
using Svg.Editor.Interfaces;
using Svg.Editor.UndoRedo;
using Svg.Interfaces;
using PointF = Svg.Interfaces.PointF;
using SvgColor = Svg.Interfaces.Color;

namespace Svg.Editor.Tools;

/// <summary>
/// The polyline tool, which the drawing library does not have: each tap places a point and the line runs on to it
/// from the one before. A tap on the last point, or a double tap (which places the last point), finishes it.
/// It works as the polygon tool does, but the line is left open and not filled.
/// </summary>
public sealed class CanvasPolylineTool : PolygonTool
{
    // how close to the last point a tap finishes the line, in screen pixels
    private const float FinishDistance = 10f;

    private Pen? _pen;
    private SolidBrush? _dot;

    public CanvasPolylineTool(IDictionary<string, object> properties, IUndoRedoService undoRedoService)
        : base(properties, undoRedoService)
    {
        // its settings are kept under its own name, beside the polygon tool's
        Name = "Polyline";
    }

    protected override Task OnTap(TapGesture tap)
    {
        if (!IsActive)
            return Task.CompletedTask;

        var point = Canvas.ScreenToCanvas(tap.Position);
        Canvas.SelectedElements.Clear();
        if (Points.Count > 0 && IsOn(Points[^1], point))
            Finish();
        else
            Points.Add(point);
        Canvas.FireInvalidateCanvas();
        return Task.CompletedTask;
    }

    protected override Task OnDoubleTap(DoubleTapGesture doubleTap)
    {
        if (!IsActive || Points.Count == 0)
            return Task.CompletedTask;

        var point = Canvas.ScreenToCanvas(doubleTap.Position);
        if (!IsOn(Points[^1], point))
            Points.Add(point);
        Finish();
        Canvas.FireInvalidateCanvas();
        return Task.CompletedTask;
    }

    // the line placed so far, and a dot on its last point, where a tap finishes it
    public override Task OnDraw(IRenderer renderer, ISvgDrawingCanvas ws)
    {
        if (Points.Count == 0)
            return Task.CompletedTask;

        var pixel = 1 / ws.ZoomFactor;
        _pen ??= SvgEngine.Factory.CreatePen(SvgEngine.Factory.CreateSolidBrush(SvgEngine.Factory.CreateColorFromArgb(125, 80, 210, 210)), 5);
        _dot ??= SvgEngine.Factory.CreateSolidBrush(SvgEngine.Factory.CreateColorFromArgb(255, 80, 210, 210));
        _pen.StrokeWidth = 5 * pixel;
        for (var i = 1; i < Points.Count; i++)
            renderer.DrawLine(Points[i - 1].X, Points[i - 1].Y, Points[i].X, Points[i].Y, _pen);

        // as the polygon tool marks its first point
        var radius = 5 * pixel;
        renderer.FillCircle(Points[^1].X - radius / 2, Points[^1].Y - radius / 2, radius, _dot);
        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        (_pen as IDisposable)?.Dispose();
        (_dot as IDisposable)?.Dispose();
        _pen = null;
        _dot = null;
        base.Dispose();
    }

    private bool IsOn(PointF point, PointF tap) =>
        Math.Abs(point.X - tap.X) <= FinishDistance / Canvas.ZoomFactor &&
        Math.Abs(point.Y - tap.Y) <= FinishDistance / Canvas.ZoomFactor;

    // a line of one point is none; a drawn one can be undone, and the select tool takes over as after a polygon
    private void Finish()
    {
        if (Points.Count < 2)
        {
            Reset();
            return;
        }

        var corners = new SvgPointCollection();
        corners.AddRange(Points.SelectMany(p => new SvgUnit[] { p.X, p.Y }));
        var polyline = new SvgPolyline
        {
            Points = corners,
            StrokeWidth = new SvgUnit(SvgUnitType.Pixel, DefaultStrokeWidth),
            Fill = SvgPaintServer.None,
            Stroke = new SvgColourServer(SvgColor.Create(0, 0, 0))
        };
        // the colour tool colours its line, not a fill
        polyline.AddConstraints(NoFillConstraint);

        var children = Canvas.Document.Children;
        UndoRedoService.ExecuteCommand(new UndoableActionCommand("Add polyline", _ =>
        {
            children.Add(polyline);
            Canvas.FireInvalidateCanvas();
        }, _ =>
        {
            children.Remove(polyline);
            Canvas.FireInvalidateCanvas();
        }));

        Reset();
        Canvas.ActiveTool = Canvas.Tools.First(t => t.ToolType == ToolType.Select);
    }
}
