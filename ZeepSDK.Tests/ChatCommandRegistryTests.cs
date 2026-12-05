using System;
using System.Collections.Generic;
using Xunit;
using ZeepSDK.ChatCommands;

namespace ZeepSDK.Tests;

public class ChatCommandRegistryTests
{
    [Fact]
    public void ExposesStableReadOnlySnapshots()
    {
        TestCommand first = NewCommand();
        TestCommand second = NewCommand();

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
            ChatCommandRegistry.UnregisterRemoteChatCommand(first);
            ChatCommandRegistry.UnregisterRemoteChatCommand(second);
        }
    }

    [Fact]
    public void RejectsCommandsClaimingTheSameEffectiveTriggerWithDifferentPrefixSplit()
    {
        string keyword = Unique();
        TestCommand first = new("!", keyword);
        TestCommand sameTrigger = new(string.Empty, "!" + keyword);

        try
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(first);

            Assert.Throws<InvalidOperationException>(() =>
                ChatCommandRegistry.RegisterRemoteChatCommand(sameTrigger));
            Assert.DoesNotContain(sameTrigger, ChatCommandRegistry.RemoteChatCommands);
        }
        finally
        {
            ChatCommandRegistry.UnregisterRemoteChatCommand(first);
            ChatCommandRegistry.UnregisterRemoteChatCommand(sameTrigger);
        }
    }

    [Fact]
    public void MixedRegistrationIsAllOrNothing()
    {
        string keyword = Unique();
        TestCommand remoteOnly = new("!", keyword);
        TestCommand mixed = new("!", keyword);

        try
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(remoteOnly);

            Assert.Throws<InvalidOperationException>(() =>
                ChatCommandRegistry.RegisterMixedChatCommand(mixed));
            Assert.DoesNotContain(mixed, ChatCommandRegistry.LocalChatCommands);
        }
        finally
        {
            ChatCommandRegistry.UnregisterRemoteChatCommand(remoteOnly);
            ChatCommandRegistry.UnregisterMixedChatCommand(mixed);
        }
    }

    [Fact]
    public void AliasesConflictOnEffectiveTrigger()
    {
        string keyword = Unique();
        TestCommand primary = new("!", keyword);
        TestCommand prefixless = new(string.Empty, "!" + keyword + "x");

        try
        {
            ChatCommandRegistry.RegisterLocalChatCommand(primary);
            ChatCommandRegistry.RegisterLocalChatCommand(prefixless);

            Assert.False(ChatCommandRegistry.TryRegisterAlias(primary, keyword + "x", out string error));
            Assert.Contains("conflicts", error);
            Assert.True(ChatCommandRegistry.TryRegisterAlias(primary, keyword + "y", out _));
            Assert.Single(ChatCommandRegistry.GetAliasesFor(primary));
        }
        finally
        {
            ChatCommandRegistry.UnregisterAliasesFor(primary);
            ChatCommandRegistry.UnregisterLocalChatCommand(primary);
            ChatCommandRegistry.UnregisterLocalChatCommand(prefixless);
        }
    }

    [Fact]
    public void RejectsAliasesContainingControlCharactersWithoutThrowing()
    {
        TestCommand primary = NewCommand();

        try
        {
            ChatCommandRegistry.RegisterLocalChatCommand(primary);

            foreach (string alias in new[] { "short\0cut", "short\u007fcut" })
            {
                Assert.False(ChatCommandRegistry.TryRegisterAlias(primary, alias, out string error));
                Assert.Contains("control characters", error);
            }

            Assert.Empty(ChatCommandRegistry.GetAliasesFor(primary));
        }
        finally
        {
            ChatCommandRegistry.UnregisterAliasesFor(primary);
            ChatCommandRegistry.UnregisterLocalChatCommand(primary);
        }
    }

    [Fact]
    public void RejectsNullWrapperCallbacks()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new RemoteChatCommandWrapper("!", "command", "description", null));
    }

    private static string Unique() => $"unique{Guid.NewGuid():N}";

    private static TestCommand NewCommand() => new("!", Unique());

    private sealed class TestCommand(string prefix, string command) : IMixedChatCommand
    {
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
        public void Handle(ulong playerId, string arguments) { }
    }
}
