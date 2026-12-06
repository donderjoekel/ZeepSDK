using System.Collections.Generic;
using Imui.Controls;
using Imui.Core;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPMenuBar : SOAPControl
    {
        private List<SOAPControl> children = new List<SOAPControl>();

        public SOAPMenuBar(string windowId, string controlId, SOAPEventBus events)
            : base(windowId, controlId, events) { }

        public SOAPMenuBar Add(SOAPControl c) { children.Add(c); return this; }

        public override IEnumerable<SOAPControl> Children => children;

        protected override void DrawControl(ImGui gui)
        {
            gui.BeginMenuBar();
            foreach (var c in children)
                c.Draw(gui);
            gui.EndMenuBar();
        }
    }
}
