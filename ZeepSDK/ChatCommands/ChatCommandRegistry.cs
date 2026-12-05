using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeepSDK.ChatCommands;

/// <summary>
/// Stores the registered local and remote chat commands.
/// Use <see cref="ChatCommandApi"/> to register or unregister commands.
/// </summary>
public static class ChatCommandRegistry
{
    private static readonly ChatCommandTable<ILocalChatCommand> localTable = new("Local");
    private static readonly ChatCommandTable<IRemoteChatCommand> remoteTable = new("Remote");

    /// <summary>
    /// All registered local chat commands, including alias entries.
    /// </summary>
    public static IReadOnlyList<ILocalChatCommand> LocalChatCommands => localTable.Commands;

    /// <summary>
    /// All registered remote chat commands.
    /// </summary>
    public static IReadOnlyList<IRemoteChatCommand> RemoteChatCommands => remoteTable.Commands;

    /// <summary>
    /// Returns whether the given command is an alias entry.
    /// </summary>
    /// <param name="command">The command to check.</param>
    public static bool IsAlias(ILocalChatCommand command) => command is ILocalChatCommandAlias;

    /// <summary>
    /// Returns the primary command for the given entry, or the entry itself when it is not an alias.
    /// </summary>
    /// <param name="command">The command to resolve.</param>
    public static ILocalChatCommand ResolvePrimaryCommand(ILocalChatCommand command)
        => command is ILocalChatCommandAlias alias ? alias.Target : command;

    /// <summary>
    /// Returns all primary local chat commands, excluding alias entries.
    /// </summary>
    public static IEnumerable<ILocalChatCommand> GetPrimaryLocalChatCommands()
        => localTable.Commands.Where(command => command is not ILocalChatCommandAlias);

    /// <summary>
    /// Returns all alias entries registered for the given primary command.
    /// </summary>
    /// <param name="command">The primary command to get aliases for.</param>
    public static IEnumerable<ILocalChatCommandAlias> GetAliasesFor(ILocalChatCommand command)
        => localTable.Commands
            .OfType<ILocalChatCommandAlias>()
            .Where(alias => alias.Target == command);

    /// <summary>
    /// Adds a local chat command to the registry.
    /// </summary>
    /// <param name="chatCommand">The command to register.</param>
    internal static void RegisterLocalChatCommand(ILocalChatCommand chatCommand)
    {
        localTable.Add(chatCommand);
    }

    /// <summary>
    /// Adds a remote chat command to the registry.
    /// </summary>
    /// <param name="chatCommand">The command to register.</param>
    internal static void RegisterRemoteChatCommand(IRemoteChatCommand chatCommand)
    {
        remoteTable.Add(chatCommand);
    }

    /// <summary>
    /// Adds a mixed chat command to both the local and remote registries.
    /// </summary>
    /// <param name="chatCommand">The command to register.</param>
    internal static void RegisterMixedChatCommand(IMixedChatCommand chatCommand)
    {
        localTable.EnsureCanAdd(chatCommand);
        remoteTable.EnsureCanAdd(chatCommand);
        localTable.Add(chatCommand);
        remoteTable.Add(chatCommand);
    }

    /// <summary>
    /// Removes a local chat command from the registry.
    /// </summary>
    /// <param name="chatCommand">The command to unregister.</param>
    internal static void UnregisterLocalChatCommand(ILocalChatCommand chatCommand)
    {
        localTable.Remove(chatCommand);
    }

    /// <summary>
    /// Removes a remote chat command from the registry.
    /// </summary>
    /// <param name="chatCommand">The command to unregister.</param>
    internal static void UnregisterRemoteChatCommand(IRemoteChatCommand chatCommand)
    {
        remoteTable.Remove(chatCommand);
    }

    /// <summary>
    /// Removes a mixed chat command from both the local and remote registries.
    /// </summary>
    /// <param name="chatCommand">The command to unregister.</param>
    internal static void UnregisterMixedChatCommand(IMixedChatCommand chatCommand)
    {
        localTable.Remove(chatCommand);
        remoteTable.Remove(chatCommand);
    }

    internal static bool TryFindPrimaryLocalCommand(string prefix, string command, out ILocalChatCommand target)
    {
        target = GetPrimaryLocalChatCommands()
            .FirstOrDefault(entry =>
                string.Equals(entry.Prefix, prefix, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.Command, command, StringComparison.OrdinalIgnoreCase));

        return target != null;
    }

    internal static bool TryRegisterAlias(ILocalChatCommand target, string alias, out string error)
    {
        if (target == null)
        {
            error = "Target command cannot be null.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(alias))
        {
            error = "Alias cannot be null or whitespace.";
            return false;
        }

        if (!IsValidKeyword(alias))
        {
            error = "Alias must be 1-64 non-whitespace characters.";
            return false;
        }

        if (target is ILocalChatCommandAlias)
        {
            error = "Cannot register an alias for another alias.";
            return false;
        }

        if (!localTable.Commands.Contains(target))
        {
            error = "Target command is not registered.";
            return false;
        }

        if (string.Equals(target.Command, alias, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Alias '{alias}' is the same as the primary command keyword.";
            return false;
        }

        if (localTable.Claims(target.Prefix, alias))
        {
            error = $"Alias '{target.Prefix}{alias}' conflicts with an existing command or alias.";
            return false;
        }

        localTable.Add(new LocalChatCommandAlias(target, alias));
        error = null;
        return true;
    }

    internal static void UnregisterAliasesFor(ILocalChatCommand target)
        => localTable.RemoveAll(entry => entry is ILocalChatCommandAlias alias && alias.Target == target);

    internal static bool UnregisterAlias(ILocalChatCommand target, string alias)
    {
        ILocalChatCommandAlias entry = localTable.Commands
            .OfType<ILocalChatCommandAlias>()
            .FirstOrDefault(candidate =>
                candidate.Target == target &&
                string.Equals(candidate.Command, alias, StringComparison.OrdinalIgnoreCase));

        return entry != null && localTable.Remove(entry);
    }

    internal static bool TryResolveLocal(string message, out ILocalChatCommand command, out string arguments)
        => localTable.TryResolve(message, out command, out arguments);

    internal static bool TryResolveRemote(string message, out IRemoteChatCommand command, out string arguments)
        => remoteTable.TryResolve(message, out command, out arguments);

    private static bool IsValidKeyword(string keyword)
        => !string.IsNullOrWhiteSpace(keyword) && keyword.Length <= 64 && !keyword.Any(char.IsWhiteSpace);
}
