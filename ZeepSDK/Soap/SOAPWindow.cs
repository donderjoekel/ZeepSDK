using Imui.Controls;
using Imui.Core;
using ZeepSDK.Soap.Controls;
using ZeepSDK.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap
{
    internal class SOAPWindow
    {
        public string WindowId { get; }
        public string Title { get; }
        public bool Open = true;

        /// <summary>True while the cursor is inside this window's bounds.</summary>
        public bool MouseOver;

        /// <summary>
        /// When true, the cursor is shown and unlocked while this window is open.
        /// Set from the window table's optional 'cursor' field. Off by default, so
        /// a window only takes the cursor when its script asks for it.
        /// </summary>
        public bool WantsCursor { get; }

        /// <summary>
        /// Explicit window size from the window table's optional 'width'/'height'
        /// fields. Left at default when either is absent, which is how Imui is told to
        /// auto-size; the SDK's own ZeepSettingsDrawer passes an explicit size the same
        /// way.
        /// </summary>
        private readonly ImSize size;

        private readonly List<SOAPControl> controls = new List<SOAPControl>();

        private bool hasMenuBar;

        public SOAPWindow(
            string windowId,
            string title,
            bool wantsCursor = false,
            float width = 0f,
            float height = 0f)
        {
            WindowId = windowId;
            Title = title;
            WantsCursor = wantsCursor;

            if (width > 0f && height > 0f)
                size = (width, height);
        }

        public SOAPWindow Add(SOAPControl control)
        {
            controls.Add(control);

            if (!hasMenuBar)
                hasMenuBar = ContainsMenuBar(control);

            return this;
        }

        private static bool ContainsMenuBar(SOAPControl control)
        {
            if (control is SOAPMenuBar)
                return true;

            foreach (SOAPControl child in control.Children)
            {
                if (ContainsMenuBar(child))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Depth-first search for a control by id. First match wins, matching how the
        /// window manager resolves duplicate window ids.
        /// </summary>
        public SOAPControl FindControl(string controlId)
        {
            return FindControl(controls, controlId);
        }

        private static SOAPControl FindControl(IEnumerable<SOAPControl> candidates, string controlId)
        {
            foreach (SOAPControl control in candidates)
            {
                if (control.ControlId == controlId)
                    return control;

                SOAPControl match = FindControl(control.Children, controlId);
                if (match != null)
                    return match;
            }

            return null;
        }

        public void Draw(ImGui gui)
        {
            // BeginWindow is called every frame, open or not, so Imui retains the
            // window's position and size across a close/open cycle. This matches how
            // the SDK's own drawers (e.g. ZeepSettingsDrawer) are written.
            //
            // The SDK's ImGuiWindowExtensions overload is used so MouseOver is
            // maintained for us; the window manager aggregates it to decide whether
            // SOAP should claim input this frame.
            if (!gui.BeginWindow(Title, ref Open, ref MouseOver,
                    windowOpened: null,
                    windowClosed: null,
                    mouseEntered: null,
                    mouseExited: null,
                    size: size,
                    flags: hasMenuBar ? ImWindowFlag.HasMenuBar : ImWindowFlag.None))
                return;

            // No Scrollable() here. Wrapping the whole window's content in one produced
            // a second vertical scrollbar beside the window's own, and the SDK does not
            // do it either: ZeepSettingsDrawer bounds its panels to GetLayoutHeight()
            // and scrolls inside those, never around the window's entire contents.
            foreach (var c in controls)
                c.Draw(gui);

            gui.EndWindow();
        }
    }
}
