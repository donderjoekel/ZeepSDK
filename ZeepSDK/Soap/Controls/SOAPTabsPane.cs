using System.Collections.Generic;
using Imui.Controls;
using Imui.Core;
using UnityEngine;

namespace ZeepSDK.Soap.Controls
{
    internal class SOAPTabsPane : SOAPControl
    {
        private List<(string label, List<SOAPControl>)> tabs = new List<(string label, List<SOAPControl>)>();
        private int selectedTabIndex;

        public SOAPTabsPane(string windowId, string controlId, SOAPEventBus events)
            : base(windowId, controlId, events) { }

        public SOAPTabsPane AddTab(string label, params SOAPControl[] controls)
        {
            tabs.Add((label, new List<SOAPControl>(controls)));
            return this;
        }

        public override IEnumerable<SOAPControl> Children
        {
            get
            {
                foreach ((string _, List<SOAPControl> controls) in tabs)
                {
                    foreach (SOAPControl control in controls)
                        yield return control;
                }
            }
        }

        protected override void DrawControl(ImGui gui)
        {
            if (tabs.Count == 0)
                return;

            selectedTabIndex = Mathf.Clamp(selectedTabIndex, 0, tabs.Count - 1);

            // This mirrors ZeepSettingsTabbedSectionsDrawer rather than calling
            // BeginTabsPane. BeginTabsPane needs its height up front, which is why this
            // used to hard-code four rows; building the tab bar from ImTabsPane's own
            // pieces instead lets the selected tab's contents sit in the normal layout
            // flow and take exactly the space they need, as the SDK's tabs do.
            gui.PushId("tabs");
            {
                using (gui.Horizontal(gui.GetLayoutWidth()))
                {
                    for (int i = 0; i < tabs.Count; i++)
                    {
                        gui.PushId(gui.GetControlId((uint)i));
                        {
                            uint controlId = gui.GetNextControlId();
                            ImRect rect = ImTabsPane.AddButtonRect(gui, tabs[i].label, default);
                            if (ImTabsPane.TabBarButton(gui, controlId, selectedTabIndex == i, tabs[i].label, rect))
                                selectedTabIndex = i;
                        }
                        gui.PopId();
                    }
                }
            }
            gui.PopId();

            if (gui.Style.Tabs.SeparatorThickness > 0f)
            {
                ImRect sepRect = gui.AddLayoutRect(gui.GetLayoutWidth(), gui.Style.Tabs.SeparatorThickness);
                gui.Canvas.Rect(sepRect, gui.Style.Tabs.SeparatorColor);
            }

            gui.AddSpacing(gui.Style.Layout.Spacing);

            // Only the selected tab's children are drawn, so the control sequence
            // changes as tabs are switched. Scope the content by tab index to keep
            // control identity stable, as ZeepSettingsTabbedSectionsDrawer does.
            gui.PushId("content");
            {
                gui.PushId(gui.GetControlId((uint)selectedTabIndex));
                {
                    foreach (SOAPControl c in tabs[selectedTabIndex].Item2)
                        c.Draw(gui);
                }
                gui.PopId();
            }
            gui.PopId();
        }
    }
}
