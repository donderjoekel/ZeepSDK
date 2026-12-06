using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap
{
    internal sealed class SOAPEventBus
    {
        public event Action<SOAPEvent> OnEvent;

        public void Emit(SOAPEvent e)
        {
            OnEvent?.Invoke(e);
        }
    }
}
