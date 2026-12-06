using Imui.Controls;
using MoonSharp.Interpreter;
using Imui.Core;
using UnityEngine;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPVector : SOAPControl
    {
        private Vector2 v2;
        private Vector3 v3;
        private Vector4 v4;
        private int components;

        public SOAPVector(string windowId, string controlId, Vector4 initial, int components, SOAPEventBus events)
            : base(windowId, controlId, events)
        {
            this.components = components;
            v2 = new Vector2(initial.x, initial.y);
            v3 = new Vector3(initial.x, initial.y, initial.z);
            v4 = initial;
        }

        public override bool HasValue => true;

        public override DynValue GetValue() => SOAPUtils.VectorToTable(v4, components);

        public override void SetValue(DynValue v)
        {
            v4 = SOAPUtils.RequireVectorValue(v, ControlId);
            v2 = v4;
            v3 = v4;
        }

        protected override void DrawControl(ImGui gui)
        {
            bool changed = false;

            if (components == 2)
                changed = gui.Vector(ref v2);
            else if (components == 3)
                changed = gui.Vector(ref v3);
            else
                changed = gui.Vector(ref v4);

            if (changed)
            {
                v4 = components switch
                {
                    2 => new Vector4(v2.x, v2.y, 0, 0),
                    3 => new Vector4(v3.x, v3.y, v3.z, 0),
                    _ => v4
                };

                events.Emit(new SOAPEvent(windowId, ControlId, SOAPEventType.ValueChanged, v4));
            }
        }
    }
}
