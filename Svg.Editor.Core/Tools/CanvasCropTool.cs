#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Svg.Editor.Interfaces;

namespace Svg.Editor.Tools;

/// <summary>
/// The crop tool of a sketch or a picture. While it is the active tool the whole picture is shown with the frame of
/// what is kept over it; the view draws the frame and drags its corners and edges.
/// Nothing is cut off: the rest of the picture is still there when the tool is taken up again.
/// </summary>
/// <remarks>
/// The tool active when a sketch is closed is the one the next sketch opens with. Cropping is not something to start
/// a sketch with (it shows the whole picture), so a sketch closed while cropping opens the next one with the tool
/// used before the crop tool was taken up.
/// </remarks>
public sealed class CanvasCropTool : ToolBase
{
    // as the drawing library saves which tool was active
    private const string IsSelectedToolKey = "isselectedtool";
    private const string TakenUpFromKey = "canvaseditortakenupfrom";

    private ITool? _takenUpFrom;

    public CanvasCropTool() : base("Crop")
    {
        ToolUsage = ToolUsage.Explicit;
        ToolType = ToolType.View;
    }

    public override bool IsActive
    {
        get => base.IsActive;
        set
        {
            var changed = value != base.IsActive;
            // the canvas takes the new tool up before it puts the others away: the one active now is the one before
            if (value && changed)
                _takenUpFrom = Canvas?.Tools.FirstOrDefault(t => !ReferenceEquals(t, this) && t.IsActive && t.ToolUsage == ToolUsage.Explicit)
                               ?? _takenUpFrom;
            base.IsActive = value;
            if (changed)
                ActiveChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The tool was taken up or put away.</summary>
    public event EventHandler? ActiveChanged;

    public override Task Initialize(ISvgDrawingCanvas ws)
    {
        // closed while cropping: the canvas takes up the tool used before instead (the tools are all initialised
        // before it looks which one was active)
        if (Properties.TryGetValue(IsSelectedToolKey, out var selected) && selected is true)
        {
            Properties[IsSelectedToolKey] = false;
            if (Properties.TryGetValue(TakenUpFromKey, out var id) && id is string { Length: > 0 } name &&
                ws.Tools.FirstOrDefault(t => t is ISerializableTool serializable && serializable.SerializationId == name) is { } before)
                before.Properties[IsSelectedToolKey] = true;
        }
        return base.Initialize(ws);
    }

    public override IDictionary<string, object> GetPropertiesForSerialization()
    {
        Properties[TakenUpFromKey] = (_takenUpFrom as ISerializableTool)?.SerializationId ?? "";
        return base.GetPropertiesForSerialization();
    }
}
