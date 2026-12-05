using System;
using BepInEx.Logging;
using UnityEngine;
using ZeepkistClient;
using ZeepSDK.Chat;
using ZeepSDK.Utilities;

namespace ZeepSDK.ChatCommands;

internal class RemoteChatMessageHandler : MonoBehaviourWithLogging, IDisposable
{
    private static readonly ManualLogSource logger = LoggerFactory.GetLogger<RemoteChatMessageHandler>();
    private readonly RemoteCommandRateLimiter rateLimiter = new();
    private bool disposed;

    private void Start()
    {
        ChatApi.ChatMessageReceived += OnChatMessageReceived;
    }

    private void OnDestroy() => Dispose();

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        ChatApi.ChatMessageReceived -= OnChatMessageReceived;
    }

    private void OnChatMessageReceived(ulong playerId, string username, string message)
    {
        try
        {
            if (!ZeepkistNetwork.IsMasterClient)
                return;

            if (string.IsNullOrEmpty(message))
            {
                Logger.LogWarning("Received chat message with empty message");
                return;
            }

            if (ZeepkistNetwork.LocalPlayer.SteamID == playerId)
                return;

            if (!ChatCommandRegistry.TryResolveRemote(message, out IRemoteChatCommand command, out string arguments))
                return;

            if (!rateLimiter.TryConsume(playerId, Time.realtimeSinceStartup))
                return;

            ProcessRemoteChatCommand(command, playerId, arguments);
        }
        catch (Exception e)
        {
            logger.LogError($"Unhandled exception in {nameof(OnChatMessageReceived)}: " + e);
        }
    }

    private static void ProcessRemoteChatCommand(IRemoteChatCommand remoteChatCommand, ulong playerId, string arguments)
    {
        try
        {
            remoteChatCommand.Handle(playerId, arguments);
        }
        catch (Exception e)
        {
            ManualLogSource manualLogSource = LoggerFactory.GetLogger(remoteChatCommand);
            manualLogSource.LogError($"Unhandled exception in {remoteChatCommand.GetType().Name}: " + e);
        }
    }
}
