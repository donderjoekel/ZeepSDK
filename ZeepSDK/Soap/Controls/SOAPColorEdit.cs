using Imui.Controls;
using MoonSharp.Interpreter;
using Imui.Core;
using UnityEngine;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPColorEdit : SOAPControl
    {
        private Color value;

        public SOAPColorEdit(string windowId, string controlId, Color initial, SOAPEventBus events)
            : base(windowId, controlId, events)
        {
            value = initial;
        }

        public override bool HasValue => true;
        public override DynValue GetValue() => SOAPUtils.ColorToTable(value);
        public override void SetValue(DynValue v) => value = SOAPUtils.RequireColorValue(v, ControlId);

        protected override void DrawControl(ImGui gui)
        {
            Color prev = value;
            gui.ColorEdit(ref value, ResolveSize(gui));

            if (prev != value)
                events.Emit(new SOAPEvent(windowId, ControlId, SOAPEventType.ValueChanged, value));
        }
    }
}
