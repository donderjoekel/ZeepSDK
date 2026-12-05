namespace ZeepSDK.Utilities
{
    using BepInEx.Logging;

    internal static class LoggerFactory
    {
        public static ManualLogSource GetLogger(System.Type type)
        {
            return new ManualLogSource(type.Name);
        }

        public static ManualLogSource GetLogger<T>()
        {
            return GetLogger(typeof(T));
        }
    }
}

namespace JetBrains.Annotations
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    internal sealed class PublicAPIAttribute : System.Attribute
    {
    }
}

// Imui-free stand-ins for the settings types whose real signatures take ImGui.
// The settings layout module only stores and hands these on; it never draws.
namespace ZeepSDK.Settings.Drawers
{
    public interface IZeepSettingsDrawer
    {
    }
}

namespace ZeepSDK.Settings
{
    using BepInEx.Configuration;
    using ZeepSDK.Settings.Drawers;

    public delegate void ModSettingsConfigEntryDrawDelegate(object gui, object context, object entryContext);

    public delegate IZeepSettingsDrawer ModSettingsConfigEntryTypeDrawerFactory(ConfigEntryBase entry, string label);
}
