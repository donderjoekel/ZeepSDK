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
    internal class SOAPNumericEditInt : SOAPControl
    {
        private int value;
        private int min;
        private int max;
        private readonly ImNumericEditFlag flags;

        public SOAPNumericEditInt(
            string windowId,
            string controlId,
            int initialValue,
            int min,
            int max,
            SOAPEventBus events,
            ImNumericEditFlag flags = ImNumericEditFlag.None)
            : base(windowId, controlId, events)
        {
            value = initialValue;
            this.min = min;
            this.max = max;
            this.flags = flags;
        }

        public override bool HasValue => true;
        public override DynValue GetValue() => DynValue.NewNumber(value);
        public override void SetValue(DynValue v) => value = (int)SOAPUtils.RequireNumber(v, ControlId);

        protected override void DrawControl(ImGui gui)
        {
            int prev = value;
            gui.NumericEdit(ref value, ResolveSize(gui), min: min, max: max, flags: flags);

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
