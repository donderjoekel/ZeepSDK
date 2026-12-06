using BepInEx.Logging;
using MoonSharp.Interpreter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ZeepSDK.Scripting.ZUA;
using ZeepSDK.Utilities;
using ZeepSDK.Soap.Controls;

namespace ZeepSDK.Soap
{
    internal class SOAPLoadWindowFunction : ILuaFunction
    {
        public string Namespace => "SOAP";
        public string Name => "LoadWindow";

        public Delegate CreateFunction()
        {
            return new Action<Table>(Implementation);
        }

        private void Implementation(Table windowTable)
        {
            var window = SOAPUtils.BuildWindowFromTable(windowTable, SoapApi.Service.EventBus);

            // Start closed by default
            window.Open = false;

            SoapApi.Service.WindowManager.Add(window);
        }
    }

    internal class SOAPOpenWindowFunction : ILuaFunction
    {
        public string Namespace => "SOAP";
        public string Name => "Open";

        public Delegate CreateFunction()
        {
            return new Action<string>(Implementation);
        }

        private void Implementation(string windowId)
        {
            var window = SoapApi.Service?.WindowManager?.Get(windowId);
            if (window != null)
                window.Open = true;
        }
    }

    internal class SOAPCloseWindowFunction : ILuaFunction
    {
        public string Namespace => "SOAP";
        public string Name => "Close";

        public Delegate CreateFunction()
        {
            return new Action<string>(Implementation);
        }

        private void Implementation(string windowId)
        {
            var window = SoapApi.Service?.WindowManager?.Get(windowId);
            if (window != null)
                window.Open = false;
        }
    }

    internal class SOAPToggleWindowFunction : ILuaFunction
    {
        public string Namespace => "SOAP";
        public string Name => "Toggle";

        public Delegate CreateFunction()
        {
            return new Action<string>(Implementation);
        }

        private void Implementation(string windowId)
        {
            var window = SoapApi.Service?.WindowManager?.Get(windowId);
            if (window != null)
                window.Open = !window.Open;
        }
    }

    internal class SOAPRemoveWindowFunction : ILuaFunction
    {
        public string Namespace => "SOAP";

        public string Name => "Remove";

        public Delegate CreateFunction()
        {
            return new Action<string>(Implementation);
        }

        private void Implementation(string windowId)
        {
            if (string.IsNullOrEmpty(windowId))
                return;

            SoapApi.Service?.WindowManager?.Remove(windowId);
        }
    }

    internal class SOAPSetValueFunction : ILuaFunction
    {
        public string Namespace => "SOAP";
        public string Name => "Set";

        public Delegate CreateFunction()
        {
            return new Action<string, string, DynValue>(Implementation);
        }

        private void Implementation(string windowId, string controlId, DynValue value)
        {
            SOAPControl control = SOAPLuaValueHelper.Resolve(windowId, controlId);
            if (control == null)
                return;

            control.SetValue(value);
        }
    }

    internal class SOAPGetValueFunction : ILuaFunction
    {
        public string Namespace => "SOAP";
        public string Name => "Get";

        public Delegate CreateFunction()
        {
            return new Func<string, string, DynValue>(Implementation);
        }

        private DynValue Implementation(string windowId, string controlId)
        {
            SOAPControl control = SOAPLuaValueHelper.Resolve(windowId, controlId);
            return control == null ? DynValue.Nil : control.GetValue();
        }
    }

    internal static class SOAPLuaValueHelper
    {
        private static readonly ManualLogSource Logger =
            LoggerFactory.GetLogger(typeof(SOAPLuaValueHelper));

        /// <summary>
        /// Resolves a control that carries a value, logging and returning null otherwise.
        /// Mirrors Zua.ListenTo: an unknown name is a warning, not an exception.
        /// </summary>
        public static SOAPControl Resolve(string windowId, string controlId)
        {
            SOAPWindowManager manager = SoapApi.Service?.WindowManager;
            if (manager == null)
                return null;

            SOAPWindow window = manager.Get(windowId);
            if (window == null)
            {
                Logger.LogWarning($"SOAP window '{windowId}' not found.");
                return null;
            }

            SOAPControl control = window.FindControl(controlId);
            if (control == null)
            {
                Logger.LogWarning($"SOAP control '{controlId}' not found in window '{windowId}'.");
                return null;
            }

            if (!control.HasValue)
            {
                Logger.LogWarning($"SOAP control '{controlId}' in window '{windowId}' has no value.");
                return null;
            }

            return control;
        }
    }
}
