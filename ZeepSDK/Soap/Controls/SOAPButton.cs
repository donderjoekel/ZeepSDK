using Imui.Controls;
using Imui.Core;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPButton : SOAPControl
    {
        private string label;

        /// <summary>
        /// Imui draws the contents of a menu with its own item control, which measures
        /// the label and grows the popup to fit. A plain button does neither, so a menu
        /// built from buttons stays at the popup's minimum width and its labels spill
        /// over the window behind it. Set by <see cref="SOAPMenu"/> on its own children.
        /// </summary>
        public bool DrawAsMenuItem { get; set; }

        public SOAPButton(
            string windowId,
            string controlId,
            string label,
            SOAPEventBus events)
            : base(windowId, controlId, events)
        {
            this.label = label;
        }

        protected override void DrawControl(ImGui gui)
        {
            bool clicked = DrawAsMenuItem
                ? gui.Menu(label)
                : gui.Button(label, ResolveSize(gui));

            if (clicked)
            {
                events.Emit(new SOAPEvent(
                    windowId,
                    ControlId,
                    SOAPEventType.Click,
                    null));
            }
        }
    }
}
