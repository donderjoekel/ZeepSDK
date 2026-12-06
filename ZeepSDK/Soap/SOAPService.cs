using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap
{
    internal class SOAPService
    {
        public SOAPWindowManager WindowManager { get; private set; }
        public SOAPEventBus EventBus { get; private set; }

        public void Initialize(
            SOAPWindowManager manager,
            SOAPEventBus eventBus)
        {
            WindowManager = manager;
            EventBus = eventBus;
        }
    }
}
