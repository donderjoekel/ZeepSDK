using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings.Drawers;

namespace ZeepSDK.Settings;

/// <summary>
/// Drawer factories keyed by config entry setting type. Shared by every <see cref="ModSettingsProfile"/>.
/// </summary>
internal sealed class ModSettingsTypeDrawers
{
    private readonly Dictionary<Type, Func<ConfigEntryBase, string, IZeepSettingsDrawer>> _factories = new();

    /// <summary>
    /// Registers a factory for the given setting type, replacing any existing one.
    /// </summary>
    /// <returns><see langword="true"/> when an existing factory was replaced.</returns>
    public bool Register(Type settingType, Func<ConfigEntryBase, string, IZeepSettingsDrawer> factory)
    {
        if (settingType == null)
            throw new ArgumentNullException(nameof(settingType));
        if (factory == null)
            throw new ArgumentNullException(nameof(factory));

        bool replaced = _factories.ContainsKey(settingType);
        _factories[settingType] = factory;
        return replaced;
    }

    public void Clear(Type settingType)
    {
        if (settingType == null)
            throw new ArgumentNullException(nameof(settingType));

        _factories.Remove(settingType);
    }

    public bool TryGetFactory(Type settingType, out Func<ConfigEntryBase, string, IZeepSettingsDrawer> factory)
    {
        if (settingType == null)
        {
            factory = null;
            return false;
        }

        return _factories.TryGetValue(settingType, out factory);
    }
}
