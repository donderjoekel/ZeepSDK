using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings.Drawers;

namespace ZeepSDK.Settings.Layout;

/// <summary>
/// The resolved layout of one plugin's settings panel: tabs, then sections, then rows.
/// Plain data built by <see cref="ModSettingsLayoutRegistry.Build(string, IEnumerable{ConfigEntryBase})"/>;
/// the Imui drawers only render it.
/// </summary>
internal sealed class ModSettingsLayout
{
    internal ModSettingsLayout(
        IReadOnlyDictionary<string, IReadOnlyList<ConfigEntryBase>> entriesBySection,
        IReadOnlyList<ModSettingsLayoutSection> sections,
        IReadOnlyList<ModSettingsLayoutTab> tabs,
        IReadOnlyList<ModSettingsLayoutSection> flatSections,
        IReadOnlyList<string> warnings,
        Exception tabSpecError)
    {
        EntriesBySection = entriesBySection;
        Sections = sections;
        Tabs = tabs;
        FlatSections = flatSections;
        Warnings = warnings;
        TabSpecError = tabSpecError;
    }

    /// <summary>
    /// Every config entry grouped by section in config order, sorted within each section, hidden entries included.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ConfigEntryBase>> EntriesBySection { get; }

    /// <summary>
    /// Every section with at least one visible row, in config order.
    /// </summary>
    public IReadOnlyList<ModSettingsLayoutSection> Sections { get; }

    /// <summary>
    /// The tabs that have content. Empty when no tab spec applies.
    /// </summary>
    public IReadOnlyList<ModSettingsLayoutTab> Tabs { get; }

    /// <summary>
    /// The sections not placed in a tab. These render flat below the tab bar.
    /// </summary>
    public IReadOnlyList<ModSettingsLayoutSection> FlatSections { get; }

    /// <summary>
    /// Problems found while validating the tab spec, such as unknown or duplicate sections.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>
    /// The exception the registered tab spec threw, if any. The layout then has no tabs.
    /// </summary>
    public Exception TabSpecError { get; }

    public bool TryGetSection(string name, out ModSettingsLayoutSection section)
    {
        foreach (var candidate in Sections)
        {
            if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
            {
                section = candidate;
                return true;
            }
        }

        section = null;
        return false;
    }
}

internal sealed class ModSettingsLayoutTab
{
    internal ModSettingsLayoutTab(string label, IReadOnlyList<ModSettingsLayoutTabItem> items)
    {
        Label = label;
        Items = items;
    }

    public string Label { get; }

    public IReadOnlyList<ModSettingsLayoutTabItem> Items { get; }
}

internal abstract class ModSettingsLayoutTabItem;

internal sealed class ModSettingsLayoutTabSection : ModSettingsLayoutTabItem
{
    internal ModSettingsLayoutTabSection(ModSettingsLayoutSection section) => Section = section;

    public ModSettingsLayoutSection Section { get; }
}

internal sealed class ModSettingsLayoutTabRow : ModSettingsLayoutTabItem
{
    internal ModSettingsLayoutTabRow(ModSettingsLayoutRow row) => Row = row;

    public ModSettingsLayoutRow Row { get; }
}

internal sealed class ModSettingsLayoutTabDrawer : ModSettingsLayoutTabItem
{
    internal ModSettingsLayoutTabDrawer(IZeepSettingsDrawer drawer) => Drawer = drawer;

    public IZeepSettingsDrawer Drawer { get; }
}

internal sealed class ModSettingsLayoutSection
{
    internal ModSettingsLayoutSection(string name, IReadOnlyList<ModSettingsLayoutRow> rows)
    {
        Name = name;
        Rows = rows;
    }

    public string Name { get; }

    /// <summary>
    /// The visible rows of this section, sorted. Never empty.
    /// </summary>
    public IReadOnlyList<ModSettingsLayoutRow> Rows { get; }
}

/// <summary>
/// Which drawer a row requests: per-entry callback, then type factory, then the built-in row.
/// </summary>
internal enum ModSettingsRowDrawerKind
{
    Default,
    Type,
    Entry
}

internal sealed class ModSettingsLayoutRow
{
    private readonly ModSettingsConfigEntryTypeDrawerFactory _typeDrawerFactory;

    internal ModSettingsLayoutRow(
        ConfigEntryBase entry,
        string label,
        ModSettingsRowDrawerKind drawerKind,
        ModSettingsConfigEntryDrawDelegate entryDrawer,
        ModSettingsConfigEntryTypeDrawerFactory typeDrawerFactory)
    {
        Entry = entry;
        Label = label;
        DrawerKind = drawerKind;
        EntryDrawer = entryDrawer;
        _typeDrawerFactory = typeDrawerFactory;
    }

    public ConfigEntryBase Entry { get; }

    /// <summary>
    /// The explicit or custom label, or <see langword="null"/> when the config key applies.
    /// </summary>
    public string Label { get; }

    public string DisplayLabel => Label ?? Entry.Definition.Key;

    public ModSettingsRowDrawerKind DrawerKind { get; }

    /// <summary>
    /// The per-entry callback when <see cref="DrawerKind"/> is <see cref="ModSettingsRowDrawerKind.Entry"/>.
    /// </summary>
    public ModSettingsConfigEntryDrawDelegate EntryDrawer { get; }

    /// <summary>
    /// Creates the type drawer, or returns <see langword="null"/> if the built-in drawer should be used.
    /// </summary>
    public IZeepSettingsDrawer CreateTypeDrawer() => _typeDrawerFactory?.Invoke(Entry, Label);
}
