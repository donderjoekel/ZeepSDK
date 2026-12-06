using UnityEngine;
using ZeepSDK.Controls;
using ZeepSDK.Scripting;
using ZeepSDK.UI;
using ZeepSDK.Utilities;

namespace ZeepSDK.Soap
{
    /// <summary>
    /// Entry point for the SOAP (System for On-the-fly Application Panels) module.
    /// Owns the window manager and the event bus. Panels are drawn by the SDK's own
    /// ZeepGUI loop, which the window manager joins as an IZeepGUIDrawer.
    /// </summary>
    internal static class SoapApi
    {
        internal static SOAPService Service { get; private set; }

        private static DisposableBag inputOverride;

        internal static void Initialize()
        {
            Shutdown();

            Service = new SOAPService();
            Service.Initialize(new SOAPWindowManager(), new SOAPEventBus());

            UIApi.AddZeepGUIDrawer(Service.WindowManager);

            // Claim game input while the cursor is over an open panel, so typing into
            // a SOAP field doesn't also drive the car. Mirrors ZeepSettingsDrawer.
            inputOverride = ControlsApi.DisableAllInputExceptEventSystem(
                () => Service?.WindowManager?.WantsInput ?? false);

            ScriptingApi.RegisterType<Vector2>();
            ScriptingApi.RegisterType<Vector3>();
            ScriptingApi.RegisterType<Vector4>();
            ScriptingApi.RegisterType<Color>();

            // SOAP's ILuaFunction/ILuaEvent types are not registered here. Zua
            // auto-discovers every one in its own assembly via LuaApiDescriptorCache,
            // and SOAP now lives in that assembly. Registering them explicitly, as was
            // needed while SOAP was a separate plugin, registers each one twice.
        }

        internal static void Shutdown()
        {
            inputOverride.Dispose();
            inputOverride = default;

            if (Service?.WindowManager != null)
            {
                Service.WindowManager.ReleaseInputBlock();
                UIApi.RemoveZeepGUIDrawer(Service.WindowManager);
            }

            SOAPOnEvent.Reset();
            Service = null;
        }
    }
}
