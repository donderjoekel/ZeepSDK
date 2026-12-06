using System;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using JetBrains.Annotations;
using ZeepkistClient;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.UI;
using ZeepSDK.Utilities;

namespace ZeepSDK.Settings;

/// <summary>
/// Provides APIs for managing the mod settings window.
/// </summary>
[PublicAPI]
public static class SettingsApi
{
    private static readonly ManualLogSource Logger = LoggerFactory.GetLogger(typeof(SettingsApi));

    /// <summary>
    /// Invoked whenever the mod settings window opens.
    /// </summary>
    public static event ModSettingsWindowOpenedDelegate ModSettingsWindowOpened;

    /// <summary>
    /// Invoked whenever the mod settings window closes.
    /// </summary>
    public static event ModSettingsWindowClosedDelegate ModSettingsWindowClosed;

    private static ZeepSettingsDrawer _zeepSettingsDrawer;

    internal static void Initialize()
    {
        Shutdown();
        ZeepkistNetwork.LobbyGameStateChanged += CloseModSettings;
        _zeepSettingsDrawer = new ZeepSettingsDrawer();
        UIApi.AddZeepGUIDrawer(_zeepSettingsDrawer);
    }

    internal static void Shutdown()
    {
        ZeepkistNetwork.LobbyGameStateChanged -= CloseModSettings;
        if (_zeepSettingsDrawer != null)
            UIApi.RemoveZeepGUIDrawer(_zeepSettingsDrawer);
        _zeepSettingsDrawer = null;
    }

    /// <summary>
    /// Opens the mod settings window if it isn't already open.
    /// </summary>
    public static void OpenModSettings()
    {
        _zeepSettingsDrawer.Open();
        DispatchWindowOpened();
    }

    /// <summary>
    /// Closes the mod settings window if it is already open.
    /// </summary>
    public static void CloseModSettings()
    {
        _zeepSettingsDrawer.Close();
        DispatchWindowClosed();
    }

    /// <summary>
    /// Registers a custom settings drawer provider for the given mod.
    /// When the mod is selected in the settings window, the provider is invoked to build the drawer list.
    /// Use <see cref="ModSettingsDrawerBuildContext.CreateDefaultDrawers"/> to compose with or replace the default layout.
    /// If the provider throws, the default layout is shown instead.
    /// </summary>
    /// <param name="plugin">The mod plugin instance to register the provider for.</param>
    /// <param name="provider">The callback that builds the drawer list for this mod. Null restores the default layout.</param>
    public static void RegisterModSettingsDrawers(BaseUnityPlugin plugin, ModSettingsDrawersDelegate provider)
        => RegisterModSettingsDrawers(GetGuid(plugin), provider);

    /// <summary>
    /// Registers a custom settings drawer provider for the given mod GUID.
    /// If the provider throws, the default layout is shown instead.
    /// </summary>
    /// <param name="pluginGuid">The BepInEx GUID of the mod to register the provider for.</param>
    /// <param name="provider">The callback that builds the drawer list for this mod. Null restores the default layout.</param>
    public static void RegisterModSettingsDrawers(string pluginGuid, ModSettingsDrawersDelegate provider)
    {
        GetProfile(pluginGuid).SetDrawersProvider(provider == null
            ? null
            : build => provider(new ModSettingsDrawerBuildContext(ModSettingsProfiles.FindPlugin(pluginGuid), build)));
    }

    /// <summary>
    /// Configures a tabbed layout for the given mod's default settings panel.
    /// Sections and entries assigned to tabs are shown in those tabs; everything else renders flat below the tab bar.
    /// </summary>
    /// <remarks>
    /// <paramref name="configure"/> is stored and runs when the mod's settings are first shown, and again only when
    /// the mod's config entries have changed since, so it may be called from <c>Awake</c> and may reference sections
    /// and entries that are bound later.
    /// If it throws, the previous working tab layout (or none) is shown and it is retried the next time.
    /// </remarks>
    /// <param name="plugin">The mod plugin instance to configure tabs for.</param>
    /// <param name="configure">Builds the tab layout.</param>
    public static void ConfigureModSettingsTabs(BaseUnityPlugin plugin, Action<ModSettingsTabsBuilder> configure)
    {
        if (plugin == null)
            throw new ArgumentNullException(nameof(plugin));

        if (configure == null)
            throw new ArgumentNullException(nameof(configure));

        GetProfile(GetGuid(plugin)).ConfigureTabs(configure);
    }

    /// <summary>
    /// Configures a tabbed layout for the given mod's default settings panel.
    /// </summary>
    /// <remarks>
    /// <paramref name="configure"/> is stored and runs when the mod's settings are first shown, and again only when
    /// the mod's config entries have changed since, so it may be called from <c>Awake</c> and may reference sections
    /// and entries that are bound later.
    /// If it throws, the previous working tab layout (or none) is shown and it is retried the next time.
    /// </remarks>
    /// <param name="pluginGuid">The BepInEx GUID of the mod to configure tabs for.</param>
    /// <param name="configure">Builds the tab layout.</param>
    public static void ConfigureModSettingsTabs(string pluginGuid, Action<ModSettingsTabsBuilder> configure)
    {
        if (configure == null)
            throw new ArgumentNullException(nameof(configure));

        if (pluginGuid == null || !Chainloader.PluginInfos.ContainsKey(pluginGuid))
        {
            Logger.LogWarning(
                $"Cannot configure mod settings tabs for unknown plugin GUID '{pluginGuid}'.");
            return;
        }

        GetProfile(pluginGuid).ConfigureTabs(configure);
    }

    /// <summary>
    /// Removes tab configuration for the given mod, restoring the default flat section layout.
    /// </summary>
    /// <param name="plugin">The mod plugin instance to clear tab configuration for.</param>
    public static void ClearModSettingsTabs(BaseUnityPlugin plugin)
        => ClearModSettingsTabs(GetGuid(plugin));

    /// <summary>
    /// Removes tab configuration for the given mod, restoring the default flat section layout.
    /// </summary>
    /// <param name="pluginGuid">The BepInEx GUID of the mod to clear tab configuration for.</param>
    public static void ClearModSettingsTabs(string pluginGuid)
        => GetProfile(pluginGuid).ClearTabs();

    /// <summary>
    /// Sets a custom display label for a config entry when using the default settings layout.
    /// Entries that do not belong to the plugin are skipped with a warning.
    /// </summary>
    /// <param name="plugin">The mod plugin instance that owns the config entry.</param>
    /// <param name="entry">The config entry to label.</param>
    /// <param name="label">The label to display in the settings panel.</param>
    public static void SetConfigEntryLabel(BaseUnityPlugin plugin, ConfigEntryBase entry, string label)
        => GetProfile(GetGuid(plugin)).SetLabel(entry, label, ModSettingsProfiles.GetConfigEntries(plugin));

    /// <summary>
    /// Sets a custom display label for a config entry when using the default settings layout.
    /// Entries that do not belong to the plugin are skipped with a warning.
    /// </summary>
    /// <param name="pluginGuid">The BepInEx GUID of the mod that owns the config entry.</param>
    /// <param name="entry">The config entry to label.</param>
    /// <param name="label">The label to display in the settings panel.</param>
    public static void SetConfigEntryLabel(string pluginGuid, ConfigEntryBase entry, string label)
        => GetProfile(pluginGuid).SetLabel(entry, label, ModSettingsProfiles.GetConfigEntries(pluginGuid));

    /// <summary>
    /// Removes a custom display label for a config entry, restoring the default config key label.
    /// </summary>
    /// <param name="plugin">The mod plugin instance that owns the config entry.</param>
    /// <param name="entry">The config entry to clear the label for.</param>
    public static void ClearConfigEntryLabel(BaseUnityPlugin plugin, ConfigEntryBase entry)
        => GetProfile(GetGuid(plugin)).ClearLabel(entry, ModSettingsProfiles.GetConfigEntries(plugin));

    /// <summary>
    /// Removes a custom display label for a config entry, restoring the default config key label.
    /// </summary>
    /// <param name="pluginGuid">The BepInEx GUID of the mod that owns the config entry.</param>
    /// <param name="entry">The config entry to clear the label for.</param>
    public static void ClearConfigEntryLabel(string pluginGuid, ConfigEntryBase entry)
        => GetProfile(pluginGuid).ClearLabel(entry, ModSettingsProfiles.GetConfigEntries(pluginGuid));

    /// <summary>
    /// Sets a custom draw callback for a config entry when using the default settings layout.
    /// Entries that do not belong to the plugin are skipped with a warning.
    /// </summary>
    /// <param name="plugin">The mod plugin instance that owns the config entry.</param>
    /// <param name="entry">The config entry to draw.</param>
    /// <param name="drawer">The callback invoked to draw this config entry.</param>
    public static void SetConfigEntryDrawer(BaseUnityPlugin plugin, ConfigEntryBase entry, ModSettingsConfigEntryDrawDelegate drawer)
        => GetProfile(GetGuid(plugin)).SetEntryDrawer(entry, ToFactory(drawer), ModSettingsProfiles.GetConfigEntries(plugin));

    /// <summary>
    /// Sets a custom draw callback for a config entry when using the default settings layout.
    /// Entries that do not belong to the plugin are skipped with a warning.
    /// </summary>
    /// <param name="pluginGuid">The BepInEx GUID of the mod that owns the config entry.</param>
    /// <param name="entry">The config entry to draw.</param>
    /// <param name="drawer">The callback invoked to draw this config entry.</param>
    public static void SetConfigEntryDrawer(string pluginGuid, ConfigEntryBase entry, ModSettingsConfigEntryDrawDelegate drawer)
        => GetProfile(pluginGuid).SetEntryDrawer(entry, ToFactory(drawer), ModSettingsProfiles.GetConfigEntries(pluginGuid));

    /// <summary>
    /// Removes a custom draw callback for a config entry, restoring the default row renderer.
    /// </summary>
    /// <param name="plugin">The mod plugin instance that owns the config entry.</param>
    /// <param name="entry">The config entry to clear the drawer for.</param>
    public static void ClearConfigEntryDrawer(BaseUnityPlugin plugin, ConfigEntryBase entry)
        => GetProfile(GetGuid(plugin)).ClearEntryDrawer(entry, ModSettingsProfiles.GetConfigEntries(plugin));

    /// <summary>
    /// Removes a custom draw callback for a config entry, restoring the default row renderer.
    /// </summary>
    /// <param name="pluginGuid">The BepInEx GUID of the mod that owns the config entry.</param>
    /// <param name="entry">The config entry to clear the drawer for.</param>
    public static void ClearConfigEntryDrawer(string pluginGuid, ConfigEntryBase entry)
        => GetProfile(pluginGuid).ClearEntryDrawer(entry, ModSettingsProfiles.GetConfigEntries(pluginGuid));

    /// <summary>
    /// Registers a global drawer factory for config entries with the given setting type.
    /// Any plugin's config entry with a matching <see cref="ConfigEntryBase.SettingType"/> uses this drawer in the default layout.
    /// </summary>
    /// <typeparam name="T">The config entry value type.</typeparam>
    /// <param name="factory">Creates a drawer for each config entry of this type.</param>
    public static void RegisterConfigEntryTypeDrawer<T>(Func<ConfigEntry<T>, string, IZeepSettingsDrawer> factory)
    {
        if (factory == null)
            throw new ArgumentNullException(nameof(factory));

        RegisterConfigEntryTypeDrawer(typeof(T), (entry, label) => factory((ConfigEntry<T>)entry, label));
    }

    /// <summary>
    /// Registers a global drawer factory for config entries with the given setting type.
    /// </summary>
    /// <param name="settingType">The config entry value type.</param>
    /// <param name="factory">Creates a drawer for each config entry of this type.</param>
    public static void RegisterConfigEntryTypeDrawer(Type settingType, ModSettingsConfigEntryTypeDrawerFactory factory)
    {
        if (settingType == null)
            throw new ArgumentNullException(nameof(settingType));

        if (factory == null)
            throw new ArgumentNullException(nameof(factory));

        if (ModSettingsProfiles.TypeDrawers.Register(settingType, (entry, label) => factory(entry, label)))
        {
            Logger.LogWarning(
                $"Replacing an existing config entry type drawer for '{settingType.FullName}'.");
        }
    }

    /// <summary>
    /// Removes the global drawer factory for the given setting type.
    /// </summary>
    /// <typeparam name="T">The config entry value type.</typeparam>
    public static void ClearConfigEntryTypeDrawer<T>() => ClearConfigEntryTypeDrawer(typeof(T));

    /// <summary>
    /// Removes the global drawer factory for the given setting type.
    /// </summary>
    /// <param name="settingType">The config entry value type.</param>
    public static void ClearConfigEntryTypeDrawer(Type settingType)
    {
        if (settingType == null)
            throw new ArgumentNullException(nameof(settingType));

        ModSettingsProfiles.TypeDrawers.Clear(settingType);
    }

    internal static void DispatchWindowOpened()
    {
        ModSettingsWindowOpened?.Invoke();
    }

    internal static void DispatchWindowClosed()
    {
        ModSettingsWindowClosed?.Invoke();
    }

    private static string GetGuid(BaseUnityPlugin plugin)
    {
        if (plugin == null)
            throw new ArgumentNullException(nameof(plugin));

        return plugin.Info.Metadata.GUID;
    }

    private static ModSettingsProfile GetProfile(string pluginGuid)
    {
        if (pluginGuid == null)
            throw new ArgumentNullException(nameof(pluginGuid));

        return ModSettingsProfiles.Get(pluginGuid);
    }

    private static Func<ConfigEntryBase, string, IZeepSettingsDrawer> ToFactory(ModSettingsConfigEntryDrawDelegate drawer)
        => drawer == null ? null : (entry, label) => new ZeepSettingsCustomConfigEntryDrawer(entry, label, drawer);
}
