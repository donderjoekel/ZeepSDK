using Imui.Controls;
using MoonSharp.Interpreter;
using Imui.Core;
using UnityEngine;

namespace ZeepSDK.Soap.Controls
{
    /// <summary>
    /// The float form of NumericEdit. Imui has ref overloads for byte through double;
    /// the SDK drives int, float and double through them, and this covers the float one.
    /// With ImNumericEditFlag.Slider it is also the control the SDK uses for every
    /// ranged setting, dragging like a slider while still showing its value.
    /// </summary>
    internal class SOAPNumericEditFloat : SOAPControl
    {
        private float value;
        private readonly float min;
        private readonly float max;
        private readonly ImNumericEditFlag flags;

        public SOAPNumericEditFloat(
            string windowId,
            string controlId,
            float initialValue,
            float min,
            float max,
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
        public override void SetValue(DynValue v) => value = (float)SOAPUtils.RequireNumber(v, ControlId);

        protected override void DrawControl(ImGui gui)
        {
            float prev = value;
            gui.NumericEdit(ref value, ResolveSize(gui), min: min, max: max, flags: flags);

            if (!Mathf.Approximately(prev, value))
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
