using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap
{
    internal readonly struct SOAPEvent
    {
        public readonly string WindowId;
        public readonly string ControlId;
        public readonly SOAPEventType Type;
        public readonly object Value;

        public SOAPEvent(
            string windowId,
            string controlId,
            SOAPEventType type,
            object value)
        {
            WindowId = windowId;
            ControlId = controlId;
            Type = type;
            Value = value;
        }

        public override string ToString()
        {
            return $"[{Type}] Window={WindowId}, Control={ControlId}, Value={Value}";
        }
    }
}
