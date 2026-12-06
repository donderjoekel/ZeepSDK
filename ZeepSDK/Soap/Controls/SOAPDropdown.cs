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
    internal class SOAPDropdown : SOAPControl
    {
        private int selectedIndex;
        private string[] options;
        private string defaultLabel;

        public SOAPDropdown(
            string windowId,
            string controlId,
            string[] options,
            int initialIndex,
            SOAPEventBus events,
            string defaultLabel = null)
            : base(windowId, controlId, events)
        {
            this.options = options;
            selectedIndex = initialIndex;
            this.defaultLabel = defaultLabel;
        }

        public override bool HasValue => true;
        public override DynValue GetValue() => DynValue.NewNumber(selectedIndex);
        public override void SetValue(DynValue v) => selectedIndex = (int)SOAPUtils.RequireNumber(v, ControlId);

        protected override void DrawControl(ImGui gui)
        {
            int prev = selectedIndex;

            gui.Dropdown(
                ref selectedIndex,
                options,
                ResolveSize(gui),
                defaultLabel: defaultLabel);

            if (prev != selectedIndex)
            {
                events.Emit(new SOAPEvent(
                    windowId,
                    ControlId,
                    SOAPEventType.SelectionChanged,
                    selectedIndex));
            }
        }
    }
}
