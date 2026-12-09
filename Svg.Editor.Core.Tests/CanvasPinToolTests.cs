#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Reactive.Testing;
using NUnit.Framework;
using Shouldly;
using Svg.Editor.Events;
using Svg.Editor.Interfaces;
using Svg.Editor.Tools;
using Svg.Interfaces;

namespace Svg.Editor.Core.Test
{
    /// <summary>
    /// The canvas editor's pin tool places a pin with a tap and resizes the pins it is given as one step to undo, with
    /// the pin tool's own resizing of a pin.
    /// </summary>
    [TestFixture]
    public class CanvasPinToolTests : SvgDrawingCanvasTestBase
    {
        protected override void SetupOverride()
        {
            var properties = new Dictionary<string, object>
            {
                { "pinsizenames", new[] { "Small", "Medium", "Large", "ExtraLarge" } }
            };
            Canvas.LoadTools(() => new CanvasPinTool(properties, SvgEngine.Resolve<IUndoRedoService>()));
        }

        [Test]
        public async Task Pins_Resized_Together_Are_One_Step_To_Undo()
        {
            await Canvas.EnsureInitialized();
            var tool = Canvas.Tools.OfType<CanvasPinTool>().Single();
            Canvas.ActiveTool = tool;
            await Tap(PointF.Create(50, 50));
            await Tap(PointF.Create(150, 150));
            var pins = Canvas.Document.Children.Where(CanvasPinTool.IsPin).ToList();
            pins.Count.ShouldBe(2, "a tap does not place a pin");

            tool.Resize(pins, PinTool.PinSize.Large);
            Sizes().ShouldBe([PinTool.PinSize.Large, PinTool.PinSize.Large], "the pins are not resized");

            SvgEngine.Resolve<IUndoRedoService>().Undo();
            Sizes().ShouldBe([PinTool.PinSize.Medium, PinTool.PinSize.Medium], "undo does not take both sizes back");
        }

        private List<PinTool.PinSize?> Sizes() =>
            Canvas.Document.Children.Where(CanvasPinTool.IsPin).Select(CanvasPinTool.SizeOf).ToList();

        private async Task Tap(PointF position)
        {
            await Canvas.OnEvent(new PointerEvent(EventType.PointerDown, position, position, position, 1));
            await Canvas.OnEvent(new PointerEvent(EventType.PointerUp, position, position, position, 1));
            ((TestScheduler)SchedulerProvider.BackgroundScheduler).AdvanceBy(TimeSpan.FromSeconds(1).Ticks);
        }
    }
}
