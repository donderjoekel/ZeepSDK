using Imui.Controls;
using MoonSharp.Interpreter;
using Imui.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPTextEdit : SOAPControl
    {
        private string value;
        private bool multiline;
        private string hint;

        public SOAPTextEdit(
            string windowId,
            string controlId,
            string initialValue,
            SOAPEventBus events,
            bool multiline = false,
            string hint = null)
            : base(windowId, controlId, events)
        {
            value = initialValue;
            this.multiline = multiline;
            this.hint = hint;
        }

        // A multiline TextEdit registers its scrollbar after the field itself, so
        // TooltipAtLastControl attached the tooltip to the scrollbar: it appeared when
        // hovering that thin strip and nowhere over the body. The tooltip is placed
        // against the field's own rect instead.
        protected override bool HandlesOwnTooltip => true;

        public override bool HasValue => true;
        public override DynValue GetValue() => DynValue.NewString(value);

        // Overwrites even while the field is focused. Imui keeps the caret keyed by
        // control id, so a write mid-edit will move the text under the caret.
        public override void SetValue(DynValue v) => value = v.CastToString() ?? string.Empty;

        protected override void DrawControl(ImGui gui)
        {
            bool changed;

            if (string.IsNullOrEmpty(Tooltip))
            {
                ImSize size = ResolveSize(gui);
                changed = hint != null
                    ? gui.TextEdit(ref value, size, hint: hint, multiline: multiline)
                    : gui.TextEdit(ref value, size, multiline: multiline);
            }
            else
            {
                // The rect overload is used only when there is a tooltip, so the field's
                // bounds are known and can be hovered as a whole.
                ImRect rect = ResolveRect(gui);

                changed = hint != null
                    ? gui.TextEdit(ref value, rect, multiline, hint: hint)
                    : gui.TextEdit(ref value, rect, multiline);

                // A group, not a control: it is only a hover region, so it cannot take
                // the field's place for clicks or typing.
                uint groupId = gui.GetNextControlId();
                gui.RegisterGroup(groupId, rect);

                // TooltipAtControl does not accept a group id -- passing one showed no
                // tooltip at all -- so the hover test is the group's and the placement
                // is done here. Placed from the cursor, as a label's tooltip
                // is; the rect overload is not used because it sizes the tooltip to the
                // rect it is handed.
                if (gui.IsGroupHovered(groupId))
                {
                    // Copied from ImTooltip.TooltipAtControl, including the division by
                    // ScreenScale: OffsetPixels is in pixels while the position is not,
                    // so leaving it out offset the tooltip by the display scale -- at 2x
                    // it sat twice as far from the cursor as a label's.
                    gui.Tooltip(
                        Tooltip,
                        gui.Input.MousePosition + gui.Style.Tooltip.OffsetPixels / gui.Canvas.ScreenScale);
                }
            }

            if (changed)
            {
                events.Emit(new SOAPEvent(
                    windowId,
                    ControlId,
                    SOAPEventType.TextChanged,
                    value));
            }
        }
    }
}
