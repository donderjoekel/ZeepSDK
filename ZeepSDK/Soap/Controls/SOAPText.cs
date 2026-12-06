using Imui.Controls;
using MoonSharp.Interpreter;
using Imui.Core;
using UnityEngine;
using Imui.Rendering;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPText : SOAPControl
    {
        private string text;
        private readonly bool wrap;

        public SOAPText(
            string windowId,
            string controlId,
            string text,
            SOAPEventBus events,
            bool wrap = true)
            : base(windowId, controlId, events)
        {
            this.text = text;
            this.wrap = wrap;
        }

        public override bool HasValue => true;
        public override DynValue GetValue() => DynValue.NewString(text);
        public override void SetValue(DynValue value) => text = value.CastToString() ?? string.Empty;

        protected override void DrawControl(ImGui gui)
        {
            ImTextSettings settings = ImText.GetTextSettings(gui, wrap, ImTextOverflow.Overflow);

            // The plain overload lays itself out and is what most labels want, but it
            // neither honours an explicit size nor leaves a control behind for a
            // tooltip to attach to, so anything needing either goes through a rect.
            if (!HasSize && string.IsNullOrEmpty(Tooltip))
            {
                gui.Text(text, settings);
                return;
            }

            ImRect rect = gui.AddLayoutRect(MeasureRect(gui, settings));
            gui.Text(text, settings, rect);

            // gui.Text draws but registers no control, so TooltipAtLastControl in the
            // base Draw would bind this tooltip to whatever was registered last -- the
            // interactive control of the row before this one, which is why hovering one
            // row showed the next row's tooltip. Registering the label's own rect gives
            // the tooltip the right thing to attach to. Only done when there is a
            // tooltip, so labels without one add nothing to the control sequence.
            if (!string.IsNullOrEmpty(Tooltip))
                gui.RegisterControl(gui.GetNextControlId(), rect);
        }

        /// <summary>
        /// Size for the rect the text is drawn into. A fixed width can push wrapped text
        /// onto extra lines, and a single row's height would then overlap whatever comes
        /// next, so the height is measured rather than assumed.
        /// </summary>
        private Vector2 MeasureRect(ImGui gui, in ImTextSettings settings)
        {
            float width = Width > 0f ? Width : gui.GetLayoutWidth();

            if (Height > 0f)
                return new Vector2(width, Height);

            float height = gui.GetRowHeight();

            if (wrap)
                height = Mathf.Max(height, gui.MeasureTextSize(text, settings, new Vector2(width, 0f)).y);

            return new Vector2(width, height);
        }
    }
}
