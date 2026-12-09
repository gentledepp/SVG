#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using Svg.Editor.Events;
using Svg.Editor.Gestures;
using Svg.Editor.Interfaces;
using PointF = Svg.Interfaces.PointF;

namespace Svg.Editor.Services;

/// <summary>
/// The canvas's gestures as the library recognises them, except that a drag follows the pointer. The library's
/// recogniser passes a drag on only while the pointer is more than 10 px from where it was pressed: a shape moved
/// a little did not move at all, and one moved away and back stuck where the pointer last was 10 px away. Here a
/// drag starts once the pointer has gone a few pixels (a finger wobbles more than a mouse or a pen), and from then
/// on every move of the pointer counts, back to where it started too.
/// </summary>
public sealed class CanvasGestureRecognizer : IGestureRecognizer, IDisposable
{
    /// <summary>How far a mouse or a pen goes before a press is a drag.</summary>
    public const double PreciseDragStart = 3;

    /// <summary>How far a finger goes before a touch is a drag (a tap wobbles): the library's own distance.</summary>
    public const double TouchDragStart = 10;

    // how long after a drag ended the library's tap for it can come
    private static readonly TimeSpan DragTapWindow = TimeSpan.FromSeconds(1);

    private readonly ReactiveGestureRecognizer _library;
    private readonly IScheduler _scheduler;
    private readonly Subject<UserGesture> _gestures = new();
    private readonly IDisposable _subscription;
    private bool _dragging;

    // where the pointer was last let go; null when the press was cancelled
    private PointF? _lastUpAt;

    // Where drags ended, and when. The library still reports a tap for a press that dragged, when it is let go within
    // 20 px of where it was pressed: that tap is no tap. It comes 0.2 s after the press was let go (the library waits
    // for a double tap), when the next press may be down already, so it is told by where it is, not by which press is.
    private readonly List<(PointF At, DateTimeOffset When)> _dragEnds = new();

    public CanvasGestureRecognizer(ISchedulerProvider schedulers)
    {
        _scheduler = schedulers.MainScheduer;
        // every move of the pointer, one back where it was pressed too: which of them are a drag is decided here
        _library = new ReactiveGestureRecognizer(schedulers) { DragMinDistance = -1 };
        _subscription = _library.RecognizedGestures.Subscribe(OnRecognized);
    }

    /// <summary>
    /// Whether the pointer pressed last is a mouse or a pen rather than a finger; the canvas's view tells it at
    /// every press.
    /// </summary>
    public bool PreciseInput { get; set; }

    public IObservable<UserGesture> RecognizedGestures => _gestures.AsObservable();

    public void OnNext(UserInputEvent e)
    {
        if (e is PointerEvent { EventType: EventType.PointerUp or EventType.Cancel } p)
            _lastUpAt = p.EventType == EventType.PointerUp ? p.Pointer1Position : null;
        _library.OnNext(e);
    }

    private void OnRecognized(UserGesture gesture)
    {
        switch (gesture)
        {
            case DragGesture { State: DragState.Enter }:
                _dragging = false;
                break;
            case DragGesture { State: DragState.Drag } drag when !_dragging:
                if (drag.Dist <= (PreciseInput ? PreciseDragStart : TouchDragStart))
                    return;
                _dragging = true;
                break;
            // the library ends a press's drag once it has passed on all of its moves: the press was let go by then
            case DragGesture { State: DragState.Exit }:
                if (_dragging && _lastUpAt is { } at)
                    _dragEnds.Add((at, _scheduler.Now));
                _dragging = false;
                break;
            // a double tap too: it is made of taps
            case TapGesture tap when EndsADrag(tap.Position):
                return;
        }

        _gestures.OnNext(gesture);
    }

    // whether a tap at that point is the library's tap for a drag that ended there
    private bool EndsADrag(PointF at)
    {
        var now = _scheduler.Now;
        _dragEnds.RemoveAll(d => now - d.When > DragTapWindow);
        var index = _dragEnds.FindIndex(d => Math.Abs(d.At.X - at.X) < 0.5f && Math.Abs(d.At.Y - at.Y) < 0.5f);
        if (index < 0)
            return false;

        _dragEnds.RemoveAt(index);
        return true;
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _library.Dispose();
    }
}
