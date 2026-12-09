#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Globalization;
using Svg;
using Svg.Editor.Extensions;
using Svg.Editor.Interfaces;
using Svg.Editor.UndoRedo;
using Svg.Interfaces;
using PointF = Svg.Interfaces.PointF;
using SvgColor = Svg.Interfaces.Color;

namespace Svg.Editor.Tools;

/// <summary>
/// The line width and style of the selected shapes. The drawing library's stroke tool sets them on the first shape
/// selected only, so with several selected one of them changed and the others kept theirs.
/// </summary>
public static class ShapeStroke
{
    /// <summary>Whether <paramref name="element"/> has a line the stroke tool styles (as the library decides it).</summary>
    public static bool CanStyle(SvgVisualElement element) =>
        element is SvgLine or SvgPath or SvgEllipse or SvgRectangle or SvgPolygon;

    /// <summary>The stroke-dasharray of <paramref name="element"/> as the stroke tool lists them ("none" for a solid line).</summary>
    public static string DashesOf(SvgElement element) =>
        element.StrokeDashArray is { Count: > 0 } dashes ? dashes.ToString() : "none";

    /// <summary>
    /// The line style (<paramref name="dashIndex"/>) and/or width (<paramref name="widthIndex"/>) picked: given to
    /// every selected shape with a line (one step to undo), and what is drawn next.
    /// </summary>
    public static void Pick(ISvgDrawingCanvas canvas, StrokeStyleTool tool, int? dashIndex, int? widthIndex)
    {
        Set(canvas.SelectedElements.Where(CanStyle).ToList(), tool, dashIndex, widthIndex, SvgEngine.Resolve<IUndoRedoService>(),
            canvas.FireInvalidateCanvas);
        if (dashIndex is { } dash)
            tool.SelectedStrokeDashIndex = dash;
        if (widthIndex is { } width)
            tool.SelectedStrokeWidthIndex = width;
        canvas.FireInvalidateCanvas();
    }

    /// <summary>
    /// Sets the line style (<paramref name="dashIndex"/>) and/or the width (<paramref name="widthIndex"/>) of the
    /// stroke tool's lists on <paramref name="shapes"/>; what is null each shape keeps. One step to undo, none when
    /// every shape has them already; <paramref name="invalidate"/> redraws the canvas when it is undone or redone.
    /// </summary>
    public static void Set(IReadOnlyList<SvgVisualElement> shapes, StrokeStyleTool tool, int? dashIndex, int? widthIndex,
        IUndoRedoService undoRedoService, Action invalidate)
    {
        // as the stroke tool sets them
        var dashes = dashIndex is { } d ? tool.StrokeDashes.ElementAtOrDefault(d) ?? "none" : null;
        SvgUnit? width = widthIndex is { } w
            ? new SvgUnit(SvgUnitType.Pixel, Math.Max(tool.StrokeWidths.ElementAtOrDefault(w), 1))
            : null;
        var changing = shapes
            .Where(s => (dashes != null && DashesOf(s) != dashes) || (width is { } sw && Math.Abs(s.StrokeWidth.Value - sw.Value) > 0.01))
            .ToList();
        if (changing.Count == 0)
            return;
        var former = changing.Select(s => (Shape: s, s.StrokeDashArray, s.StrokeWidth)).ToList();

        undoRedoService.ExecuteCommand(new UndoableActionCommand("Change stroke style", _ =>
        {
            foreach (var shape in changing)
            {
                if (dashes != null)
                    shape.SvgElementFactory.SetPropertyValue(shape, "stroke-dasharray", dashes, shape.OwnerDocument);
                if (width is { } strokeWidth)
                    shape.StrokeWidth = strokeWidth;
            }
            invalidate();
        }, _ =>
        {
            foreach (var (shape, dashArray, strokeWidth) in former)
            {
                shape.StrokeDashArray = dashArray;
                shape.StrokeWidth = strokeWidth;
            }
            invalidate();
        }));
    }
}

/// <summary>
/// The closed shapes of the canvas editor (rectangle, ellipse, polygon) can be filled see-through in the colour of
/// their line, so what they mark on a picture or plan stays visible; the panel picks whether they are. The colour
/// tool colours a fill with the line, as it colours any fill; a shape without fill forbids it that.
/// </summary>
public static class ShapeFill
{
    /// <summary>How opaque the fill is.</summary>
    public const float Opacity = 0.25f;

    /// <summary>Where the colour tool keeps whether shapes are drawn filled, so it is saved with the other tool settings.</summary>
    public const string Key = "canvaseditorfill";

    /// <summary>Whether shapes are drawn filled: they are unless no fill was picked.</summary>
    public static bool IsOn(ColorTool? colorTool) =>
        colorTool is null || !colorTool.Properties.TryGetValue(Key, out var value) || value is null ||
        Convert.ToBoolean(value, CultureInfo.InvariantCulture);

    public static bool IsOn(ISvgDrawingCanvas canvas) => IsOn(canvas.Tools.OfType<ColorTool>().FirstOrDefault());

    /// <summary>Whether <paramref name="element"/> is a shape that can be filled (a polyline is an open line).</summary>
    public static bool CanFill(SvgElement element) =>
        element is SvgRectangle or SvgEllipse or SvgPolygon and not SvgPolyline;

    public static bool IsFilled(SvgElement element) =>
        element.Fill is { } fill && fill != SvgPaintServer.None && fill != SvgColourServer.NotSet;

    /// <summary>A shape just made by a tool, filled (the colour tool colours it with the line as it is added).</summary>
    public static T Apply<T>(T shape) where T : SvgVisualElement
    {
        shape.Fill = new SvgColourServer(SvgColor.Create(0, 0, 0));
        shape.FillOpacity = Opacity;
        AllowColouring(shape);
        return shape;
    }

    /// <summary>A shape just made by a tool, not filled, as the drawing library makes its shapes.</summary>
    public static T Leave<T>(T shape) where T : SvgVisualElement
    {
        shape.Fill = SvgPaintServer.None;
        if (!shape.HasConstraints(ToolBase.NoFillConstraint))
            shape.AddConstraints(ToolBase.NoFillConstraint);
        return shape;
    }

    /// <summary>
    /// Fills <paramref name="shapes"/> in the colour of their lines, or takes their fill away; one step to undo, and
    /// <paramref name="invalidate"/> redraws the canvas when it is undone or redone.
    /// </summary>
    public static void Set(IReadOnlyList<SvgVisualElement> shapes, bool filled, IUndoRedoService undoRedoService, Action invalidate)
    {
        var former = shapes.Select(s => (Shape: s, s.Fill, s.FillOpacity,
            Constraints: s.CustomAttributes.GetValueOrDefault(ToolBase.ConstraintsCustomAttributeKey))).ToList();

        undoRedoService.ExecuteCommand(new UndoableActionCommand(filled ? "Fill" : "Remove fill", _ =>
        {
            foreach (var shape in shapes)
            {
                if (!filled)
                {
                    Leave(shape);
                    continue;
                }

                shape.Fill = new SvgColourServer(shape.Stroke is SvgColourServer line ? line.Colour : SvgColor.Create(0, 0, 0));
                shape.FillOpacity = Opacity;
                AllowColouring(shape);
            }
            invalidate();
        }, _ =>
        {
            foreach (var (shape, fill, opacity, constraints) in former)
            {
                shape.Fill = fill;
                shape.FillOpacity = opacity;
                if (constraints is null)
                    shape.CustomAttributes.Remove(ToolBase.ConstraintsCustomAttributeKey);
                else
                    shape.CustomAttributes[ToolBase.ConstraintsCustomAttributeKey] = constraints;
            }
            invalidate();
        }));
    }

    // the shape tools forbid their fill being coloured (they draw none): a filled one is coloured with the line
    private static void AllowColouring(SvgElement shape)
    {
        if (!shape.CustomAttributes.TryGetValue(ToolBase.ConstraintsCustomAttributeKey, out var constraints))
            return;

        var rest = constraints.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Where(c => c != ToolBase.NoFillConstraint)
            .ToList();
        if (rest.Count == 0)
            shape.CustomAttributes.Remove(ToolBase.ConstraintsCustomAttributeKey);
        else
            shape.CustomAttributes[ToolBase.ConstraintsCustomAttributeKey] = string.Join(",", rest);
    }
}

/// <summary>The rectangle tool, drawing see-through filled rectangles unless no fill was picked.</summary>
public sealed class CanvasRectangleTool(IDictionary<string, object>? properties, IUndoRedoService undoRedoService)
    : RectangleTool(properties, undoRedoService)
{
    protected override SvgRectangle CreateShape(PointF relativeStart) =>
        ShapeFill.IsOn(Canvas) ? ShapeFill.Apply(base.CreateShape(relativeStart)) : ShapeFill.Leave(base.CreateShape(relativeStart));
}

/// <summary>The ellipse tool, drawing see-through filled ellipses unless no fill was picked.</summary>
public sealed class CanvasEllipseTool(IDictionary<string, object>? properties, IUndoRedoService undoRedoService)
    : EllipseTool(properties, undoRedoService)
{
    protected override SvgEllipse CreateShape(PointF relativeStart) =>
        ShapeFill.IsOn(Canvas) ? ShapeFill.Apply(base.CreateShape(relativeStart)) : ShapeFill.Leave(base.CreateShape(relativeStart));
}

/// <summary>
/// The polygon tool, drawing see-through filled polygons unless no fill was picked. The polygon tool's own polygon is
/// never filled (it forbids its fill being coloured), so this one is built here, as the tool builds it otherwise.
/// </summary>
public sealed class CanvasPolygonTool(IDictionary<string, object> properties, IUndoRedoService undoRedoService)
    : PolygonTool(properties, undoRedoService)
{
    protected override void CreatePolygonOverride(IEnumerable<PointF> points)
    {
        var corners = new SvgPointCollection();
        corners.AddRange(points.SelectMany(p => new SvgUnit[] { p.X, p.Y }));
        var polygon = new SvgPolygon
        {
            Points = corners,
            StrokeWidth = new SvgUnit(SvgUnitType.Pixel, DefaultStrokeWidth),
            Stroke = new SvgColourServer(SvgColor.Create(0, 0, 0))
        };
        if (ShapeFill.IsOn(Canvas))
            ShapeFill.Apply(polygon);
        else
            ShapeFill.Leave(polygon);

        // one step to undo: the colour and stroke tools style the polygon as it is added, within this step
        var document = Canvas.Document;
        UndoRedoService.ExecuteCommand(new UndoableActionCommand("Add polygon", _ =>
        {
            if (!document.Children.Contains(polygon))
                document.Children.Add(polygon);
            Canvas.FireInvalidateCanvas();
        }, _ =>
        {
            document.Children.Remove(polygon);
            Canvas.FireInvalidateCanvas();
        }));
    }
}
