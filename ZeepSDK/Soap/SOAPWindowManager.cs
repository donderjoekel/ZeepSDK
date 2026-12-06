using BepInEx.Logging;
using Imui.Core;
using UnityEngine;
using ZeepSDK.LevelEditor;
using ZeepSDK.UI;
using ZeepSDK.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZeepSDK.Soap
{
    internal class SOAPWindowManager : IZeepGUIDrawer
    {
        private static readonly ManualLogSource Logger =
            LoggerFactory.GetLogger(typeof(SOAPWindowManager));

        private List<SOAPWindow> windows = new List<SOAPWindow>();
        private Dictionary<string, SOAPWindow> windowsById = new Dictionary<string, SOAPWindow>();

        /// <summary>
        /// True while an open window has the cursor over it. Used to decide whether
        /// SOAP claims game input, the way ZeepSettingsDrawer does for its window.
        /// </summary>
        public bool WantsInput { get; private set; }

        private bool cursorApplied;
        private bool previousCursorVisible;
        private CursorLockMode previousCursorLockMode;

        public int Count => windows.Count;

        public IEnumerable<SOAPWindow> Windows => windows;

        public bool Contains(string windowId)
        {
            return windowsById.ContainsKey(windowId);
        }

        public SOAPWindow Get(string windowId)
        {
            windowsById.TryGetValue(windowId, out var window);
            return window;
        }

        public void Add(SOAPWindow window)
        {
            if (window == null)
                return;

            // Enforce unique window IDs
            if (windowsById.ContainsKey(window.WindowId))
            {
                Logger.LogError($"Duplicate WindowId '{window.WindowId}'");
                return;
            }

            windows.Add(window);
            windowsById.Add(window.WindowId, window);
        }

        public void Remove(string windowId)
        {
            if (!windowsById.TryGetValue(windowId, out var window))
                return;

            windows.Remove(window);
            windowsById.Remove(windowId);
        }

        public void Clear()
        {
            windows.Clear();
            windowsById.Clear();
        }

        public void OnZeepGUI(ImGui gui)
        {
            // A closed window stays registered; only Remove destroys it. Draw over a
            // snapshot because control events are dispatched to Lua mid-draw, and a
            // script is free to call SOAP.LoadWindow or SOAP.Remove from a handler.
            var snapshot = windows.ToArray();

            // finally, not catch: an exception still propagates to ZeepGUI exactly as
            // it would from any other drawer, but it cannot leave the cursor hidden or
            // the level editor's mouse block held.
            int drawn = 0;

            try
            {
                for (; drawn < snapshot.Length; drawn++)
                {
                    snapshot[drawn].Draw(gui);
                }
            }
            finally
            {
                for (int i = drawn; i < snapshot.Length; i++)
                {
                    snapshot[i].MouseOver = false;
                }

                UpdateInputBlock();
                UpdateCursorState();
            }
        }

        /// <summary>
        /// Shows the cursor while any open window asked for it, keeps reasserting it
        /// against anything else that takes it away, and restores whatever the game had
        /// when the last such window closes. Scripts are loaded from an
        /// online lobby, where the cursor is hidden and locked, so without this a
        /// window can be drawn but never clicked.
        /// </summary>
        private void UpdateCursorState()
        {
            bool wantsCursor = false;

            for (int i = 0; i < windows.Count; i++)
            {
                if (!windows[i].Open || !windows[i].WantsCursor)
                    continue;

                wantsCursor = true;
                break;
            }

            if (!wantsCursor)
            {
                RestoreCursor();
                return;
            }

            // Capture the game's state only on the way in, so a later reassert does not
            // record our own cursor as the thing to restore.
            if (!cursorApplied)
            {
                previousCursorVisible = Cursor.visible;
                previousCursorLockMode = Cursor.lockState;
                cursorApplied = true;
            }

            // Reassert every frame rather than once on the transition. Other game
            // systems take the cursor back while the window is still open -- opening
            // chat is the one that turned this up -- and none of them tell us they did,
            // so the only reliable fix is to keep putting it back for as long as a
            // window is asking for it.
            if (!Cursor.visible || Cursor.lockState != CursorLockMode.None)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
        }

        private void RestoreCursor()
        {
            if (!cursorApplied)
                return;

            cursorApplied = false;
            Cursor.visible = previousCursorVisible;
            Cursor.lockState = previousCursorLockMode;
        }

        private void UpdateInputBlock()
        {
            bool wantsInput = false;

            for (int i = 0; i < windows.Count; i++)
            {
                if (!windows[i].Open || !windows[i].MouseOver)
                    continue;

                wantsInput = true;
                break;
            }

            if (wantsInput == WantsInput)
                return;

            WantsInput = wantsInput;

            if (wantsInput)
                LevelEditorApi.BlockMouseInput(this);
            else
                LevelEditorApi.UnblockMouseInput(this);
        }

        /// <summary>
        /// Drops anything held on the game's behalf. Called on shutdown so a reload
        /// can't leave the cursor or the level editor's mouse block stranded.
        /// </summary>
        public void ReleaseInputBlock()
        {
            RestoreCursor();

            if (!WantsInput)
                return;

            WantsInput = false;
            LevelEditorApi.UnblockMouseInput(this);
        }
    }
}
