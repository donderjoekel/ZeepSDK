using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using Xunit;
using ZeepSDK.Settings;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.Settings.Layout;

namespace ZeepSDK.Tests;

public class ModSettingsLayoutTests
{
    private const string Guid = "com.example.mod";

    private readonly ModSettingsLayoutRegistry _registry = new();
    private readonly ConfigFile _config = NewConfig();

    private enum Mode
    {
        Fast,
        Slow
    }

    private sealed class StubDrawer : IZeepSettingsDrawer;

    private ModSettingsLayout Build() => _registry.Build(Guid, Entries());

    private IEnumerable<ConfigEntryBase> Entries() => _config.Select(pair => pair.Value);

    private static ConfigFile NewConfig()
    {
        string path = Path.Combine(Path.GetTempPath(), $"zeepsdk-layout-{System.Guid.NewGuid():N}.cfg");
        return new ConfigFile(path, saveOnInit: false) { SaveOnConfigSet = false };
    }

    private static string[] SectionNames(IEnumerable<ModSettingsLayoutSection> sections)
        => sections.Select(section => section.Name).ToArray();

    private static string[] RowLabels(ModSettingsLayoutSection section)
        => section.Rows.Select(row => row.DisplayLabel).ToArray();

    [Fact]
    public void WithoutTabs_AllSectionsAreFlatInConfigOrder()
    {
        _config.Bind("General", "Enabled", true);
        _config.Bind("Audio", "Volume", 1f);

        ModSettingsLayout layout = Build();

        Assert.Empty(layout.Tabs);
        Assert.Equal(["General", "Audio"], SectionNames(layout.FlatSections));
        Assert.Equal(["General", "Audio"], SectionNames(layout.Sections));
    }

    [Fact]
    public void WithTabs_AssignedSectionsGoToTabsAndTheRestStayFlat()
    {
        _config.Bind("General", "Enabled", true);
        _config.Bind("Combat", "Damage", 1);
        _config.Bind("Sound", "Volume", 1f);
        _config.Bind("Misc", "Other", "x");

        _registry.ConfigureTabs(Guid, tabs =>
        {
            tabs.Tab("Gameplay", "General", "Combat");
            tabs.Tab("Audio", "Sound");
        });

        ModSettingsLayout layout = Build();

        Assert.Equal(["Gameplay", "Audio"], layout.Tabs.Select(tab => tab.Label));
        Assert.Equal(
            ["General", "Combat"],
            layout.Tabs[0].Items.Cast<ModSettingsLayoutTabSection>().Select(item => item.Section.Name));
        Assert.Equal(["Misc"], SectionNames(layout.FlatSections));
        Assert.Equal(["General", "Combat", "Sound", "Misc"], SectionNames(layout.Sections));
        Assert.Empty(layout.Warnings);
    }

    [Fact]
    public void ClearTabs_RestoresFlatLayout()
    {
        _config.Bind("General", "Enabled", true);
        _registry.ConfigureTabs(Guid, tabs => tabs.Tab("Gameplay", "General"));

        _registry.ClearTabs(Guid);
        ModSettingsLayout layout = Build();

        Assert.Empty(layout.Tabs);
        Assert.Equal(["General"], SectionNames(layout.FlatSections));
    }

    [Fact]
    public void DuplicateSection_StaysInFirstTabAndIsReported()
    {
        _config.Bind("General", "Enabled", true);
        _config.Bind("Sound", "Volume", 1f);

        _registry.ConfigureTabs(Guid, tabs =>
        {
            tabs.Tab("First", "General");
            tabs.Tab("Second", "General", "Sound");
        });

        ModSettingsLayout layout = Build();

        Assert.Equal(2, layout.Tabs.Count);
        Assert.Equal(
            ["Sound"],
            layout.Tabs[1].Items.Cast<ModSettingsLayoutTabSection>().Select(item => item.Section.Name));
        string warning = Assert.Single(layout.Warnings);
        Assert.Contains("'General'", warning);
        Assert.Contains("multiple tabs", warning);
    }

    [Fact]
    public void UnknownSection_IsSkippedAndReported_AndEmptyTabIsDropped()
    {
        _config.Bind("General", "Enabled", true);

        _registry.ConfigureTabs(Guid, tabs =>
        {
            tabs.Tab("Gameplay", "General");
            tabs.Tab("Ghost", "Missing");
        });

        ModSettingsLayout layout = Build();

        ModSettingsLayoutTab tab = Assert.Single(layout.Tabs);
        Assert.Equal("Gameplay", tab.Label);
        string warning = Assert.Single(layout.Warnings);
        Assert.Contains("unknown section 'Missing'", warning);
    }

    [Fact]
    public void SectionBoundAfterTabsWereConfigured_IsPlacedInItsTab()
    {
        _registry.ConfigureTabs(Guid, tabs => tabs.Tab("Gameplay", "Late"));

        _config.Bind("Late", "Value", 3);
        ModSettingsLayout layout = Build();

        ModSettingsLayoutTab tab = Assert.Single(layout.Tabs);
        var section = Assert.IsType<ModSettingsLayoutTabSection>(Assert.Single(tab.Items));
        Assert.Equal("Late", section.Section.Name);
        Assert.Empty(layout.FlatSections);
        Assert.Empty(layout.Warnings);
    }

    [Fact]
    public void TabSpec_CanBindAndCustomizeASectionInTheSameBuild()
    {
        ModSettingsConfigEntryDrawDelegate drawer = (_, _, _) => { };
        _registry.ConfigureTabs(Guid, tabs =>
        {
            var entry = _config.Bind("Late", "Value", 3);
            _registry.SetLabel(Guid, entry.Definition, "Custom Value");
            _registry.SetEntryDrawer(Guid, entry.Definition, drawer);
            tabs.Tab("Gameplay", "Late");
        });

        var layout = Build();

        var section = Assert.IsType<ModSettingsLayoutTabSection>(Assert.Single(Assert.Single(layout.Tabs).Items));
        var row = Assert.Single(section.Section.Rows);
        Assert.Equal("Custom Value", row.DisplayLabel);
        Assert.Same(drawer, row.EntryDrawer);
        Assert.Empty(layout.FlatSections);
        Assert.Empty(layout.Warnings);
    }

    [Fact]
    public void EntryReferencedByTabSpecButBoundLater_IsResolvedAtBuildTime()
    {
        ConfigEntry<bool> late = null;
        _registry.ConfigureTabs(Guid, tabs => tabs.Tab("Tools").Entry(late, "Rebuild"));

        late = _config.Bind("Tools", "RebuildCache", false);
        ModSettingsLayout layout = Build();

        var row = Assert.IsType<ModSettingsLayoutTabRow>(Assert.Single(Assert.Single(layout.Tabs).Items));
        Assert.Same(late, row.Row.Entry);
        Assert.Equal("Rebuild", row.Row.DisplayLabel);
    }

    [Fact]
    public void TabSpecThatThrows_FallsBackToFlatLayoutAndReportsTheError()
    {
        _config.Bind("General", "Enabled", true);
        _registry.ConfigureTabs(Guid, _ => throw new InvalidOperationException("boom"));

        ModSettingsLayout layout = Build();

        Assert.Empty(layout.Tabs);
        Assert.Equal(["General"], SectionNames(layout.FlatSections));
        Assert.IsType<InvalidOperationException>(layout.TabSpecError);
    }

    [Fact]
    public void ExplicitTabSpec_ReplacesRegisteredSpecAndPropagatesErrors()
    {
        _config.Bind("General", "Enabled", true);
        _config.Bind("Sound", "Volume", 1f);
        _registry.ConfigureTabs(Guid, tabs => tabs.Tab("Registered", "General"));

        ModSettingsLayout layout = _registry.Build(Guid, Entries(), tabs => tabs.Tab("Adhoc", "Sound"));

        Assert.Equal("Adhoc", Assert.Single(layout.Tabs).Label);
        Assert.Throws<InvalidOperationException>(
            () => _registry.Build(Guid, Entries(), _ => throw new InvalidOperationException()));
    }

    [Fact]
    public void TabItems_KeepOrderAndCarryDrawersAndEntries()
    {
        var enabled = _config.Bind("General", "Enabled", true);
        var help = new StubDrawer();

        _registry.ConfigureTabs(Guid, tabs => tabs.Tab("Tools").Drawer(help).Entry(enabled).Section("General"));

        ModSettingsLayoutTab tab = Assert.Single(Build().Tabs);

        Assert.Same(help, Assert.IsType<ModSettingsLayoutTabDrawer>(tab.Items[0]).Drawer);
        Assert.Equal("Enabled", Assert.IsType<ModSettingsLayoutTabRow>(tab.Items[1]).Row.DisplayLabel);
        Assert.Equal("General", Assert.IsType<ModSettingsLayoutTabSection>(tab.Items[2]).Section.Name);
    }

    [Fact]
    public void Rows_AreNaturallySortedByCustomLabelThenKey()
    {
        var a = _config.Bind("List", "a", 0);
        var b = _config.Bind("List", "b", 0);
        var c = _config.Bind("List", "c", 0);
        _config.Bind("List", "Item 2", 0);

        _registry.SetLabel(Guid, a.Definition, "Item 10");
        _registry.SetLabel(Guid, b.Definition, "Item 1");
        _registry.SetLabel(Guid, c.Definition, "Item 3");

        ModSettingsLayoutSection section = Assert.Single(Build().Sections);

        Assert.Equal(["Item 1", "Item 2", "Item 3", "Item 10"], RowLabels(section));
        Assert.Equal(["b", "Item 2", "c", "a"], Build().EntriesBySection["List"].Select(e => e.Definition.Key));
    }

    [Fact]
    public void Labels_SetAfterTabsWereConfigured_AreApplied()
    {
        var enabled = _config.Bind("General", "Enabled", true);
        _registry.ConfigureTabs(Guid, tabs => tabs.Tab("Gameplay", "General"));

        _registry.SetLabel(Guid, enabled.Definition, "Enable Mod");
        var section = Assert.IsType<ModSettingsLayoutTabSection>(Assert.Single(Assert.Single(Build().Tabs).Items));

        Assert.Equal(["Enable Mod"], RowLabels(section.Section));
    }

    [Fact]
    public void ClearLabel_RestoresConfigKey()
    {
        var enabled = _config.Bind("General", "Enabled", true);
        _registry.SetLabel(Guid, enabled.Definition, "Enable Mod");

        _registry.ClearLabel(Guid, enabled.Definition);
        ModSettingsLayoutRow row = Assert.Single(Assert.Single(Build().Sections).Rows);

        Assert.Null(row.Label);
        Assert.Equal("Enabled", row.DisplayLabel);
    }

    [Fact]
    public void Labels_AreScopedToTheirPlugin()
    {
        var enabled = _config.Bind("General", "Enabled", true);
        _registry.SetLabel("com.example.other", enabled.Definition, "Other");

        ModSettingsLayoutRow row = Assert.Single(Assert.Single(Build().Sections).Rows);

        Assert.Equal("Enabled", row.DisplayLabel);
    }

    [Fact]
    public void HiddenEntries_AreOmitted_AndFullyHiddenSectionsDisappear()
    {
        _config.Bind("General", "Enabled", true);
        _config.Bind("General", "Secret", 1, "[hide] internal");
        _config.Bind("Debug", "Flag", false, "[HIDDEN] internal");

        ModSettingsLayout layout = Build();

        ModSettingsLayoutSection section = Assert.Single(layout.Sections);
        Assert.Equal(["Enabled"], RowLabels(section));
        Assert.Equal(2, layout.EntriesBySection["General"].Count);
        Assert.True(layout.EntriesBySection.ContainsKey("Debug"));
    }

    [Fact]
    public void HiddenEntries_AreOmittedFromTabs_AndFullyHiddenSectionIsNotUnknown()
    {
        var secret = _config.Bind("Debug", "Flag", false, "[hide] internal");

        _registry.ConfigureTabs(Guid, tabs => tabs.Tab("Debug", "Debug").Entry(secret));

        ModSettingsLayout layout = Build();

        Assert.Empty(layout.Tabs);
        Assert.Empty(layout.Warnings);
    }

    [Fact]
    public void HasVisibleEntries_IgnoresHiddenEntries()
    {
        _config.Bind("Debug", "Flag", false, "[hidden] internal");
        Assert.False(ModSettingsLayoutRegistry.HasVisibleEntries(Entries()));

        _config.Bind("General", "Enabled", true);
        Assert.True(ModSettingsLayoutRegistry.HasVisibleEntries(Entries()));
    }

    [Fact]
    public void DrawerPrecedence_PerEntryBeatsTypeBeatsDefault()
    {
        var custom = _config.Bind("General", "Custom", 1);
        var typed = _config.Bind("General", "Typed", 2);
        var plain = _config.Bind("General", "Plain", "x");
        var typeDrawer = new StubDrawer();
        ModSettingsConfigEntryDrawDelegate entryDrawer = (_, _, _) => { };

        _registry.SetTypeDrawer(typeof(int), (_, _) => typeDrawer);
        _registry.SetEntryDrawer(Guid, custom.Definition, entryDrawer);

        var rows = Assert.Single(Build().Sections).Rows.ToDictionary(row => row.Entry);

        Assert.Equal(ModSettingsRowDrawerKind.Entry, rows[custom].DrawerKind);
        Assert.Same(entryDrawer, rows[custom].EntryDrawer);
        Assert.Equal(ModSettingsRowDrawerKind.Type, rows[typed].DrawerKind);
        Assert.Same(typeDrawer, rows[typed].CreateTypeDrawer());
        Assert.Equal(ModSettingsRowDrawerKind.Default, rows[plain].DrawerKind);
    }

    [Fact]
    public void TypeDrawerFactory_RunsOnlyForMaterializedRows_AndReceivesResolvedLabels()
    {
        var labelled = _config.Bind("General", "Labelled", Mode.Fast);
        var unlabelled = _config.Bind("General", "Unlabelled", Mode.Slow);
        var received = new Dictionary<ConfigEntryBase, string>();

        _registry.SetLabel(Guid, labelled.Definition, "Speed");
        _registry.SetTypeDrawer(typeof(Mode), (entry, label) =>
        {
            received[entry] = label;
            return null;
        });

        var rows = Assert.Single(Build().Sections).Rows;

        Assert.Empty(received);
        _registry.ClearTypeDrawer(typeof(Mode));

        Assert.Null(rows.Single(row => row.Entry == labelled).CreateTypeDrawer());
        Assert.Single(received);
        Assert.Equal("Speed", received[labelled]);

        Assert.Null(rows.Single(row => row.Entry == unlabelled).CreateTypeDrawer());
        Assert.Null(received[unlabelled]);
    }

    [Fact]
    public void ClearingDrawers_FallsBackDownThePrecedenceChain()
    {
        var value = _config.Bind("General", "Value", 1);
        _registry.SetTypeDrawer(typeof(int), (_, _) => new StubDrawer());
        _registry.SetEntryDrawer(Guid, value.Definition, (_, _, _) => { });

        _registry.ClearEntryDrawer(Guid, value.Definition);
        Assert.Equal(ModSettingsRowDrawerKind.Type, Assert.Single(Assert.Single(Build().Sections).Rows).DrawerKind);

        _registry.ClearTypeDrawer(typeof(int));
        Assert.Equal(ModSettingsRowDrawerKind.Default, Assert.Single(Assert.Single(Build().Sections).Rows).DrawerKind);
    }

    [Fact]
    public void SetTypeDrawer_ReportsReplacement()
    {
        Assert.False(_registry.SetTypeDrawer(typeof(int), (_, _) => null));
        Assert.True(_registry.SetTypeDrawer(typeof(int), (_, _) => null));
    }
}
