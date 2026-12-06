using Imui.Controls;
using Imui.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPSeparator : SOAPControl
    {
        private string label;

        // No label
        public SOAPSeparator(string windowId, string controlId, SOAPEventBus events)
            : base(windowId, controlId, events)
        {
            label = null;
        }

        // With label
        public SOAPSeparator(string windowId, string controlId, SOAPEventBus events, string label)
            : base(windowId, controlId, events)
        {
            this.label = label;
        }

        protected override void DrawControl(ImGui gui)
        {
            if (string.IsNullOrEmpty(label))
                gui.Separator();
            else
                gui.Separator(label);
        }
    }
}
