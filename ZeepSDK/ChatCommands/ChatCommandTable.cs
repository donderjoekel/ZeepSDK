using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeepSDK.ChatCommands;

/// <summary>
/// A set of chat commands that resolves chat messages to a command and its arguments.
/// </summary>
/// <remarks>
/// Owns every rule about what a command may look like and which command a message belongs to:
/// registration invariants, conflicts on the effective trigger (<c>Prefix + Command</c>),
/// message sanitising, and longest-trigger-wins resolution. Local and remote dispatch both
/// resolve through this type, so the same message always picks the same command.
/// Game-free so it can be tested directly.
/// </remarks>
internal sealed class ChatCommandTable<TCommand> where TCommand : class, IChatCommand
{
    /// <summary>
    /// Messages longer than this (before sanitising) never resolve.
    /// </summary>
    public const int MaximumMessageLength = 1024;

    private const int MaximumPrefixLength = 16;
    private const int MaximumCommandLength = 64;
    private const int MaximumDescriptionLength = 512;

    private readonly string name;
    private readonly List<TCommand> commands = new();
    private IReadOnlyList<TCommand> snapshot = Array.Empty<TCommand>();

    /// <param name="name">Used in conflict errors, e.g. "Local" or "Remote".</param>
    public ChatCommandTable(string name)
    {
        this.name = name;
    }

    /// <summary>
    /// A read-only snapshot of the registered commands in registration order.
    /// Later changes produce a new snapshot; this one never changes.
    /// </summary>
    public IReadOnlyList<TCommand> Commands => snapshot;

    /// <summary>
    /// Throws if <paramref name="command"/> could not be added: <see cref="ArgumentException"/>
    /// when it is invalid, <see cref="InvalidOperationException"/> when its trigger is taken.
    /// </summary>
    public void EnsureCanAdd(IChatCommand command)
    {
        Validate(command);
        if (Claims(command.Prefix, command.Command))
            throw new InvalidOperationException(
                $"{name} command '{command.Prefix}{command.Command}' is already registered.");
    }

    /// <summary>
    /// Adds the command, or throws as described by <see cref="EnsureCanAdd"/>.
    /// </summary>
    public void Add(TCommand command)
    {
        EnsureCanAdd(command);
        commands.Add(command);
        RefreshSnapshot();
    }

    public bool Remove(TCommand command)
    {
        if (!commands.Remove(command))
            return false;

        RefreshSnapshot();
        return true;
    }

    public int RemoveAll(Func<TCommand, bool> predicate)
    {
        int removed = commands.RemoveAll(command => predicate(command));
        if (removed > 0)
            RefreshSnapshot();
        return removed;
    }

    /// <summary>
    /// Returns whether a registered command already claims the effective trigger
    /// <paramref name="prefix"/> + <paramref name="command"/> (case-insensitive).
    /// </summary>
    public bool Claims(string prefix, string command)
    {
        string trigger = (prefix ?? string.Empty) + (command ?? string.Empty);
        return commands.Any(entry =>
            string.Equals(TriggerOf(entry), trigger, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Resolves a chat message to the command it invokes.
    /// </summary>
    /// <remarks>
    /// The message is sanitised first (over-long messages are ignored, <c>&lt;noparse&gt;</c> tags
    /// are stripped, surrounding whitespace is trimmed). A command matches when the message starts
    /// with its trigger (case-insensitive) followed by whitespace or the end of the message.
    /// When several match, the longest trigger wins. Arguments are the trimmed remainder.
    /// </remarks>
    public bool TryResolve(string message, out TCommand command, out string arguments)
    {
        command = null;
        arguments = null;

        string sanitised = Sanitise(message);
        if (sanitised == null)
            return false;

        int bestLength = -1;
        foreach (TCommand candidate in snapshot)
        {
            string trigger = TriggerOf(candidate);
            if (trigger.Length > bestLength && StartsWithTrigger(sanitised, trigger))
            {
                command = candidate;
                bestLength = trigger.Length;
            }
        }

        if (command == null)
            return false;

        arguments = sanitised[bestLength..].Trim();
        return true;
    }

    private static string Sanitise(string message)
    {
        if (string.IsNullOrEmpty(message) || message.Length > MaximumMessageLength)
            return null;

        string sanitised = message
            .Replace("<noparse>", string.Empty)
            .Replace("</noparse>", string.Empty)
            .Trim();

        return sanitised.Length == 0 ? null : sanitised;
    }

    private static string TriggerOf(IChatCommand command) => command.Prefix + command.Command;

    private static bool StartsWithTrigger(string message, string trigger)
        => message.StartsWith(trigger, StringComparison.OrdinalIgnoreCase) &&
           (message.Length == trigger.Length || char.IsWhiteSpace(message[trigger.Length]));

    private static void Validate(IChatCommand command)
    {
        if (command == null)
            throw new ArgumentNullException(nameof(command));

        string identity = Describe(command);
        if (!IsValidPrefix(command.Prefix))
            throw new ArgumentException(
                $"Cannot register {identity}: prefix must be empty or 1-{MaximumPrefixLength} non-whitespace characters.",
                nameof(command));
        if (!IsValidCommandText(command.Command))
            throw new ArgumentException(
                $"Cannot register {identity}: command text must be empty or 1-{MaximumCommandLength} characters, may contain internal spaces, and cannot contain edge whitespace or control characters.",
                nameof(command));
        if (command.Prefix.Length == 0 && command.Command.Length == 0)
            throw new ArgumentException(
                $"Cannot register {identity}: prefix and command text cannot both be empty.",
                nameof(command));
        if (command.Description == null)
            throw new ArgumentException(
                $"Cannot register {identity}: description cannot be null.",
                nameof(command));
        if (command.Description.Length > MaximumDescriptionLength)
            throw new ArgumentException(
                $"Cannot register {identity}: description cannot exceed {MaximumDescriptionLength} characters.",
                nameof(command));
    }

    private static bool IsValidPrefix(string prefix)
        => prefix != null && prefix.Length <= MaximumPrefixLength && !prefix.Any(char.IsWhiteSpace);

    internal static bool IsValidCommandText(string command)
    {
        if (command == null || command.Length > MaximumCommandLength)
            return false;

        if (command.Length == 0)
            return true;

        if (string.IsNullOrWhiteSpace(command) || command[0] == ' ' || command[^1] == ' ')
            return false;

        return command.All(character => character == ' ' ||
            (!char.IsWhiteSpace(character) && !char.IsControl(character)));
    }

    private static string Describe(IChatCommand command)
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

    private void RefreshSnapshot()
        => snapshot = new ReadOnlyCollection<TCommand>(commands.ToArray());
}
