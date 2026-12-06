using System.Collections.Generic;
using Imui.Controls;
using Imui.Core;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPList : SOAPControl
    {
        private List<SOAPControl> children = new List<SOAPControl>();

        public SOAPList(string windowId, string controlId, SOAPEventBus events)
            : base(windowId, controlId, events)
        {
        }

        public SOAPList Add(SOAPControl c) { children.Add(c); return this; }

        public override IEnumerable<SOAPControl> Children => children;

        protected override void DrawControl(ImGui gui)
        {
            gui.BeginList(ResolveSize(gui));
            foreach (var c in children)
                c.Draw(gui);
            gui.EndList();
        }
    }
}
