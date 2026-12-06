using System.Collections.Generic;
using BepInEx.Configuration;

namespace ZeepSDK.Settings.Drawers;

/// <summary>
/// Creates the built-in Imui drawers for a <see cref="ModSettingsBuild"/>.
/// </summary>
internal sealed class ImuiModSettingsDrawerKit : IModSettingsDrawerKit
{
    public static ImuiModSettingsDrawerKit Instance { get; } = new();

    private ImuiModSettingsDrawerKit()
    {
    }

    public IZeepSettingsDrawer Header(string section) => new ZeepSettingsHeaderDrawer(section);

    public IZeepSettingsDrawer Entry(ConfigEntryBase entry, string label) => new ZeepSettingsEntryDrawer(entry, label);

    public IZeepSettingsDrawer Separator() => new ZeepSettingsSeparatorDrawer();

    public IZeepSettingsDrawer SectionSpacing() => new ZeepSettingsSectionSpacingDrawer();

    public IZeepSettingsDrawer Tabs(IReadOnlyList<ModSettingsTabContent> tabs) => new ZeepSettingsTabbedSectionsDrawer(tabs);
}
