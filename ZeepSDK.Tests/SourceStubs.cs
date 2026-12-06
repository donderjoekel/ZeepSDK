namespace BepInEx.Logging
{
    internal sealed class ManualLogSource
    {
        public void LogWarning(object value)
        {
        }

        public void LogError(object value)
        {
        }
    }
}

namespace ZeepSDK.Utilities
{
    using BepInEx.Logging;

    internal static class LoggerFactory
    {
        public static ManualLogSource GetLogger(System.Type type)
        {
            return new ManualLogSource();
        }

        public static ManualLogSource GetLogger<T>()
        {
            return GetLogger(typeof(T));
        }
    }
}

namespace BepInEx.Configuration
{
    public sealed class ConfigDefinition : System.IEquatable<ConfigDefinition>
    {
        public ConfigDefinition(string section, string key)
        {
            Section = section;
            Key = key;
        }

        public string Section { get; }

        public string Key { get; }

        public bool Equals(ConfigDefinition other)
            => other != null && string.Equals(Section, other.Section) && string.Equals(Key, other.Key);

        public override bool Equals(object obj) => Equals(obj as ConfigDefinition);

        public override int GetHashCode() => System.HashCode.Combine(Section, Key);
    }

    public sealed class ConfigDescription
    {
        public ConfigDescription(string description) => Description = description ?? string.Empty;

        public string Description { get; }
    }

    public abstract class ConfigEntryBase
    {
        protected ConfigEntryBase(ConfigDefinition definition, System.Type settingType, ConfigDescription description)
        {
            Definition = definition;
            SettingType = settingType;
            Description = description;
        }

        public ConfigDefinition Definition { get; }

        public ConfigDescription Description { get; }

        public System.Type SettingType { get; }
    }

    public sealed class ConfigEntry<T> : ConfigEntryBase
    {
        public ConfigEntry(string section, string key, string description = "")
            : base(new ConfigDefinition(section, key), typeof(T), new ConfigDescription(description))
        {
        }

        public T Value { get; set; }
    }
}

namespace Imui.Core
{
    public sealed class ImGui
    {
    }
}

namespace UnityEngine
{
    public enum KeyCode
    {
        None
    }
}

namespace JetBrains.Annotations
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    internal sealed class PublicAPIAttribute : System.Attribute
    {
    }
}
