using System.Collections.Generic;
using ZeepSDK.Settings.Layout;

namespace ZeepSDK.Settings.Drawers;

/// <summary>
/// Turns a resolved <see cref="ModSettingsLayout"/> into the drawers that render it.
/// Type factories run when their rows are rendered into drawers.
/// </summary>
internal static class ZeepSettingsLayoutRenderer
{
    /// <summary>
    /// The tab bar (when the layout has tabs), followed by the flat sections.
    /// </summary>
    public static IEnumerable<IZeepSettingsDrawer> Render(ModSettingsLayout layout)
    {
        if (layout.Tabs.Count > 0)
            yield return RenderTabs(layout.Tabs);

        foreach (var drawer in RenderSections(layout.FlatSections))
            yield return drawer;
    }

    public static IEnumerable<IZeepSettingsDrawer> RenderSections(IEnumerable<ModSettingsLayoutSection> sections)
    {
        foreach (var section in sections)
        {
            foreach (var drawer in RenderSection(section))
                yield return drawer;
        }
    }

    /// <summary>
    /// Section header, each row followed by a separator, then trailing section spacing.
    /// </summary>
    public static IEnumerable<IZeepSettingsDrawer> RenderSection(ModSettingsLayoutSection section)
    {
        yield return new ZeepSettingsHeaderDrawer(section.Name);

        foreach (var row in section.Rows)
        {
            yield return RenderRow(row);
            yield return new ZeepSettingsSeparatorDrawer();
        }

        yield return new ZeepSettingsSectionSpacingDrawer();
    }

    public static ZeepSettingsTabbedSectionsDrawer RenderTabs(IReadOnlyList<ModSettingsLayoutTab> tabs)
    {
        var contents = new List<ZeepSettingsTabbedSectionsDrawer.TabContent>(tabs.Count);
        foreach (var tab in tabs)
        {
            var drawers = new List<IZeepSettingsDrawer>();
            foreach (var item in tab.Items)
            {
                switch (item)
                {
                    case ModSettingsLayoutTabSection sectionItem:
                        drawers.AddRange(RenderSection(sectionItem.Section));
                        break;

                    case ModSettingsLayoutTabRow rowItem:
                        drawers.Add(RenderRow(rowItem.Row));
                        drawers.Add(new ZeepSettingsSeparatorDrawer());
                        break;

                    case ModSettingsLayoutTabDrawer drawerItem:
                        drawers.Add(drawerItem.Drawer);
                        break;
                }
            }

            contents.Add(new ZeepSettingsTabbedSectionsDrawer.TabContent(tab.Label, drawers));
        }

        return new ZeepSettingsTabbedSectionsDrawer(contents);
    }

    private static IZeepSettingsDrawer RenderRow(ModSettingsLayoutRow row)
    {
        return row.DrawerKind switch
        {
            ModSettingsRowDrawerKind.Entry => new ZeepSettingsCustomConfigEntryDrawer(row.Entry, row.Label, row.EntryDrawer),
            ModSettingsRowDrawerKind.Type => row.CreateTypeDrawer() ?? new ZeepSettingsEntryDrawer(row.Entry, row.Label),
            _ => new ZeepSettingsEntryDrawer(row.Entry, row.Label)
        };
    }
}
