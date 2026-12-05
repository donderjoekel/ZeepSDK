using System;
using System.Linq;
using Xunit;
using ZeepSDK.ChatCommands;

namespace ZeepSDK.Tests;

public class ChatCommandTableTests
{
    private static ChatCommandTable<IMixedChatCommand> NewTable(params TestCommand[] commands)
    {
        ChatCommandTable<IMixedChatCommand> table = new("Test");
        foreach (TestCommand command in commands)
            table.Add(command);
        return table;
    }

    private static (IMixedChatCommand Command, string Arguments) Resolve(
        ChatCommandTable<IMixedChatCommand> table,
        string message)
    {
        Assert.True(table.TryResolve(message, out IMixedChatCommand command, out string arguments),
            $"Expected '{message}' to resolve.");
        return (command, arguments);
    }

    [Theory]
    [InlineData("!kick")]
    [InlineData("!KICK player")]
    [InlineData("!kick\tplayer")]
    [InlineData("!kick player")]
    public void ResolvesExactTriggerFollowedByWhitespaceOrEnd(string message)
    {
        TestCommand kick = new("!", "kick");

        Assert.Same(kick, Resolve(NewTable(kick), message).Command);
    }

    [Theory]
    [InlineData("!kick.me")]
    [InlineData("!kick-player")]
    [InlineData("!kicker")]
    [InlineData("prefix !kick")]
    [InlineData("")]
    [InlineData(null)]
    public void DoesNotResolvePartialKeywordOrEmbeddedTriggers(string message)
    {
        Assert.False(NewTable(new TestCommand("!", "kick")).TryResolve(message, out _, out _));
    }

    [Fact]
    public void ReturnsTrimmedArgumentsAfterTrigger()
    {
        Assert.Equal("player reason", Resolve(NewTable(new TestCommand("!", "kick")), "!kick  player reason ").Arguments);
    }

    [Fact]
    public void LongestEffectiveTriggerWinsRegardlessOfRegistrationOrder()
    {
        TestCommand teleport = new("!", "tp");
        TestCommand teleportAll = new("!", "tp all");

        foreach (ChatCommandTable<IMixedChatCommand> table in new[]
                 {
                     NewTable(teleport, teleportAll),
                     NewTable(teleportAll, teleport)
                 })
        {
            Assert.Same(teleportAll, Resolve(table, "!tp all now").Command);
            Assert.Equal("now", Resolve(table, "!tp all now").Arguments);
            Assert.Same(teleport, Resolve(table, "!tp alice").Command);
            Assert.Equal("alice", Resolve(table, "!tp alice").Arguments);
        }
    }

    [Fact]
    public void LongestTriggerComparesPrefixPlusCommandNotCommandAlone()
    {
        // "abcd" has the longer command text, but "abc"+"d x" claims more of the message.
        TestCommand shortTrigger = new(string.Empty, "abcd");
        TestCommand longTrigger = new("abc", "d x");
        ChatCommandTable<IMixedChatCommand> table = NewTable(shortTrigger, longTrigger);

        (IMixedChatCommand command, string arguments) = Resolve(table, "abcd x y");

        Assert.Same(longTrigger, command);
        Assert.Equal("y", arguments);
    }

    [Fact]
    public void LocalAndRemoteTablesResolveTheSameMessageToTheSameCommand()
    {
        TestCommand[] commands =
        [
            new("!", "tp"),
            new("!", "tp all"),
            new("/", "zua load"),
            new("+", string.Empty),
            new(string.Empty, "--")
        ];
        ChatCommandTable<ILocalChatCommand> local = new("Local");
        ChatCommandTable<IRemoteChatCommand> remote = new("Remote");
        foreach (TestCommand command in commands)
        {
            local.Add(command);
            remote.Add(command);
        }

        string[] messages =
        [
            "!tp all x", "!tp x", "<noparse>!tp all</noparse>", "  /zua load file.lua ",
            "+ 1", "-- note", "!tpall", "hello"
        ];
        foreach (string message in messages)
        {
            bool localResolved = local.TryResolve(message, out ILocalChatCommand localCommand, out string localArguments);
            bool remoteResolved = remote.TryResolve(message, out IRemoteChatCommand remoteCommand, out string remoteArguments);

            Assert.Equal(localResolved, remoteResolved);
            Assert.Same(localCommand, remoteCommand);
            Assert.Equal(localArguments, remoteArguments);
        }
    }

    [Fact]
    public void StripsNoparseTagsAndTrimsBeforeResolving()
    {
        TestCommand kick = new("!", "kick");
        ChatCommandTable<IMixedChatCommand> table = NewTable(kick);

        (IMixedChatCommand command, string arguments) = Resolve(table, "  <noparse>!kick player</noparse>  ");

        Assert.Same(kick, command);
        Assert.Equal("player", arguments);
    }

    [Fact]
    public void IgnoresMessagesLongerThanTheMaximumLength()
    {
        ChatCommandTable<IMixedChatCommand> table = NewTable(new TestCommand("!", "say"));
        string withinLimit = "!say " + new string('x', ChatCommandTable<IMixedChatCommand>.MaximumMessageLength - 5);
        string overLimit = withinLimit + "x";

        Assert.True(table.TryResolve(withinLimit, out _, out _));
        Assert.False(table.TryResolve(overLimit, out _, out _));
    }

    [Theory]
    [InlineData("+")]
    [InlineData("++")]
    [InlineData("+-")]
    [InlineData("-+")]
    [InlineData("--")]
    [InlineData("-")]
    public void ResolvesPrefixOnlyAndPrefixlessCommands(string trigger)
    {
        foreach (TestCommand command in new[] { new TestCommand(trigger, string.Empty), new TestCommand(string.Empty, trigger) })
        {
            ChatCommandTable<IMixedChatCommand> table = NewTable(command);

            Assert.Same(command, Resolve(table, trigger).Command);
            Assert.Equal("argument", Resolve(table, trigger + " argument").Arguments);
            Assert.False(table.TryResolve(trigger + "+", out _, out _));
        }
    }

    [Fact]
    public void ResolvesMultiWordCommands()
    {
        TestCommand load = new("/", "zua load");
        ChatCommandTable<IMixedChatCommand> table = NewTable(load);

        Assert.Equal("script.lua", Resolve(table, "/ZUA LOAD script.lua").Arguments);
        Assert.False(table.TryResolve("/zua loader", out _, out _));
        Assert.False(table.TryResolve("/zua", out _, out _));
    }

    [Fact]
    public void ResolvesAliasesWithTheSameRules()
    {
        TestCommand teleport = new("!", "teleport");
        ChatCommandTable<ILocalChatCommand> table = new("Local");
        table.Add(teleport);
        table.Add(new LocalChatCommandAlias(teleport, "tp"));

        Assert.True(table.TryResolve("!tp alice", out ILocalChatCommand command, out string arguments));
        Assert.Same(teleport, ChatCommandRegistry.ResolvePrimaryCommand(command));
        Assert.Equal("alice", arguments);
        Assert.True(table.Claims("!", "TP"));
    }

    [Theory]
    [InlineData("!", "tp", "!", "TP")]
    [InlineData("!", "tp", "", "!tp")]
    [InlineData("", "!tp", "!", "tp")]
    [InlineData("!t", "p", "!", "tp")]
    [InlineData("+", "", "", "+")]
    public void RejectsCommandsThatClaimTheSameEffectiveTrigger(
        string firstPrefix, string firstCommand, string secondPrefix, string secondCommand)
    {
        TestCommand first = new(firstPrefix, firstCommand);
        TestCommand second = new(secondPrefix, secondCommand);
        ChatCommandTable<IMixedChatCommand> table = NewTable(first);

        Assert.True(table.Claims(secondPrefix, secondCommand));
        Assert.Throws<InvalidOperationException>(() => table.Add(second));
        Assert.Throws<InvalidOperationException>(() => table.EnsureCanAdd(second));
        Assert.Equal(new IMixedChatCommand[] { first }, table.Commands);
    }

    [Fact]
    public void AllowsOverlappingButDistinctTriggers()
    {
        ChatCommandTable<IMixedChatCommand> table = NewTable(new TestCommand("!", "tp"), new TestCommand("!", "tp all"));

        Assert.Equal(2, table.Commands.Count);
        Assert.False(table.Claims("!", "tp al"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("!", " leading")]
    [InlineData("!", "trailing ")]
    [InlineData("!", "two\twords")]
    [InlineData("!", "two\nwords")]
    [InlineData("! ", "spaced")]
    [InlineData(null, "x")]
    [InlineData("!", null)]
    public void RejectsInvalidCommandNames(string prefix, string keyword)
    {
        ChatCommandTable<IMixedChatCommand> table = new("Test");

        Assert.ThrowsAny<ArgumentException>(() => table.Add(new TestCommand(prefix, keyword)));
        Assert.Empty(table.Commands);
    }

    [Fact]
    public void RejectsNullAndInvalidDescriptions()
    {
        ChatCommandTable<IMixedChatCommand> table = new("Test");

        Assert.Throws<ArgumentNullException>(() => table.Add(null));
        Assert.Throws<ArgumentException>(() => table.Add(new TestCommand("!", "a", description: null)));
        Assert.Throws<ArgumentException>(() => table.Add(new TestCommand("!", "a", description: new string('d', 513))));
    }

    [Fact]
    public void ValidationErrorIdentifiesCommandAndEscapesControlCharacters()
    {
        ChatCommandTable<IMixedChatCommand> table = new("Test");

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            table.Add(new TestCommand("!", "bad\tcommand")));

        Assert.Contains(typeof(TestCommand).FullName, exception.Message);
        Assert.Contains("prefix='!'", exception.Message);
        Assert.Contains("command='bad\\tcommand'", exception.Message);
        Assert.DoesNotContain("bad\tcommand", exception.Message);
    }

    [Fact]
    public void RemovedCommandsNoLongerResolveOrClaimTheirTrigger()
    {
        TestCommand kick = new("!", "kick");
        TestCommand ban = new("!", "ban");
        ChatCommandTable<IMixedChatCommand> table = NewTable(kick, ban);

        Assert.True(table.Remove(kick));
        Assert.False(table.Remove(kick));
        Assert.Equal(1, table.RemoveAll(command => command == ban));

        Assert.False(table.TryResolve("!kick", out _, out _));
        Assert.False(table.Claims("!", "kick"));
        Assert.Empty(table.Commands);
    }

    [Fact]
    public void CommandsSnapshotIsReadOnlyAndStable()
    {
        ChatCommandTable<IMixedChatCommand> table = NewTable(new TestCommand("!", "one"));
        var snapshot = table.Commands;

        table.Add(new TestCommand("!", "two"));

        Assert.Single(snapshot);
        Assert.Equal(new[] { "one", "two" }, table.Commands.Select(command => command.Command));
        Assert.Throws<NotSupportedException>(() =>
            ((System.Collections.Generic.IList<IMixedChatCommand>)snapshot).Add(new TestCommand("!", "three")));
    }

    internal sealed class TestCommand(string prefix, string command, string description = "description")
        : IMixedChatCommand
    {
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description { get; } = description;
        public void Handle(string arguments) { }
        public void Handle(ulong playerId, string arguments) { }
    }
}
