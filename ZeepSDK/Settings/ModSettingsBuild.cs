using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.Utilities;

namespace ZeepSDK.Settings;

/// <summary>
/// One resolution of a <see cref="ModSettingsProfile"/> against a plugin's config entries.
/// Decides which drawers are shown, in which order, for which sections, entries and tabs.
/// </summary>
/// <remarks>
/// Rules:
/// <list type="bullet">
/// <item>Sections keep the order in which their first entry was bound.</item>
/// <item>Entries in a section are sorted naturally by label (custom label, else key), then by key.</item>
/// <item>Hidden entries (<c>[hide]</c>/<c>[hidden]</c>) are skipped.</item>
/// <item>An entry's drawer is its per-entry drawer, else its type drawer, else the built-in row.</item>
/// <item>Sections and entries placed in a tab are not repeated in the flat sections below the tabs.</item>
/// </list>
/// </remarks>
internal sealed class ModSettingsBuild
{
    private readonly ModSettingsProfile _profile;
    private readonly IModSettingsDrawerKit _kit;
    private readonly HashSet<ConfigEntryBase> _pluginEntries = new();
    private TabPlacement _configured;

    // Placed by CreateTabContents(configure); only CreateFlatSectionDrawers(excludeTabbed: true) leaves them out.
    private readonly TabPlacement _composed = new();

    private sealed class TabPlacement
    {
        public readonly HashSet<string> Sections = new(StringComparer.Ordinal);
        public readonly HashSet<ConfigEntryBase> Entries = new();
        public IReadOnlyList<ModSettingsTabDefinition> Tabs = [];

        public void Add(IReadOnlyList<ModSettingsTabDefinition> tabs)
        {
            foreach (ModSettingsTabDefinition tab in tabs)
            {
                foreach (ModSettingsTabItem item in tab.Items)
                {
                    switch (item)
                    {
                        case ModSettingsTabSectionItem sectionItem:
                            Sections.Add(sectionItem.SectionName);
                            break;
                        case ModSettingsTabEntryItem entryItem:
                            Entries.Add(entryItem.Entry);
                            break;
                    }
                }
            }
        }
    }

    internal ModSettingsBuild(ModSettingsProfile profile, IEnumerable<ConfigEntryBase> pluginEntries, IModSettingsDrawerKit kit)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _kit = kit ?? throw new ArgumentNullException(nameof(kit));
        EntriesBySection = GroupBySection(pluginEntries);
    }

    public string PluginGuid => _profile.PluginGuid;

    /// <summary>
    /// The plugin's config entries grouped by section, sorted for display.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ConfigEntryBase>> EntriesBySection { get; }

    /// <summary>
    /// The configured tabs (if any), followed by every section and entry not placed in a configured tab.
    /// Tabs created through <see cref="CreateTabContents(Action{ModSettingsTabsBuilder})"/> do not affect it.
    /// </summary>
    public IReadOnlyList<IZeepSettingsDrawer> CreateDefaultDrawers()
    {
        var drawers = new List<IZeepSettingsDrawer>();

        TabPlacement configured = ResolveConfiguredTabs();
        if (configured.Tabs.Count > 0)
            drawers.Add(_kit.Tabs(CreateTabContents(configured)));

        AppendFlatSections(drawers, configured, composed: null);
        return drawers;
    }

    /// <summary>
    /// Header, entries and spacing of one section, including entries that are also placed in a tab.
    /// </summary>
    public IReadOnlyList<IZeepSettingsDrawer> CreateSectionDrawers(string section)
    {
        var drawers = new List<IZeepSettingsDrawer>();
        if (section != null && EntriesBySection.TryGetValue(section, out IReadOnlyList<ConfigEntryBase> entries))
            AppendSection(drawers, section, entries, excludedEntries: null);

        return drawers;
    }

    /// <summary>
    /// Every section as a flat list.
    /// </summary>
    /// <param name="excludeTabbed">
    /// Leave out sections and entries placed in the configured tabs, or in tabs created through
    /// <see cref="CreateTabContents(Action{ModSettingsTabsBuilder})"/> on this build.
    /// </param>
    public IReadOnlyList<IZeepSettingsDrawer> CreateFlatSectionDrawers(bool excludeTabbed)
    {
        var drawers = new List<IZeepSettingsDrawer>();
        if (excludeTabbed)
            AppendFlatSections(drawers, ResolveConfiguredTabs(), _composed);
        else
            AppendFlatSections(drawers, configured: null, composed: null);

        return drawers;
    }

    /// <summary>
    /// Runs a tab layout callback and resolves its tabs. Exceptions from the callback propagate.
    /// </summary>
    public IReadOnlyList<ModSettingsTabContent> CreateTabContents(Action<ModSettingsTabsBuilder> configure)
    {
        if (configure == null)
            throw new ArgumentNullException(nameof(configure));

        var builder = new ModSettingsTabsBuilder(EntriesBySection, PluginGuid);
        configure(builder);

        var placement = new TabPlacement { Tabs = builder.Build() };
        placement.Add(placement.Tabs);
        _composed.Add(placement.Tabs);
        return CreateTabContents(placement);
    }

    private TabPlacement ResolveConfiguredTabs()
    {
        if (_configured != null)
            return _configured;

        _configured = new TabPlacement { Tabs = _profile.ResolveTabs(EntriesBySection, _pluginEntries) };
        _configured.Add(_configured.Tabs);
        return _configured;
    }

    private void AppendFlatSections(List<IZeepSettingsDrawer> drawers, TabPlacement configured, TabPlacement composed)
    {
        HashSet<ConfigEntryBase> excludedEntries = null;
        if (configured != null || composed != null)
        {
            excludedEntries = new HashSet<ConfigEntryBase>();
            if (configured != null)
                excludedEntries.UnionWith(configured.Entries);
            if (composed != null)
                excludedEntries.UnionWith(composed.Entries);
        }

        foreach ((string section, IReadOnlyList<ConfigEntryBase> entries) in EntriesBySection)
        {
            if ((configured != null && configured.Sections.Contains(section)) ||
                (composed != null && composed.Sections.Contains(section)))
            {
                continue;
            }

            AppendSection(drawers, section, entries, excludedEntries);
        }
    }

    private List<ModSettingsTabContent> CreateTabContents(TabPlacement placement)
    {
        IReadOnlyList<ModSettingsTabDefinition> tabs = placement.Tabs;
        var contents = new List<ModSettingsTabContent>(tabs.Count);
        foreach (ModSettingsTabDefinition tab in tabs)
        {
            var drawers = new List<IZeepSettingsDrawer>();
            foreach (ModSettingsTabItem item in tab.Items)
            {
                switch (item)
                {
                    case ModSettingsTabSectionItem sectionItem:
                        if (EntriesBySection.TryGetValue(sectionItem.SectionName, out IReadOnlyList<ConfigEntryBase> entries))
                            AppendSection(drawers, sectionItem.SectionName, entries, placement.Entries);
                        break;

                    case ModSettingsTabEntryItem entryItem:
                        if (TryCreateEntryDrawer(entryItem.Entry, entryItem.Label, out IZeepSettingsDrawer entryDrawer))
                        {
                            drawers.Add(entryDrawer);
                            drawers.Add(_kit.Separator());
                        }

                        break;

                    case ModSettingsTabDrawerItem drawerItem:
                        drawers.Add(drawerItem.Drawer);
                        break;
                }
            }

            if (drawers.Count > 0)
                contents.Add(new ModSettingsTabContent(tab.Label, drawers));
        }

        return contents;
    }

    private void AppendSection(
        List<IZeepSettingsDrawer> drawers,
        string section,
        IReadOnlyList<ConfigEntryBase> entries,
        HashSet<ConfigEntryBase> excludedEntries)
    {
        var remaining = new List<ConfigEntryBase>(entries.Count);
        foreach (ConfigEntryBase entry in entries)
        {
            if (excludedEntries == null || !excludedEntries.Contains(entry))
                remaining.Add(entry);
        }

        // Every entry of the section is shown in a tab instead.
        if (remaining.Count == 0 && entries.Count > 0)
            return;

        drawers.Add(_kit.Header(section));

        var anyVisible = false;
        foreach (ConfigEntryBase entry in remaining)
        {
            if (!TryCreateEntryDrawer(entry, explicitLabel: null, out IZeepSettingsDrawer drawer))
                continue;

            anyVisible = true;
            drawers.Add(drawer);
            drawers.Add(_kit.Separator());
        }

        if (anyVisible)
            drawers.Add(_kit.SectionSpacing());
    }

    private bool TryCreateEntryDrawer(ConfigEntryBase entry, string explicitLabel, out IZeepSettingsDrawer drawer)
    {
        drawer = null;
        if (entry == null || ZeepSettingsEntryMetadata.IsHidden(entry))
            return false;

        string label = explicitLabel ?? _profile.GetLabel(entry);

        Func<ConfigEntryBase, string, IZeepSettingsDrawer> entryFactory = _profile.GetEntryDrawer(entry);
        if (entryFactory != null && TryInvoke(entryFactory, entry, label, out drawer))
            return true;

        if (_profile.TypeDrawers.TryGetFactory(entry.SettingType, out Func<ConfigEntryBase, string, IZeepSettingsDrawer> typeFactory) &&
            TryInvoke(typeFactory, entry, label, out drawer))
        {
            return true;
        }

        drawer = _kit.Entry(entry, label);
        return true;
    }

    private bool TryInvoke(
        Func<ConfigEntryBase, string, IZeepSettingsDrawer> factory,
        ConfigEntryBase entry,
        string label,
        out IZeepSettingsDrawer drawer)
    {
        try
        {
            drawer = factory(entry, label);
            return drawer != null;
        }
        catch (Exception ex)
        {
            _profile.ReportError(
                $"Creating the drawer for '{entry.Definition.Section}.{entry.Definition.Key}' of '{PluginGuid}' failed; using the next drawer.",
                ex);
            drawer = null;
            return false;
        }
    }

    private Dictionary<string, IReadOnlyList<ConfigEntryBase>> GroupBySection(IEnumerable<ConfigEntryBase> pluginEntries)
    {
        var sections = new Dictionary<string, List<ConfigEntryBase>>(StringComparer.Ordinal);
        var order = new List<string>();

        foreach (ConfigEntryBase entry in pluginEntries)
        {
            if (entry == null || !_pluginEntries.Add(entry))
                continue;

            string section = entry.Definition.Section;
            if (!sections.TryGetValue(section, out List<ConfigEntryBase> entries))
            {
                sections.Add(section, entries = []);
                order.Add(section);
            }

            entries.Add(entry);
        }

        var result = new Dictionary<string, IReadOnlyList<ConfigEntryBase>>(sections.Count, StringComparer.Ordinal);
        foreach (string section in order)
        {
            List<ConfigEntryBase> entries = sections[section];
            entries.Sort(CompareForDisplay);
            result[section] = entries;
        }

        return result;
    }

    private int CompareForDisplay(ConfigEntryBase a, ConfigEntryBase b)
    {
        int cmp = NaturalStringComparer.Instance.Compare(SortKey(a), SortKey(b));
        return cmp != 0
            ? cmp
            : string.Compare(a.Definition.Key, b.Definition.Key, StringComparison.Ordinal);
    }

    private string SortKey(ConfigEntryBase entry) => _profile.GetLabel(entry) ?? entry.Definition.Key;
}
