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
    internal class SOAPCheckbox : SOAPControl
    {
        private string label;
        private bool value;

        public SOAPCheckbox(
            string windowId,
            string controlId,
            string label,
            bool initialValue,
            SOAPEventBus events)
            : base(windowId, controlId, events)
        {
            this.label = label;
            value = initialValue;
        }

        public override bool HasValue => true;
        public override DynValue GetValue() => DynValue.NewBoolean(value);
        public override void SetValue(DynValue v) => value = v.CastToBool();

        protected override void DrawControl(ImGui gui)
        {
            bool prev = value;
            if (HasSize)
                gui.Checkbox(ref value, label, ResolveRect(gui));
            else
                gui.Checkbox(ref value, label);

            if (prev != value)
            {
                events.Emit(new SOAPEvent(
                    windowId,
                    ControlId,
                    SOAPEventType.ValueChanged,
                    value));
            }
        }
    }
}
