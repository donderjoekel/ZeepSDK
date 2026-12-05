using System;
using BepInEx.Logging;
using HarmonyLib;
using JetBrains.Annotations;
using ZeepSDK.Utilities;

namespace ZeepSDK.ChatCommands.Patches;

[HarmonyPatch(typeof(OnlineChatUI), nameof(OnlineChatUI.SendChatMessage))]
internal class OnlineChatUI_SendChatMessage
{
    private static readonly ManualLogSource logger = LoggerFactory.GetLogger(typeof(OnlineChatUI_SendChatMessage));

    [UsedImplicitly]
    private static bool Prefix(string message)
    {
        try
        {
            if (!ChatCommandRegistry.TryResolveLocal(message, out ILocalChatCommand command, out string arguments))
                return true;

            ProcessLocalChatCommand(command, arguments);
            return false;
        }
        catch (Exception e)
        {
            logger.LogError($"Unhandled exception in {nameof(Prefix)}: " + e);
            return true;
        }
    }

    private static void ProcessLocalChatCommand(ILocalChatCommand localChatCommand, string arguments)
    {
        try
        {
            localChatCommand.Handle(arguments);
        }
        catch (Exception e)
        {
            ManualLogSource manualLogSource = LoggerFactory.GetLogger(localChatCommand);
            manualLogSource.LogError($"Unhandled exception in {localChatCommand.GetType().Name}: " + e);
        }
    }
}
