using System;
using System.Collections.Generic;
using Xunit;
using ZeepSDK.ChatCommands;

namespace ZeepSDK.Tests;

[CollectionDefinition(Name)]
public class ChatCommandRegistryCollection
{
    public const string Name = "ChatCommandRegistry";
}

[Collection(ChatCommandRegistryCollection.Name)]
public class ChatCommandRegistryTests
{
    [Fact]
    public void ExposesStableReadOnlySnapshots()
    {
        TestRemoteCommand first = NewCommand();
        TestRemoteCommand second = NewCommand();

        try
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(first);
            IReadOnlyList<IRemoteChatCommand> snapshot = ChatCommandRegistry.RemoteChatCommands;
            int originalCount = snapshot.Count;

            ChatCommandRegistry.RegisterRemoteChatCommand(second);

            Assert.Equal(originalCount, snapshot.Count);
            Assert.False(snapshot is List<IRemoteChatCommand>);
            Assert.Throws<NotSupportedException>(() =>
                ((IList<IRemoteChatCommand>)snapshot).Add(NewCommand()));
        }
        finally
        {
            ChatCommandRegistry.Unregister(first);
            ChatCommandRegistry.Unregister(second);
        }
    }

    [Fact]
    public void RejectsCaseInsensitiveDuplicateCommands()
    {
        string keyword = $"unique{Guid.NewGuid():N}";
        TestRemoteCommand first = new("!", keyword, "first");
        TestRemoteCommand duplicate = new("!", keyword.ToUpperInvariant(), "second");

        try
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(first);

            Assert.Throws<InvalidOperationException>(() =>
                ChatCommandRegistry.RegisterRemoteChatCommand(duplicate));
        }
        finally
        {
            ChatCommandRegistry.Unregister(first);
            ChatCommandRegistry.Unregister(duplicate);
        }
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("!", " leading")]
    [InlineData("!", "trailing ")]
    [InlineData("!", "two\twords")]
    [InlineData("!", "two\nwords")]
    public void RejectsInvalidCommandNames(string prefix, string keyword)
    {
        TestRemoteCommand command = new(prefix, keyword, "description");

        Assert.Throws<ArgumentException>(() =>
            ChatCommandRegistry.RegisterRemoteChatCommand(command));
    }

    [Theory]
    [InlineData("+")]
    [InlineData("++")]
    [InlineData("+-")]
    [InlineData("-+")]
    [InlineData("--")]
    [InlineData("-")]
    public void AcceptsCommandsWithoutPrefix(string commandText)
    {
        TestRemoteCommand command = new(string.Empty, commandText, "description");

        try
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(command);

            Assert.Contains(command, ChatCommandRegistry.RemoteChatCommands);
        }
        finally
        {
            ChatCommandRegistry.Unregister(command);
        }
    }

    [Fact]
    public void ValidationErrorIdentifiesCommandAndEscapesControlCharacters()
    {
        TestRemoteCommand command = new("!", "bad\tcommand", "description");

        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            ChatCommandRegistry.RegisterRemoteChatCommand(command));

        Assert.Contains(typeof(TestRemoteCommand).FullName, exception.Message);
        Assert.Contains("prefix='!'", exception.Message);
        Assert.Contains("command='bad\\tcommand'", exception.Message);
        Assert.DoesNotContain("bad\tcommand", exception.Message);
    }

    [Fact]
    public void AcceptsMultiWordCommandsUsedByScriptingApi()
    {
        TestRemoteCommand command = new("/", "zua load", "description");

        try
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(command);

            Assert.Contains(command, ChatCommandRegistry.RemoteChatCommands);
        }
        finally
        {
            ChatCommandRegistry.Unregister(command);
        }
    }

    [Theory]
    [InlineData("+")]
    [InlineData("++")]
    [InlineData("+-")]
    [InlineData("-+")]
    [InlineData("--")]
    [InlineData("-")]
    public void AcceptsPrefixOnlyOperatorCommands(string prefix)
    {
        TestRemoteCommand command = new(prefix, string.Empty, "description");

        try
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(command);

            Assert.Contains(command, ChatCommandRegistry.RemoteChatCommands);
        }
        finally
        {
            ChatCommandRegistry.Unregister(command);
        }
    }

    [Fact]
    public void RejectsNullWrapperCallbacks()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new RemoteChatCommandWrapper("!", "command", "description", null));
    }

    [Fact]
    public void UnregisteringAMixedCommandRemovesBothHalvesAndItsAliases()
    {
        TestMixedCommand command = new("!", $"mixed{Guid.NewGuid():N}");
        ChatCommandRegistry.RegisterMixedChatCommand(command);
        Assert.True(ChatCommandRegistry.TryRegisterAlias(command, "m" + Guid.NewGuid().ToString("N"), out string error), error);

        ChatCommandRegistry.Unregister(command);

        Assert.DoesNotContain(command, ChatCommandRegistry.LocalChatCommands);
        Assert.DoesNotContain(command, ChatCommandRegistry.RemoteChatCommands);
        Assert.Empty(ChatCommandRegistry.GetAliasesFor(command));
    }

    [Fact]
    public void UnregisteringAnUnknownCommandIsANoOp()
    {
        ChatCommandRegistry.Unregister(NewCommand());
        ChatCommandRegistry.Unregister(null);
    }

    [Theory]
    [InlineData("two words")]
    [InlineData("tab\there")]
    [InlineData(" ")]
    [InlineData("")]
    public void RejectsInvalidAliases(string alias)
    {
        TestMixedCommand command = new("!", $"aliased{Guid.NewGuid():N}");
        using IChatCommandRegistration registration = ChatCommandRegistry.RegisterMixedChatCommand(command);

        Assert.False(ChatCommandRegistry.TryRegisterAlias(command, alias, out _));
        Assert.Empty(ChatCommandRegistry.GetAliasesFor(command));
    }

    [Fact]
    public void RejectsAliasesThatConflictWithExistingTriggers()
    {
        string keyword = $"taken{Guid.NewGuid():N}";
        TestMixedCommand existing = new("!", keyword);
        TestMixedCommand command = new("!", $"other{Guid.NewGuid():N}");
        using IChatCommandRegistration first = ChatCommandRegistry.RegisterMixedChatCommand(existing);
        using IChatCommandRegistration second = ChatCommandRegistry.RegisterMixedChatCommand(command);

        Assert.False(ChatCommandRegistry.TryRegisterAlias(command, keyword.ToUpperInvariant(), out _));
    }

    private static TestRemoteCommand NewCommand()
        => new("!", $"unique{Guid.NewGuid():N}", "description");

    private sealed class TestRemoteCommand : IRemoteChatCommand
    {
        public TestRemoteCommand(string prefix, string command, string description)
        {
            Prefix = prefix;
            Command = command;
            Description = description;
        }

        public string Prefix { get; }
        public string Command { get; }
        public string Description { get; }
        public void Handle(ulong playerId, string arguments) { }
    }

    private sealed class TestMixedCommand(string prefix, string command) : IMixedChatCommand
    {
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
        public void Handle(ulong playerId, string arguments) { }
    }
}
