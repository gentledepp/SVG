#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Svg.Editor.Events;
using Svg.Editor.Interfaces;

namespace Svg.Editor.Tools;

/// <summary>
/// The library's pan tool pans with two fingers or the middle mouse button only, because one pointer draws. Where
/// nothing is drawn (a plan or a location only shown) it pans with one pointer too: a drag with the left mouse
/// button or one finger moves the plan, as it moves a picture in its preview.
/// </summary>
public class CanvasPanTool : PanTool
{
    public CanvasPanTool() : base(null)
    {
    }

    /// <summary>Whether one pointer pans as well: set where nothing is drawn on the canvas.</summary>
    public bool PansWithOnePointer { get; set; }

    public override Task OnUserInput(UserInputEvent @event, ISvgDrawingCanvas ws)
    {
        if (!IsActive || !PansWithOnePointer || @event is not MoveEvent { PointerCount: 1 } move)
            return base.OnUserInput(@event, ws);

        ws.Translate.X += move.RelativeDelta.X;
        ws.Translate.Y += move.RelativeDelta.Y;
        ws.FireInvalidateCanvas();
        return Task.CompletedTask;
    }
}
