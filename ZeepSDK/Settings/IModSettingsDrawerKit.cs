using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings.Drawers;

namespace ZeepSDK.Settings;

/// <summary>
/// Creates the concrete drawers a <see cref="ModSettingsBuild"/> lays out.
/// Keeps the layout decisions separate from the ImGui drawing code.
/// </summary>
internal interface IModSettingsDrawerKit
{
    IZeepSettingsDrawer Header(string section);

    /// <summary>
    /// The built-in row for a config entry. <paramref name="label"/> is null when the config key should be used.
    /// </summary>
    IZeepSettingsDrawer Entry(ConfigEntryBase entry, string label);

    IZeepSettingsDrawer Separator();

    IZeepSettingsDrawer SectionSpacing();

    IZeepSettingsDrawer Tabs(IReadOnlyList<ModSettingsTabContent> tabs);
}

/// <summary>
/// The resolved drawers of a single tab.
/// </summary>
internal sealed class ModSettingsTabContent
{
    public string Label { get; }
    public IReadOnlyList<IZeepSettingsDrawer> Drawers { get; }

    public ModSettingsTabContent(string label, IReadOnlyList<IZeepSettingsDrawer> drawers)
    {
        Label = label;
        Drawers = drawers;
    }
}
