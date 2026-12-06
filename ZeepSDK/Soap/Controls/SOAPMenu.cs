using System.Collections.Generic;
using Imui.Controls;
using Imui.Core;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPMenu : SOAPControl
    {
        private string label;
        private List<SOAPControl> children = new List<SOAPControl>();

        public SOAPMenu(string windowId, string controlId, string label, SOAPEventBus events)
            : base(windowId, controlId, events)
        {
            this.label = label;
        }

        public SOAPMenu Add(SOAPControl c)
        {
            if (c is SOAPButton button)
                button.DrawAsMenuItem = true;

            children.Add(c);
            return this;
        }

        public override IEnumerable<SOAPControl> Children => children;

        protected override void DrawControl(ImGui gui)
        {
            if (!gui.BeginMenu(label))
                return;

            foreach (var c in children)
                c.Draw(gui);

            gui.EndMenu();
        }
    }
}
