using System.Collections.Generic;
using System.Reflection;
using Xunit;
using ZeepSDK.Crashlytics;

namespace ZeepSDK.Tests;

public class StackFrameAssembliesTests
{
    private static readonly Assembly CoreLibrary = typeof(string).Assembly;
    private static readonly Assembly ThisAssembly = typeof(StackFrameAssembliesTests).Assembly;

    private static HashSet<Assembly> Collect(params string[] methods)
    {
        HashSet<Assembly> assemblies = [];
        StackFrameAssemblies.Collect(methods, assemblies);
        return assemblies;
    }

    [Fact]
    public void ResolvesDeclaringTypeOfFrame()
    {
        Assert.Equal([CoreLibrary], Collect("System.String.Concat(System.String a, System.String b)"));
    }

    [Fact]
    public void ResolvesTypesFromTheDeclaringAssembly()
    {
        Assert.Equal([ThisAssembly], Collect("ZeepSDK.Tests.StackFrameAssembliesTests.Collect(System.String[] methods)"));
    }

    [Fact]
    public void ResolvesNestedTypes()
    {
        Assert.Equal([ThisAssembly], Collect("ZeepSDK.Tests.StackFrameAssembliesTests+Nested.Run()"));
    }

    [Fact]
    public void IgnoresDotsInsideTheParameterList()
    {
        Assert.Equal(
            [CoreLibrary],
            Collect("System.String.Join(System.String separator, System.Collections.Generic.IEnumerable`1 values)"));
    }

    [Fact]
    public void WalksUpUntilATypeResolves()
    {
        Assert.Equal([CoreLibrary], Collect("System.String.NotAType.Method()"));
    }

    [Fact]
    public void FramesWithoutParameterListAreSupported()
    {
        Assert.Equal([CoreLibrary], Collect("System.String.Concat"));
    }

    [Fact]
    public void SkipsEmptyAndUnresolvableFrames()
    {
        Assert.Empty(Collect(null, "", "Method()", "(System.String.Concat)", "Unknown.Namespace.Type.Method()"));
    }

    [Fact]
    public void DeduplicatesAssemblies()
    {
        HashSet<Assembly> assemblies = Collect(
            "System.String.Concat()",
            "System.Int32.Parse(System.String s)",
            "ZeepSDK.Tests.StackFrameAssembliesTests.Collect()");

        Assert.Equal(2, assemblies.Count);
        Assert.Contains(CoreLibrary, assemblies);
        Assert.Contains(ThisAssembly, assemblies);
    }

    private static class Nested
    {
    }
}
