#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Reactive.Testing;
using NUnit.Framework;
using Shouldly;
using Svg.Editor.Events;
using Svg.Editor.Gestures;
using Svg.Editor.Services;
using PointF = Svg.Interfaces.PointF;

namespace Svg.Editor.Core.Test
{
    /// <summary>
    /// A drag on the canvas follows the pointer. The library's recogniser passed a drag on only while the pointer was
    /// more than 10 px from where it was pressed: a shape moved a little did not move, and one brought back near where
    /// it started stuck where the pointer was last 10 px away.
    /// </summary>
    [TestFixture]
    public class CanvasGestureRecognizerTests
    {
        // points are made by the platform's factory
        [SetUp]
        public void SetUp() => SvgPlatform.Init();

        [TestCase(true)]
        [TestCase(false)]
        public void A_Mouse_Drags_After_A_Few_Pixels_A_Finger_After_Ten(bool precise)
        {
            var (recognizer, scheduler, gestures) = Recognizer();
            recognizer.PreciseInput = precise;

            Press(recognizer, scheduler, 100, 100);
            MoveTo(recognizer, scheduler, 104, 100);

            Drags(gestures).Count.ShouldBe(precise ? 1 : 0,
                precise ? "a mouse moved 4 px does not drag" : "a finger that wobbles 4 px drags");

            MoveTo(recognizer, scheduler, 115, 100);

            Drags(gestures).Last().Delta.Width.ShouldBe(15f, "a drag of 15 px is not passed on");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Once_A_Drag_Has_Started_It_Follows_The_Pointer_Back_To_Where_It_Started(bool precise)
        {
            var (recognizer, scheduler, gestures) = Recognizer();
            recognizer.PreciseInput = precise;

            Press(recognizer, scheduler, 100, 100);
            MoveTo(recognizer, scheduler, 130, 100);
            MoveTo(recognizer, scheduler, 105, 100);
            MoveTo(recognizer, scheduler, 100, 100);
            Release(recognizer, scheduler, 100, 100);

            Drags(gestures).Select(d => d.Delta.Width).ShouldBe([30f, 5f, 0f], "the drag stops following near where it started");
            gestures.OfType<DragGesture>().Last().State.ShouldBe(DragState.Exit);

            // the next press starts again: a finger has to go 10 px before it drags
            recognizer.PreciseInput = false;
            Press(recognizer, scheduler, 200, 200);
            MoveTo(recognizer, scheduler, 204, 200);

            Drags(gestures).Count.ShouldBe(3, "a new touch drags at once because the one before did");
        }

        /// <summary>
        /// The library reports a tap for any press let go within 20 px of where it went down, whatever moved in between. A
        /// mouse drags after 3 px: a nudge of a few pixels was a drag and a tap too (the text tool then wrote in the text
        /// it had just moved). A press that dragged is no tap; the next one that does not drag is.
        /// </summary>
        [Test]
        public void A_Press_That_Dragged_Is_No_Tap()
        {
            var (recognizer, scheduler, gestures) = Recognizer();
            recognizer.PreciseInput = true;

            Press(recognizer, scheduler, 100, 100);
            MoveTo(recognizer, scheduler, 108, 100);
            Release(recognizer, scheduler, 108, 100);
            scheduler.AdvanceBy(TimeSpan.FromSeconds(1).Ticks);

            Drags(gestures).ShouldNotBeEmpty("the nudge does not drag");
            gestures.OfType<TapGesture>().ShouldBeEmpty("a nudge of the mouse is a tap too");

            Press(recognizer, scheduler, 200, 200);
            Release(recognizer, scheduler, 200, 200);
            scheduler.AdvanceBy(TimeSpan.FromSeconds(1).Ticks);

            gestures.OfType<TapGesture>().Count().ShouldBe(1, "a press after a drag is no tap either");
        }

        /// <summary>
        /// The library's tap for a press that dragged comes 0.2 s after it was let go: a press that came sooner let it
        /// through as a tap.
        /// </summary>
        [Test]
        public void A_Press_That_Dragged_Is_No_Tap_When_The_Next_Press_Comes_At_Once()
        {
            var (recognizer, scheduler, gestures) = Recognizer();
            recognizer.PreciseInput = true;

            Press(recognizer, scheduler, 100, 100);
            MoveTo(recognizer, scheduler, 108, 100);
            Release(recognizer, scheduler, 108, 100);
            Press(recognizer, scheduler, 300, 300);
            scheduler.AdvanceBy(TimeSpan.FromSeconds(1).Ticks);

            Drags(gestures).ShouldNotBeEmpty("the nudge does not drag");
            gestures.OfType<TapGesture>().ShouldBeEmpty("a press that dragged is a tap when the next press comes at once");
        }

        /// <summary>
        /// A tap is a tap when a drag starts before the library passes it on (0.2 s after it was let go): the drag took it
        /// for its own.
        /// </summary>
        [Test]
        public void A_Tap_Is_A_Tap_When_A_Drag_Starts_At_Once()
        {
            var (recognizer, scheduler, gestures) = Recognizer();
            recognizer.PreciseInput = true;

            Press(recognizer, scheduler, 100, 100);
            Release(recognizer, scheduler, 100, 100);
            Press(recognizer, scheduler, 200, 200);
            MoveTo(recognizer, scheduler, 215, 200);
            scheduler.AdvanceBy(TimeSpan.FromSeconds(1).Ticks);
            Release(recognizer, scheduler, 215, 200);
            scheduler.AdvanceBy(TimeSpan.FromSeconds(1).Ticks);

            var tap = gestures.OfType<TapGesture>().ShouldHaveSingleItem("the tap is lost, or the drag is a tap too");
            (tap.Position.X, tap.Position.Y).ShouldBe((100f, 100f), "the tap is not where it was");
        }

        private static (CanvasGestureRecognizer Recognizer, TestScheduler Scheduler, List<UserGesture> Gestures) Recognizer()
        {
            var scheduler = new TestScheduler();
            var recognizer = new CanvasGestureRecognizer(new SchedulerProvider(scheduler, scheduler));
            var gestures = new List<UserGesture>();
            recognizer.RecognizedGestures.Subscribe(gestures.Add);
            return (recognizer, scheduler, gestures);
        }

        private static List<DragGesture> Drags(List<UserGesture> gestures) =>
            gestures.OfType<DragGesture>().Where(d => d.State == DragState.Drag).ToList();

        // where the pointer went down last
        private static PointF? _down;

        private static void Press(CanvasGestureRecognizer recognizer, TestScheduler scheduler, float x, float y)
        {
            _down = PointF.Create(x, y);
            recognizer.OnNext(new PointerEvent(EventType.PointerDown, _down, _down, _down, 1));
            scheduler.AdvanceBy(TimeSpan.FromMilliseconds(1).Ticks);
        }

        private static void MoveTo(CanvasGestureRecognizer recognizer, TestScheduler scheduler, float x, float y)
        {
            var at = PointF.Create(x, y);
            recognizer.OnNext(new MoveEvent(_down!, at, at, PointF.Create(0, 0), 1));
            scheduler.AdvanceBy(TimeSpan.FromMilliseconds(1).Ticks);
        }

        private static void Release(CanvasGestureRecognizer recognizer, TestScheduler scheduler, float x, float y)
        {
            var at = PointF.Create(x, y);
            recognizer.OnNext(new PointerEvent(EventType.PointerUp, _down!, at, at, 1));
            scheduler.AdvanceBy(TimeSpan.FromMilliseconds(1).Ticks);
        }
    }
}
