using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;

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
    // Keyed by instance identity: plugin-defined Equals/GetHashCode must not merge or break registration handles.
    private static readonly Dictionary<IChatCommand, List<ChatCommandRegistration>> registrations =
        new(ReferenceComparer.Instance);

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
    /// The scopes in which <see cref="Unregister"/> may fall back to an entry that is equal to, but not the same
    /// instance as, the command being unregistered.
    /// </summary>
    [Flags]
    internal enum EqualityFallback
    {
        /// <summary>Only the exact instance is removed. Used by registration handles.</summary>
        None = 0,

        /// <summary>Legacy <c>UnregisterLocalChatCommand</c>: equal entries in the local scope.</summary>
        Local = 1,

        /// <summary>Legacy <c>UnregisterRemoteChatCommand</c>: equal entries in the remote scope.</summary>
        Remote = 2,

        /// <summary>Legacy <c>UnregisterMixedChatCommand</c>: equal entries in both scopes.</summary>
        Both = Local | Remote,
    }

    /// <summary>
    /// Removes a command from every scope it is registered in, together with its aliases,
    /// and revokes the registrations of every removed entry. Does nothing for unknown or null commands.
    /// </summary>
    /// <param name="chatCommand">The command to unregister.</param>
    /// <param name="fallback">
    /// The scopes in which an equal entry is removed when the exact instance is not registered there, as
    /// <see cref="List{T}.Remove"/> did for the legacy <c>Unregister*</c> methods. Handles pass
    /// <see cref="EqualityFallback.None"/>.
    /// </param>
    internal static void Unregister(IChatCommand chatCommand, EqualityFallback fallback = EqualityFallback.None)
    {
        if (chatCommand == null)
            return;

        // Resolve everything before changing anything, so plugin code that throws (Equals, alias Target getters)
        // cannot leave a half-removed command behind a stale snapshot.
        int localIndex = chatCommand is ILocalChatCommand local
            ? IndexOfCommand(localChatCommands, local, (fallback & EqualityFallback.Local) != 0)
            : -1;
        int remoteIndex = chatCommand is IRemoteChatCommand remote
            ? IndexOfCommand(remoteChatCommands, remote, (fallback & EqualityFallback.Remote) != 0)
            : -1;
        // An entry matched by equality is removed from every scope it is registered in (both halves of a mixed
        // command), but only by its exact instance: the fallback never reaches into the scope the caller didn't name.
        if (remoteIndex < 0 && localIndex >= 0 && localChatCommands[localIndex] is IRemoteChatCommand localMatch)
            remoteIndex = remoteChatCommands.FindIndex(entry => ReferenceEquals(entry, localMatch));
        if (localIndex < 0 && remoteIndex >= 0 && remoteChatCommands[remoteIndex] is ILocalChatCommand remoteMatch)
            localIndex = localChatCommands.FindIndex(entry => ReferenceEquals(entry, remoteMatch));

        IChatCommand removedLocal = localIndex >= 0 ? localChatCommands[localIndex] : null;
        IChatCommand removedRemote = remoteIndex >= 0 ? remoteChatCommands[remoteIndex] : null;

        // Only commands with a local entry can have aliases; remote-only removal never inspects them.
        SortedSet<int> localIndices = chatCommand is ILocalChatCommand || removedLocal != null
            ? FindAliasIndices(chatCommand, removedLocal)
            : new SortedSet<int>();
        if (localIndex >= 0)
            localIndices.Add(localIndex);

        List<IChatCommand> removed = new();
        foreach (int index in localIndices.Reverse())
        {
            removed.Add(localChatCommands[index]);
            localChatCommands.RemoveAt(index);
        }

        if (remoteIndex >= 0)
        {
            removed.Add(removedRemote);
            remoteChatCommands.RemoveAt(remoteIndex);
        }

        if (removed.Count > 0)
            RefreshSnapshots();

        foreach (IChatCommand entry in removed)
            Revoke(entry);
    }

    /// <summary>
    /// Finds the registered entry for <paramref name="command"/>: the same instance if it is registered, otherwise,
    /// when <paramref name="equalityFallback"/> is set, the first entry equal to it.
    /// </summary>
    private static int IndexOfCommand<TCommand>(List<TCommand> commands, TCommand command, bool equalityFallback)
        where TCommand : class
    {
        int index = commands.FindIndex(entry => ReferenceEquals(entry, command));
        return index >= 0 || !equalityFallback ? index : commands.IndexOf(command);
    }

    /// <summary>
    /// Finds the alias entries that target <paramref name="command"/> or <paramref name="registered"/>.
    /// An alias whose <see cref="ILocalChatCommandAlias.Target"/> throws is treated as unrelated.
    /// </summary>
    private static SortedSet<int> FindAliasIndices(IChatCommand command, IChatCommand registered)
    {
        SortedSet<int> indices = new();
        for (int i = 0; i < localChatCommands.Count; i++)
        {
            if (localChatCommands[i] is not ILocalChatCommandAlias alias)
                continue;

            ILocalChatCommand target;
            try
            {
                target = alias.Target;
            }
            catch (Exception)
            {
                continue;
            }

            if (ReferenceEquals(target, command) || (registered != null && ReferenceEquals(target, registered)))
                indices.Add(i);
        }

        return indices;
    }

    private static void Revoke(IChatCommand chatCommand)
    {
        if (chatCommand == null || !registrations.TryGetValue(chatCommand, out List<ChatCommandRegistration> handles))
            return;

        registrations.Remove(chatCommand);
        foreach (ChatCommandRegistration handle in handles)
            handle.Revoke();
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
                Revoke(entry);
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

    private sealed class ReferenceComparer : IEqualityComparer<IChatCommand>
    {
        public static readonly ReferenceComparer Instance = new();

        public bool Equals(IChatCommand x, IChatCommand y) => ReferenceEquals(x, y);

        public int GetHashCode(IChatCommand obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
