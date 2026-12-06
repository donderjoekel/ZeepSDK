using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ZeepSDK.Scripting;
using ZeepSDK.Scripting.ZUA;

namespace ZeepSDK.Soap
{
    internal class SOAPOnEvent : ILuaEvent
    {
        public string Name => "SOAP_OnEvent";

        // Zua builds its own instance of every ILuaEvent per loaded script, but
        // ScriptingApi.CallFunction broadcasts to every script. One handler per
        // listening script therefore delivered each event to each script once per
        // listener: two listening scripts meant every script's SOAP_OnEvent ran twice,
        // three meant three times. The subscription is shared instead, so the bus is
        // hooked once however many scripts listen, and the broadcast still reaches all
        // of them exactly once.
        private static Action<SOAPEvent> sharedHandler;
        private static SOAPEventBus subscribedBus;
        private static int listeners;

        public void Subscribe()
        {
            listeners++;

            if (sharedHandler != null)
                return;

            SOAPEventBus bus = SoapApi.Service?.EventBus;
            if (bus == null)
                return;

            sharedHandler = e =>
            {
                ScriptingApi.CallFunction(
                    Name,
                    e.WindowId,
                    e.ControlId,
                    e.Type.ToString(),
                    e.Value);
            };

            subscribedBus = bus;
            bus.OnEvent += sharedHandler;
        }

        public void Unsubscribe()
        {
            if (listeners > 0)
                listeners--;

            if (listeners > 0 || sharedHandler == null)
                return;

            Detach();
        }

        /// <summary>
        /// Drops the subscription outright. SoapApi builds a new event bus on every
        /// Initialize, so the shared state has to be cleared with the old one rather
        /// than left pointing at a bus nothing emits on any more.
        /// </summary>
        internal static void Reset()
        {
            listeners = 0;
            Detach();
        }

        private static void Detach()
        {
            if (subscribedBus != null && sharedHandler != null)
                subscribedBus.OnEvent -= sharedHandler;

            subscribedBus = null;
            sharedHandler = null;
        }
    }
}
