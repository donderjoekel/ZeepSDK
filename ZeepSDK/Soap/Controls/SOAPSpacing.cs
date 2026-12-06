using Imui.Controls;
using Imui.Core;

namespace ZeepSDK.Soap.Controls
{
    /// <summary>
    /// Blank vertical space. Draws nothing, so it deliberately takes no tooltip: a
    /// TooltipAtLastControl here would attach to whichever control came before it.
    /// </summary>
    internal class SOAPSpacing : SOAPControl
    {
        private readonly float size;

        public SOAPSpacing(string windowId, string controlId, SOAPEventBus events, float size = 0f)
            : base(windowId, controlId, events)
        {
            this.size = size;
        }

        protected override void DrawControl(ImGui gui)
        {
            // 0 means "whatever the style's spacing is", matching AddSpacing's own
            // no-argument form, so a table can ask for spacing without picking a number.
            if (size > 0f)
                gui.AddSpacing(size);
            else
                gui.AddSpacing();
        }
    }
}
