using Imui.Controls;
using MoonSharp.Interpreter;
using Imui.Core;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPRadiobox : SOAPControl
    {
        private int value;
        private string[] options;

        public SOAPRadiobox(string windowId, string controlId, string[] options, int initial, SOAPEventBus events)
            : base(windowId, controlId, events)
        {
            this.options = options;
            value = initial;
        }

        public override bool HasValue => true;
        public override DynValue GetValue() => DynValue.NewNumber(value);
        public override void SetValue(DynValue v) => value = (int)SOAPUtils.RequireNumber(v, ControlId);

        protected override void DrawControl(ImGui gui)
        {
            int prev = value;

            for (int i = 0; i < options.Length; i++)
            {
                if (gui.Radio(value == i, options[i]))
                    value = i;
            }

            if (value != prev)
                events.Emit(new SOAPEvent(windowId, ControlId, SOAPEventType.SelectionChanged, value));
        }
    }
}
