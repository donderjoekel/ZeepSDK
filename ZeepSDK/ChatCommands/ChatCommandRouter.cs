using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeepSDK.ChatCommands;

/// <summary>
/// Decides which registered chat command a chat message runs, and with which arguments.
/// </summary>
/// <remarks>
/// <para>
/// A command's <em>trigger</em> is its prefix followed by its command text. A message runs a command when,
/// after normalization, it starts with the trigger (ignoring case) and the trigger is followed by
/// whitespace or the end of the message. The arguments are the rest of the message, trimmed.
/// </para>
/// <para>
/// When several commands match, the one with the longest trigger wins; equal lengths go to the command
/// registered first. Local and remote messages follow the same rules, so the same text resolves to the same
/// command in both scopes (aliases are local-only).
/// </para>
/// <para>
/// The router also owns the trigger grammar the registry validates against, because matching relies on it:
/// prefixes never contain whitespace, and command text never starts or ends with it.
/// </para>
/// </remarks>
internal static class ChatCommandRouter
{
    /// <summary>
    /// Remote messages longer than this are never routed, to bound the work a remote player can cause.
    /// </summary>
    internal const int MaximumRemoteMessageLength = 1024;

    private const int MaximumPrefixLength = 16;
    private const int MaximumCommandTextLength = 64;

    /// <summary>
    /// Resolves a message typed by the local player. Aliases created by the SDK resolve to their primary command.
    /// A plugin's own <see cref="ILocalChatCommandAlias"/> entry is returned as is and handles the message itself,
    /// so its <see cref="ILocalChatCommandAlias.Target"/> getter is never read while routing.
    /// </summary>
    internal static bool TryRouteLocal(string message, out ILocalChatCommand command, out string arguments)
    {
        if (!TrySelect(Normalize(message), ChatCommandRegistry.LocalChatCommands, out command, out arguments))
            return false;

        if (command is LocalChatCommandAlias alias)
            command = alias.Target;
        return true;
    }

    /// <summary>
    /// Resolves a message received from another player.
    /// </summary>
    internal static bool TryRouteRemote(string message, out IRemoteChatCommand command, out string arguments)
    {
        if (message != null && message.Length > MaximumRemoteMessageLength)
        {
            command = null;
            arguments = null;
            return false;
        }

        return TrySelect(Normalize(message), ChatCommandRegistry.RemoteChatCommands, out command, out arguments);
    }

    /// <summary>
    /// Whether <paramref name="prefix"/> is empty or 1-16 characters without whitespace.
    /// </summary>
    internal static bool IsValidPrefix(string prefix)
        => prefix != null && prefix.Length <= MaximumPrefixLength && !prefix.Any(char.IsWhiteSpace);

    /// <summary>
    /// Whether <paramref name="command"/> is empty, or 1-64 characters that may contain internal spaces but no
    /// edge whitespace, other whitespace or control characters.
    /// </summary>
    internal static bool IsValidCommandText(string command)
    {
        if (command == null || command.Length > MaximumCommandTextLength)
            return false;

        if (command.Length == 0)
            return true;

        if (command[0] == ' ' || command[^1] == ' ')
            return false;

        return command.All(character => character == ' ' ||
            (!char.IsWhiteSpace(character) && !char.IsControl(character)));
    }

    /// <summary>
    /// Whether an alias keyword is 1-64 characters without whitespace or control characters.
    /// </summary>
    internal static bool IsValidAlias(string alias)
        => !string.IsNullOrEmpty(alias) &&
           alias.Length <= MaximumCommandTextLength &&
           !alias.Any(character => char.IsWhiteSpace(character) || char.IsControl(character));

    /// <summary>
    /// Whether a prefix and command text together form a trigger that can be matched.
    /// </summary>
    internal static bool IsValidTrigger(string prefix, string command)
        => IsValidPrefix(prefix) && IsValidCommandText(command) && prefix.Length + command.Length > 0;

    private static string Normalize(string message)
    {
        if (string.IsNullOrEmpty(message))
            return message;

        return message
            .Replace("<noparse>", string.Empty)
            .Replace("</noparse>", string.Empty)
            .Trim();
    }

    private static bool TrySelect<TCommand>(
        string message,
        IReadOnlyList<TCommand> candidates,
        out TCommand command,
        out string arguments)
        where TCommand : class, IChatCommand
    {
        command = null;
        arguments = null;
        if (string.IsNullOrEmpty(message))
            return false;

        int selectedLength = 0;
        foreach (TCommand candidate in candidates)
        {
            if (candidate == null || !TryMatch(message, candidate, out int triggerLength))
                continue;

            if (triggerLength > selectedLength)
            {
                command = candidate;
                selectedLength = triggerLength;
            }
        }

        if (command == null)
            return false;

        arguments = message.Substring(selectedLength).Trim();
        return true;
    }

    /// <summary>
    /// Like <see cref="Matches"/>, but a command whose trigger getters throw is treated as not matching, so one
    /// faulty command cannot stop other commands from being routed.
    /// </summary>
    private static bool TryMatch(string message, IChatCommand command, out int triggerLength)
    {
        try
        {
            return Matches(message, command, out triggerLength);
        }
        catch (Exception)
        {
            triggerLength = 0;
            return false;
        }
    }

    private static bool Matches(string message, IChatCommand command, out int triggerLength)
    {
        string prefix = command.Prefix;
        string text = command.Command;
        triggerLength = 0;

        if (prefix == null || text == null || prefix.Length + text.Length == 0)
            return false;

        int length = prefix.Length + text.Length;
        if (message.Length < length ||
            string.Compare(message, 0, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) != 0 ||
            string.Compare(message, prefix.Length, text, 0, text.Length, StringComparison.OrdinalIgnoreCase) != 0)
            return false;

        if (message.Length != length && !char.IsWhiteSpace(message[length]))
            return false;

        triggerLength = length;
        return true;
    }
}
