using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using ZeepSDK.ChatCommands;

namespace ZeepSDK.Tests;

[Collection(ChatCommandRegistryCollection.Name)]
public class ChatCommandRouterTests
{
    [Theory]
    [InlineData("!kick", "")]
    [InlineData("!KICK player", "player")]
    [InlineData("!kick\tplayer", "player")]
    [InlineData("!kick  player reason ", "player reason")]
    public void RoutesExactTriggerAndSplitsArguments(string message, string expectedArguments)
    {
        TestLocalCommand kick = new("!", "kick");
        using IChatCommandRegistration registration = ChatCommandRegistry.RegisterLocalChatCommand(kick);

        Assert.True(ChatCommandRouter.TryRouteLocal(message, out ILocalChatCommand command, out string arguments));
        Assert.Same(kick, command);
        Assert.Equal(expectedArguments, arguments);
    }

    [Theory]
    [InlineData("!kick.me")]
    [InlineData("!kick-player")]
    [InlineData("!kicker")]
    [InlineData("prefix !kick")]
    [InlineData("kick")]
    [InlineData("")]
    [InlineData(null)]
    public void DoesNotRoutePartialOrUnrelatedMessages(string message)
    {
        using IChatCommandRegistration registration =
            ChatCommandRegistry.RegisterLocalChatCommand(new TestLocalCommand("!", "kick"));

        Assert.False(ChatCommandRouter.TryRouteLocal(message, out _, out _));
    }

    [Theory]
    [InlineData("+")]
    [InlineData("++")]
    [InlineData("+-")]
    [InlineData("-+")]
    [InlineData("--")]
    [InlineData("-")]
    public void RoutesPrefixOnlyCommands(string trigger)
    {
        TestRemoteCommand operatorCommand = new(trigger, string.Empty);
        using IChatCommandRegistration registration = ChatCommandRegistry.RegisterRemoteChatCommand(operatorCommand);

        Assert.True(ChatCommandRouter.TryRouteRemote(trigger, out IRemoteChatCommand bare, out string noArguments));
        Assert.Same(operatorCommand, bare);
        Assert.Equal(string.Empty, noArguments);
        Assert.True(ChatCommandRouter.TryRouteRemote(trigger + " argument", out _, out string arguments));
        Assert.Equal("argument", arguments);
        Assert.False(ChatCommandRouter.TryRouteRemote(trigger + "+", out _, out _));
    }

    [Theory]
    [InlineData("+")]
    [InlineData("++")]
    [InlineData("+-")]
    [InlineData("-+")]
    [InlineData("--")]
    [InlineData("-")]
    public void RoutesCommandsWithoutPrefix(string trigger)
    {
        TestRemoteCommand operatorCommand = new(string.Empty, trigger);
        using IChatCommandRegistration registration = ChatCommandRegistry.RegisterRemoteChatCommand(operatorCommand);

        Assert.True(ChatCommandRouter.TryRouteRemote(trigger + " argument", out IRemoteChatCommand command,
            out string arguments));
        Assert.Same(operatorCommand, command);
        Assert.Equal("argument", arguments);
        Assert.False(ChatCommandRouter.TryRouteRemote(trigger + "+", out _, out _));
    }

    [Fact]
    public void RoutesMultiWordCommands()
    {
        TestLocalCommand load = new("/", "zua load");
        using IChatCommandRegistration registration = ChatCommandRegistry.RegisterLocalChatCommand(load);

        Assert.True(ChatCommandRouter.TryRouteLocal("/ZUA LOAD my script", out ILocalChatCommand command,
            out string arguments));
        Assert.Same(load, command);
        Assert.Equal("my script", arguments);
        Assert.False(ChatCommandRouter.TryRouteLocal("/zua loader", out _, out _));
        Assert.False(ChatCommandRouter.TryRouteLocal("/zua", out _, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LongestTriggerWinsLocallyRegardlessOfRegistrationOrder(bool registerLongerFirst)
    {
        TestLocalCommand help = new("!", "help");
        TestLocalCommand helpMe = new("!", "help me");
        using IDisposable registrations = RegisterLocal(registerLongerFirst ? new[] { helpMe, help } : new[] { help, helpMe });

        AssertRoutesLocal("!help me now", helpMe, "now");
        AssertRoutesLocal("!help me", helpMe, string.Empty);
        AssertRoutesLocal("!help", help, string.Empty);
        AssertRoutesLocal("!help you", help, "you");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LongestTriggerWinsRemotelyRegardlessOfRegistrationOrder(bool registerLongerFirst)
    {
        TestRemoteCommand help = new("!", "help");
        TestRemoteCommand helpMe = new("!", "help me");
        using IDisposable registrations = RegisterRemote(registerLongerFirst ? new[] { helpMe, help } : new[] { help, helpMe });

        AssertRoutesRemote("!help me now", helpMe, "now");
        AssertRoutesRemote("!help you", help, "you");
    }

    [Fact]
    public void TriggerLengthIncludesThePrefix()
    {
        // Under the old local policy the longer *command text* ("///x", 4 chars) won over the
        // longer *trigger* ("///" + "x y", 6 chars). The router compares whole triggers.
        TestLocalCommand shortTrigger = new(string.Empty, "///x");
        TestLocalCommand longTrigger = new("///", "x y");
        using IDisposable registrations = RegisterLocal(shortTrigger, longTrigger);

        AssertRoutesLocal("///x y z", longTrigger, "z");
        AssertRoutesLocal("///x z", shortTrigger, "z");
    }

    [Fact]
    public void PrefixOnlyCommandDoesNotShadowPrefixedCommand()
    {
        TestLocalCommand doubleSlash = new("//", string.Empty);
        TestLocalCommand slashX = new("/", "x");
        using IDisposable registrations = RegisterLocal(doubleSlash, slashX);

        AssertRoutesLocal("// x", doubleSlash, "x");
        AssertRoutesLocal("/x y", slashX, "y");
        Assert.False(ChatCommandRouter.TryRouteLocal("//x", out _, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualTriggersAreBrokenByRegistrationOrder(bool swap)
    {
        TestRemoteCommand first = new("!", "ab");
        TestRemoteCommand second = new("!a", "b");
        TestRemoteCommand[] ordered = swap ? new[] { second, first } : new[] { first, second };
        using IDisposable registrations = RegisterRemote(ordered);

        AssertRoutesRemote("!ab c", ordered[0], "c");
    }

    [Theory]
    [InlineData("!help")]
    [InlineData("!help me")]
    [InlineData("!help me please")]
    [InlineData("!HELP you")]
    [InlineData("///x y z")]
    [InlineData("///x z")]
    [InlineData("// x")]
    [InlineData("/x")]
    [InlineData("  !help me  ")]
    [InlineData("<noparse>!help me</noparse>")]
    [InlineData("!helpme")]
    [InlineData("nothing here")]
    public void LocalAndRemoteResolveTheSameCommandForTheSameMessage(string message)
    {
        using IDisposable registrations = RegisterMixed(
            new TestMixedCommand("!", "help"),
            new TestMixedCommand("!", "help me"),
            new TestMixedCommand(string.Empty, "///x"),
            new TestMixedCommand("///", "x y"),
            new TestMixedCommand("//", string.Empty),
            new TestMixedCommand("/", "x"));

        bool routedLocally = ChatCommandRouter.TryRouteLocal(message, out ILocalChatCommand local, out string localArguments);
        bool routedRemotely = ChatCommandRouter.TryRouteRemote(message, out IRemoteChatCommand remote, out string remoteArguments);

        Assert.Equal(routedLocally, routedRemotely);
        Assert.Same(local, remote);
        Assert.Equal(localArguments, remoteArguments);
    }

    [Theory]
    [InlineData("<noparse>!kick bob</noparse>")]
    [InlineData("  !kick bob  ")]
    [InlineData("<noparse> !kick bob </noparse>")]
    public void NormalizesMessagesBeforeRouting(string message)
    {
        TestMixedCommand kick = new("!", "kick");
        using IDisposable registrations = RegisterMixed(kick);

        AssertRoutesLocal(message, kick, "bob");
        AssertRoutesRemote(message, kick, "bob");
    }

    [Fact]
    public void DoesNotRouteOversizedRemoteMessages()
    {
        TestMixedCommand say = new("!", "say");
        using IDisposable registrations = RegisterMixed(say);
        string atLimit = "!say " + new string('a', ChatCommandRouter.MaximumRemoteMessageLength - 5);
        string overLimit = atLimit + "a";

        Assert.True(ChatCommandRouter.TryRouteRemote(atLimit, out _, out _));
        Assert.False(ChatCommandRouter.TryRouteRemote(overLimit, out _, out _));
        Assert.True(ChatCommandRouter.TryRouteLocal(overLimit, out _, out _));
    }

    [Fact]
    public void RoutesLocalAliasesToTheirPrimaryCommand()
    {
        TestMixedCommand teleport = new("/", "teleport");
        using IDisposable registrations = RegisterMixed(teleport);
        Assert.True(ChatCommandRegistry.TryRegisterAlias(teleport, "tp", out string error), error);

        AssertRoutesLocal("/TP 1 2 3", teleport, "1 2 3");
        Assert.False(ChatCommandRouter.TryRouteRemote("/tp 1 2 3", out _, out _));
    }

    [Fact]
    public void DisposingALocalRegistrationStopsRoutingItAndItsAliases()
    {
        TestLocalCommand teleport = new("/", "teleport");
        IChatCommandRegistration registration = ChatCommandRegistry.RegisterLocalChatCommand(teleport);
        Assert.True(ChatCommandRegistry.TryRegisterAlias(teleport, "tp", out string error), error);
        Assert.True(registration.IsRegistered);

        registration.Dispose();

        Assert.False(registration.IsRegistered);
        Assert.False(ChatCommandRouter.TryRouteLocal("/teleport", out _, out _));
        Assert.False(ChatCommandRouter.TryRouteLocal("/tp", out _, out _));
        Assert.Empty(ChatCommandRegistry.GetAliasesFor(teleport));
        registration.Dispose();
    }

    [Fact]
    public void DisposingAMixedRegistrationRemovesBothHalves()
    {
        TestMixedCommand kick = new("!", "kick");
        IChatCommandRegistration registration = ChatCommandRegistry.RegisterMixedChatCommand(kick);
        Assert.True(ChatCommandRegistry.TryRegisterAlias(kick, "k", out string error), error);

        registration.Dispose();

        Assert.False(ChatCommandRouter.TryRouteLocal("!kick", out _, out _));
        Assert.False(ChatCommandRouter.TryRouteRemote("!kick", out _, out _));
        Assert.False(ChatCommandRouter.TryRouteLocal("!k", out _, out _));
        Assert.DoesNotContain(kick, ChatCommandRegistry.LocalChatCommands);
        Assert.DoesNotContain(kick, ChatCommandRegistry.RemoteChatCommands);
    }

    [Fact]
    public void DisposingAStaleRegistrationDoesNotRemoveALaterOne()
    {
        TestLocalCommand command = new("!", "again");
        IChatCommandRegistration stale = ChatCommandRegistry.RegisterLocalChatCommand(command);
        stale.Dispose();
        using IChatCommandRegistration current = ChatCommandRegistry.RegisterLocalChatCommand(command);

        stale.Dispose();

        Assert.True(current.IsRegistered);
        Assert.False(stale.IsRegistered);
        AssertRoutesLocal("!again", command, string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisposingOneOfTwoEqualCommandsOnlyRemovesThatInstance(bool equalRegisteredFirst)
    {
        string owner = Guid.NewGuid().ToString("N");
        EqualLocalCommand target = new("!", "first" + owner, owner);
        EqualLocalCommand other = new("!", "second" + owner, owner);
        IChatCommandRegistration otherRegistration = null;
        if (equalRegisteredFirst)
            otherRegistration = ChatCommandRegistry.RegisterLocalChatCommand(other);
        IChatCommandRegistration targetRegistration = ChatCommandRegistry.RegisterLocalChatCommand(target);
        otherRegistration ??= ChatCommandRegistry.RegisterLocalChatCommand(other);

        try
        {
            targetRegistration.Dispose();

            Assert.False(targetRegistration.IsRegistered);
            Assert.True(otherRegistration.IsRegistered);
            Assert.False(ChatCommandRouter.TryRouteLocal("!first" + owner, out _, out _));
            AssertRoutesLocal("!second" + owner, other, string.Empty);

            otherRegistration.Dispose();

            Assert.False(otherRegistration.IsRegistered);
            Assert.False(ChatCommandRouter.TryRouteLocal("!second" + owner, out _, out _));
        }
        finally
        {
            targetRegistration.Dispose();
            otherRegistration.Dispose();
        }
    }

    [Fact]
    public void DisposingALocalCommandKeepsAnEqualRemoteCommandAndItsHandle()
    {
        string owner = Guid.NewGuid().ToString("N");
        EqualLocalCommand local = new("!", "scope" + owner, owner);
        EqualRemoteCommand remote = new("!", "scope" + owner, owner);
        IChatCommandRegistration localRegistration = ChatCommandRegistry.RegisterLocalChatCommand(local);
        using IChatCommandRegistration remoteRegistration = ChatCommandRegistry.RegisterRemoteChatCommand(remote);

        localRegistration.Dispose();

        Assert.False(localRegistration.IsRegistered);
        Assert.True(remoteRegistration.IsRegistered);
        AssertRoutesRemote("!scope" + owner, remote, string.Empty);
    }

    [Fact]
    public void LegacyUnregisterStillRemovesAnEqualRegisteredInstance()
    {
        string owner = Guid.NewGuid().ToString("N");
        EqualLocalCommand registered = new("!", "legacy" + owner, owner);
        EqualLocalCommand lookalike = new("!", "legacy" + owner, owner);
        IChatCommandRegistration registration = ChatCommandRegistry.RegisterLocalChatCommand(registered);
        Assert.True(ChatCommandRegistry.TryRegisterAlias(registered, "l" + owner, out string error), error);

        ChatCommandRegistry.Unregister(lookalike, ChatCommandRegistry.EqualityFallback.Local);

        Assert.False(registration.IsRegistered);
        Assert.DoesNotContain(registered, ChatCommandRegistry.LocalChatCommands, ReferenceEqualityComparer.Instance);
        Assert.Empty(ChatCommandRegistry.GetAliasesFor(registered));
    }

    [Fact]
    public void RegistrationHandlesDoNotCallPluginEqualityOrHashing()
    {
        ThrowingEqualityCommand command = new("!", "nohash" + Guid.NewGuid().ToString("N"));
        IChatCommandRegistration registration = ChatCommandRegistry.RegisterLocalChatCommand(command);

        Assert.True(registration.IsRegistered);

        registration.Dispose();

        Assert.False(registration.IsRegistered);
        Assert.DoesNotContain(command, ChatCommandRegistry.LocalChatCommands, ReferenceEqualityComparer.Instance);
    }

    [Fact]
    public void CommandWhoseTriggerThrowsDoesNotBlockOtherCommands()
    {
        string keyword = "faulty" + Guid.NewGuid().ToString("N");
        TestRemoteCommand healthy = new("!", keyword);
        FaultyRemoteCommand faulty = new("!", keyword + " more");
        using IDisposable registrations = new Registrations(new[]
        {
            ChatCommandRegistry.RegisterRemoteChatCommand(healthy),
            ChatCommandRegistry.RegisterRemoteChatCommand(faulty),
        });

        faulty.Throw = true;
        try
        {
            AssertRoutesRemote($"!{keyword} more", healthy, "more");
        }
        finally
        {
            faulty.Throw = false;
        }
    }

    [Fact]
    public void PluginAliasWhoseTargetThrowsStillRoutesToTheAliasEntry()
    {
        ThrowingTargetAlias alias = new("!", "brokenalias" + Guid.NewGuid().ToString("N"));
        using IChatCommandRegistration registration = ChatCommandRegistry.RegisterLocalChatCommand(alias);

        AssertRoutesLocal(alias.Prefix + alias.Command + " now", alias, "now");
    }

    [Fact]
    public void RemoteTeardownDoesNotReadLocalAliasTargets()
    {
        ThrowingTargetAlias alias = new("!", "unrelated" + Guid.NewGuid().ToString("N"));
        using IChatCommandRegistration aliasRegistration = ChatCommandRegistry.RegisterLocalChatCommand(alias);
        TestRemoteCommand remote = new("!", "teardown" + Guid.NewGuid().ToString("N"));
        IChatCommandRegistration registration = ChatCommandRegistry.RegisterRemoteChatCommand(remote);

        registration.Dispose();

        Assert.False(registration.IsRegistered);
        Assert.False(ChatCommandRouter.TryRouteRemote(remote.Prefix + remote.Command, out _, out _));
    }

    [Fact]
    public void LocalTeardownSkipsAliasesWhoseTargetThrows()
    {
        ThrowingTargetAlias alias = new("!", "unrelated" + Guid.NewGuid().ToString("N"));
        using IChatCommandRegistration aliasRegistration = ChatCommandRegistry.RegisterLocalChatCommand(alias);
        TestLocalCommand local = new("!", "teardown" + Guid.NewGuid().ToString("N"));
        IChatCommandRegistration registration = ChatCommandRegistry.RegisterLocalChatCommand(local);
        string shortcut = "td" + Guid.NewGuid().ToString("N");
        Assert.True(ChatCommandRegistry.TryRegisterAlias(local, shortcut, out string error), error);

        registration.Dispose();

        Assert.False(registration.IsRegistered);
        Assert.False(ChatCommandRouter.TryRouteLocal(local.Prefix + local.Command, out _, out _));
        Assert.False(ChatCommandRouter.TryRouteLocal(local.Prefix + shortcut, out _, out _));
        Assert.Contains(alias, ChatCommandRegistry.LocalChatCommands, ReferenceEqualityComparer.Instance);
    }

    [Fact]
    public void DisposingASingleScopeHandleKeepsAnEqualCommandInTheOtherScope()
    {
        string owner = Guid.NewGuid().ToString("N");
        EqualMixedCommand localOnly = new("!", "dual" + owner, owner);
        EqualMixedCommand remoteOnly = new("!", "dual" + owner, owner);
        IChatCommandRegistration localRegistration = ChatCommandRegistry.RegisterLocalChatCommand(localOnly);
        using IChatCommandRegistration remoteRegistration = ChatCommandRegistry.RegisterRemoteChatCommand(remoteOnly);

        localRegistration.Dispose();

        Assert.False(localRegistration.IsRegistered);
        Assert.True(remoteRegistration.IsRegistered);
        Assert.False(ChatCommandRouter.TryRouteLocal("!dual" + owner, out _, out _));
        AssertRoutesRemote("!dual" + owner, remoteOnly, string.Empty);
    }

    [Fact]
    public void DisposingASelfTargetingAliasOnlyRemovesThatAlias()
    {
        string id = Guid.NewGuid().ToString("N");
        SelfTargetingAlias alias = new("!", "self" + id);
        TestLocalCommand next = new("!", "next" + id);
        IChatCommandRegistration aliasRegistration = ChatCommandRegistry.RegisterLocalChatCommand(alias);
        using IChatCommandRegistration nextRegistration = ChatCommandRegistry.RegisterLocalChatCommand(next);

        aliasRegistration.Dispose();

        Assert.False(aliasRegistration.IsRegistered);
        Assert.True(nextRegistration.IsRegistered);
        Assert.False(ChatCommandRouter.TryRouteLocal("!self" + id, out _, out _));
        AssertRoutesLocal("!next" + id, next, string.Empty);
    }

    [Fact]
    public void RemovingAPrimaryCommandRevokesItsPluginAliasHandles()
    {
        string id = Guid.NewGuid().ToString("N");
        TestLocalCommand primary = new("!", "primary" + id);
        IChatCommandRegistration primaryRegistration = ChatCommandRegistry.RegisterLocalChatCommand(primary);
        PluginAlias alias = new(primary, "pa" + id);
        IChatCommandRegistration aliasRegistration = ChatCommandRegistry.RegisterLocalChatCommand(alias);

        primaryRegistration.Dispose();

        Assert.False(aliasRegistration.IsRegistered);
        Assert.DoesNotContain(alias, ChatCommandRegistry.LocalChatCommands, ReferenceEqualityComparer.Instance);
    }

    [Fact]
    public void ExplicitAliasRemovalRevokesItsHandleSoItCannotRemoveALaterRegistration()
    {
        string id = Guid.NewGuid().ToString("N");
        TestLocalCommand primary = new("!", "aliased" + id);
        using IChatCommandRegistration primaryRegistration = ChatCommandRegistry.RegisterLocalChatCommand(primary);
        PluginAlias alias = new(primary, "ea" + id);
        IChatCommandRegistration stale = ChatCommandRegistry.RegisterLocalChatCommand(alias);

        Assert.True(ChatCommandRegistry.UnregisterAlias(primary, alias.Command));
        Assert.False(stale.IsRegistered);

        using IChatCommandRegistration current = ChatCommandRegistry.RegisterLocalChatCommand(alias);
        stale.Dispose();

        Assert.True(current.IsRegistered);
        Assert.Contains(alias, ChatCommandRegistry.LocalChatCommands, ReferenceEqualityComparer.Instance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisposingEitherEqualCrossScopeCommandKeepsTheOther(bool disposeRemote)
    {
        string owner = Guid.NewGuid().ToString("N");
        EqualMixedCommand local = new("!", "cross" + owner, owner);
        EqualMixedCommand remote = new("!", "cross" + owner, owner);
        IChatCommandRegistration localRegistration = ChatCommandRegistry.RegisterLocalChatCommand(local);
        IChatCommandRegistration remoteRegistration = ChatCommandRegistry.RegisterRemoteChatCommand(remote);

        try
        {
            (disposeRemote ? remoteRegistration : localRegistration).Dispose();

            Assert.Equal(disposeRemote, localRegistration.IsRegistered);
            Assert.Equal(!disposeRemote, remoteRegistration.IsRegistered);
            Assert.Equal(disposeRemote, ChatCommandRouter.TryRouteLocal("!cross" + owner, out _, out _));
            Assert.Equal(!disposeRemote, ChatCommandRouter.TryRouteRemote("!cross" + owner, out _, out _));
        }
        finally
        {
            localRegistration.Dispose();
            remoteRegistration.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyUnregisterOnlyFallsBackToEqualityInTheNamedScope(bool unregisterRemote)
    {
        string owner = Guid.NewGuid().ToString("N");
        EqualMixedCommand local = new("!", "legacyx" + owner, owner);
        EqualMixedCommand remote = new("!", "legacyx" + owner, owner);
        IChatCommandRegistration localRegistration = ChatCommandRegistry.RegisterLocalChatCommand(local);
        IChatCommandRegistration remoteRegistration = ChatCommandRegistry.RegisterRemoteChatCommand(remote);

        try
        {
            if (unregisterRemote)
                ChatCommandRegistry.Unregister(remote, ChatCommandRegistry.EqualityFallback.Remote);
            else
                ChatCommandRegistry.Unregister(local, ChatCommandRegistry.EqualityFallback.Local);

            Assert.Equal(unregisterRemote, localRegistration.IsRegistered);
            Assert.Equal(!unregisterRemote, remoteRegistration.IsRegistered);
        }
        finally
        {
            localRegistration.Dispose();
            remoteRegistration.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyUnregisterOfAnEqualInstanceRemovesBothHalvesOfTheMatchedMixedCommand(bool unregisterRemote)
    {
        string owner = Guid.NewGuid().ToString("N");
        EqualMixedCommand registered = new("!", "halves" + owner, owner);
        EqualMixedCommand lookalike = new("!", "halves" + owner, owner);
        IChatCommandRegistration registration = ChatCommandRegistry.RegisterMixedChatCommand(registered);
        Assert.True(ChatCommandRegistry.TryRegisterAlias(registered, "hv" + owner, out string error), error);

        try
        {
            ChatCommandRegistry.Unregister(lookalike, unregisterRemote
                ? ChatCommandRegistry.EqualityFallback.Remote
                : ChatCommandRegistry.EqualityFallback.Local);

            Assert.False(registration.IsRegistered);
            Assert.DoesNotContain(registered, ChatCommandRegistry.LocalChatCommands, ReferenceEqualityComparer.Instance);
            Assert.DoesNotContain(registered, ChatCommandRegistry.RemoteChatCommands, ReferenceEqualityComparer.Instance);
            Assert.False(ChatCommandRouter.TryRouteLocal("!halves" + owner, out _, out _));
            Assert.False(ChatCommandRouter.TryRouteRemote("!halves" + owner, out _, out _));
            Assert.False(ChatCommandRouter.TryRouteLocal("!hv" + owner, out _, out _));
        }
        finally
        {
            ChatCommandRegistry.Unregister(registered);
        }
    }

    private static void AssertRoutesLocal(string message, IChatCommand expected, string expectedArguments)
    {
        Assert.True(ChatCommandRouter.TryRouteLocal(message, out ILocalChatCommand command, out string arguments),
            $"Expected '{message}' to route locally.");
        Assert.Same(expected, command);
        Assert.Equal(expectedArguments, arguments);
    }

    private static void AssertRoutesRemote(string message, IChatCommand expected, string expectedArguments)
    {
        Assert.True(ChatCommandRouter.TryRouteRemote(message, out IRemoteChatCommand command, out string arguments),
            $"Expected '{message}' to route remotely.");
        Assert.Same(expected, command);
        Assert.Equal(expectedArguments, arguments);
    }

    private static IDisposable RegisterLocal(params TestLocalCommand[] commands)
        => new Registrations(commands.Select(ChatCommandRegistry.RegisterLocalChatCommand));

    private static IDisposable RegisterRemote(params TestRemoteCommand[] commands)
        => new Registrations(commands.Select(ChatCommandRegistry.RegisterRemoteChatCommand));

    private static IDisposable RegisterMixed(params TestMixedCommand[] commands)
        => new Registrations(commands.Select(ChatCommandRegistry.RegisterMixedChatCommand));

    private sealed class Registrations(IEnumerable<IChatCommandRegistration> registrations) : IDisposable
    {
        private readonly List<IChatCommandRegistration> registrations = registrations.ToList();

        public void Dispose()
        {
            foreach (IChatCommandRegistration registration in registrations)
                registration.Dispose();
        }
    }

    private sealed class TestLocalCommand(string prefix, string command) : ILocalChatCommand
    {
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
    }

    private sealed class TestRemoteCommand(string prefix, string command) : IRemoteChatCommand
    {
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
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

    private sealed class EqualLocalCommand(string prefix, string command, string owner) : ILocalChatCommand
    {
        public string Owner { get; } = owner;
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
        public override bool Equals(object obj) => obj is EqualLocalCommand other && other.Owner == Owner ||
                                                   obj is EqualRemoteCommand remote && remote.Owner == Owner;
        public override int GetHashCode() => Owner.GetHashCode();
    }

    private sealed class EqualRemoteCommand(string prefix, string command, string owner) : IRemoteChatCommand
    {
        public string Owner { get; } = owner;
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(ulong playerId, string arguments) { }
        public override bool Equals(object obj) => obj is EqualRemoteCommand other && other.Owner == Owner ||
                                                   obj is EqualLocalCommand local && local.Owner == Owner;
        public override int GetHashCode() => Owner.GetHashCode();
    }

    private sealed class ThrowingEqualityCommand(string prefix, string command) : ILocalChatCommand
    {
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
        public override bool Equals(object obj) => throw new InvalidOperationException("Equals called");
        public override int GetHashCode() => throw new InvalidOperationException("GetHashCode called");
    }

    private sealed class FaultyRemoteCommand(string prefix, string command) : IRemoteChatCommand
    {
        private readonly string prefix = prefix;
        public bool Throw { get; set; }
        public string Prefix => Throw ? throw new InvalidOperationException("Prefix failed") : prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(ulong playerId, string arguments) { }
    }

    private sealed class ThrowingTargetAlias(string prefix, string command) : ILocalChatCommandAlias
    {
        public ILocalChatCommand Target => throw new InvalidOperationException("Target failed");
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
    }

    private sealed class EqualMixedCommand(string prefix, string command, string owner) : IMixedChatCommand
    {
        public string Owner { get; } = owner;
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
        public void Handle(ulong playerId, string arguments) { }
        public override bool Equals(object obj) => obj is EqualMixedCommand other && other.Owner == Owner;
        public override int GetHashCode() => Owner.GetHashCode();
    }

    private sealed class SelfTargetingAlias(string prefix, string command) : ILocalChatCommandAlias
    {
        public ILocalChatCommand Target => this;
        public string Prefix { get; } = prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) { }
    }

    private sealed class PluginAlias(ILocalChatCommand target, string command) : ILocalChatCommandAlias
    {
        public ILocalChatCommand Target { get; } = target;
        public string Prefix => Target.Prefix;
        public string Command { get; } = command;
        public string Description => "description";
        public void Handle(string arguments) => Target.Handle(arguments);
    }
}
