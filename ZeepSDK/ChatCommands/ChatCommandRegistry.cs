using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeepSDK.ChatCommands;

/// <summary>
/// Stores the registered local and remote chat commands.
/// Use <see cref="ChatCommandApi"/> to register or unregister commands.
/// </summary>
public static class ChatCommandRegistry
{
    private static readonly List<ILocalChatCommand> localChatCommands = new();
    private static readonly List<IRemoteChatCommand> remoteChatCommands = new();
    private static IReadOnlyList<ILocalChatCommand> localSnapshot = Array.Empty<ILocalChatCommand>();
    private static IReadOnlyList<IRemoteChatCommand> remoteSnapshot = Array.Empty<IRemoteChatCommand>();
    private static readonly Dictionary<IChatCommand, List<ChatCommandRegistration>> registrations = new();

    /// <summary>
    /// All registered local chat commands, including alias entries.
    /// </summary>
    public static IReadOnlyList<ILocalChatCommand> LocalChatCommands => localSnapshot;

    /// <summary>
    /// All registered remote chat commands.
    /// </summary>
    public static IReadOnlyList<IRemoteChatCommand> RemoteChatCommands => remoteSnapshot;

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
        => localSnapshot.Where(command => command is not ILocalChatCommandAlias);

    /// <summary>
    /// Returns all alias entries registered for the given primary command.
    /// </summary>
    /// <param name="command">The primary command to get aliases for.</param>
    public static IEnumerable<ILocalChatCommandAlias> GetAliasesFor(ILocalChatCommand command)
        => localSnapshot
            .OfType<ILocalChatCommandAlias>()
            .Where(alias => alias.Target == command);

    /// <summary>
    /// Adds a local chat command to the registry.
    /// </summary>
    /// <param name="chatCommand">The command to register.</param>
    /// <returns>A registration whose disposal unregisters the command.</returns>
    internal static IChatCommandRegistration RegisterLocalChatCommand(ILocalChatCommand chatCommand)
    {
        ValidateCommand(chatCommand);
        EnsureNoLocalConflict(chatCommand.Prefix, chatCommand.Command);
        localChatCommands.Add(chatCommand);
        return Track(chatCommand);
    }

    /// <summary>
    /// Adds a remote chat command to the registry.
    /// </summary>
    /// <param name="chatCommand">The command to register.</param>
    /// <returns>A registration whose disposal unregisters the command.</returns>
    internal static IChatCommandRegistration RegisterRemoteChatCommand(IRemoteChatCommand chatCommand)
    {
        ValidateCommand(chatCommand);
        EnsureNoRemoteConflict(chatCommand.Prefix, chatCommand.Command);
        remoteChatCommands.Add(chatCommand);
        return Track(chatCommand);
    }

    /// <summary>
    /// Adds a mixed chat command to both the local and remote registries.
    /// </summary>
    /// <param name="chatCommand">The command to register.</param>
    /// <returns>A registration whose disposal unregisters both halves of the command.</returns>
    internal static IChatCommandRegistration RegisterMixedChatCommand(IMixedChatCommand chatCommand)
    {
        ValidateCommand(chatCommand);
        EnsureNoLocalConflict(chatCommand.Prefix, chatCommand.Command);
        EnsureNoRemoteConflict(chatCommand.Prefix, chatCommand.Command);
        localChatCommands.Add(chatCommand);
        remoteChatCommands.Add(chatCommand);
        return Track(chatCommand);
    }

    /// <summary>
    /// Removes a command from every scope it is registered in, together with its aliases,
    /// and revokes its outstanding registrations. Does nothing for unknown or null commands.
    /// </summary>
    /// <param name="chatCommand">The command to unregister.</param>
    internal static void Unregister(IChatCommand chatCommand)
    {
        if (chatCommand == null)
            return;

        bool changed = chatCommand is ILocalChatCommand local && localChatCommands.Remove(local);
        changed |= chatCommand is IRemoteChatCommand remote && remoteChatCommands.Remove(remote);
        changed |= localChatCommands.RemoveAll(entry =>
            entry is ILocalChatCommandAlias alias && alias.Target == chatCommand) > 0;

        if (registrations.TryGetValue(chatCommand, out List<ChatCommandRegistration> handles))
        {
            registrations.Remove(chatCommand);
            foreach (ChatCommandRegistration handle in handles)
                handle.Revoke();
        }

        if (changed)
            RefreshSnapshots();
    }

    internal static bool TryFindPrimaryLocalCommand(string prefix, string command, out ILocalChatCommand target)
    {
        target = GetPrimaryLocalChatCommands().FirstOrDefault(entry => HasName(entry, prefix, command));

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

        if (!ChatCommandRouter.IsValidAlias(alias))
        {
            error = "Alias must be 1-64 characters without whitespace or control characters.";
            return false;
        }

        if (target is ILocalChatCommandAlias)
        {
            error = "Cannot register an alias for another alias.";
            return false;
        }

        if (!localChatCommands.Contains(target))
        {
            error = "Target command is not registered.";
            return false;
        }

        if (string.Equals(target.Command, alias, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Alias '{alias}' is the same as the primary command keyword.";
            return false;
        }

        if (HasConflictingKeyword(target.Prefix, alias))
        {
            error = $"Alias '{target.Prefix}{alias}' conflicts with an existing command or alias.";
            return false;
        }

        localChatCommands.Add(new LocalChatCommandAlias(target, alias));
        RefreshSnapshots();
        error = null;
        return true;
    }

    internal static bool UnregisterAlias(ILocalChatCommand target, string alias)
    {
        for (var i = localChatCommands.Count - 1; i >= 0; i--)
        {
            if (localChatCommands[i] is ILocalChatCommandAlias entry &&
                entry.Target == target &&
                string.Equals(entry.Command, alias, StringComparison.OrdinalIgnoreCase))
            {
                localChatCommands.RemoveAt(i);
                RefreshSnapshots();
                return true;
            }
        }

        return false;
    }

    private static bool HasConflictingKeyword(string prefix, string keyword)
        => localChatCommands.Any(entry => HasName(entry, prefix, keyword));

    private static bool HasName(IChatCommand entry, string prefix, string command)
        => string.Equals(entry.Prefix, prefix, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(entry.Command, command, StringComparison.OrdinalIgnoreCase);

    private static void ValidateCommand(IChatCommand command)
    {
        if (command == null)
            throw new ArgumentNullException(nameof(command));

        string commandIdentity = DescribeCommand(command);
        if (!ChatCommandRouter.IsValidPrefix(command.Prefix))
            throw new ArgumentException(
                $"Cannot register {commandIdentity}: prefix must be empty or 1-16 non-whitespace characters.",
                nameof(command));
        if (!ChatCommandRouter.IsValidCommandText(command.Command))
            throw new ArgumentException(
                $"Cannot register {commandIdentity}: command text must be empty or 1-64 characters, may contain internal spaces, and cannot contain edge whitespace or control characters.",
                nameof(command));
        if (!ChatCommandRouter.IsValidTrigger(command.Prefix, command.Command))
            throw new ArgumentException(
                $"Cannot register {commandIdentity}: prefix and command text cannot both be empty.",
                nameof(command));
        if (command.Description == null)
            throw new ArgumentException(
                $"Cannot register {commandIdentity}: description cannot be null.",
                nameof(command));
        if (command.Description.Length > 512)
            throw new ArgumentException(
                $"Cannot register {commandIdentity}: description cannot exceed 512 characters.",
                nameof(command));
    }

    private static string DescribeCommand(IChatCommand command)
        => $"command type '{command.GetType().FullName}' " +
           $"(prefix='{EscapeForLog(command.Prefix)}', command='{EscapeForLog(command.Command)}')";

    private static string EscapeForLog(string value)
    {
        if (value == null)
            return "<null>";

        const int maximumLength = 80;
        string escaped = value
            .Replace("\\", "\\\\")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t");

        return escaped.Length <= maximumLength
            ? escaped
            : escaped[..maximumLength] + "...";
    }

    private static void EnsureNoLocalConflict(string prefix, string keyword)
    {
        if (HasConflictingKeyword(prefix, keyword))
            throw new InvalidOperationException($"Local command '{prefix}{keyword}' is already registered.");
    }

    private static void EnsureNoRemoteConflict(string prefix, string keyword)
    {
        if (remoteChatCommands.Any(entry => HasName(entry, prefix, keyword)))
            throw new InvalidOperationException($"Remote command '{prefix}{keyword}' is already registered.");
    }

    private static IChatCommandRegistration Track(IChatCommand chatCommand)
    {
        RefreshSnapshots();

        ChatCommandRegistration registration = new(chatCommand);
        if (!registrations.TryGetValue(chatCommand, out List<ChatCommandRegistration> handles))
            registrations[chatCommand] = handles = new List<ChatCommandRegistration>();
        handles.Add(registration);
        return registration;
    }

    private static void RefreshSnapshots()
    {
        localSnapshot = new ReadOnlyCollection<ILocalChatCommand>(localChatCommands.ToArray());
        remoteSnapshot = new ReadOnlyCollection<IRemoteChatCommand>(remoteChatCommands.ToArray());
    }
}
