using System;
using System.Collections.Generic;
using System.Reflection;

namespace ZeepSDK.Crashlytics;

/// <summary>
/// Attributes stack frames to the assemblies that declare their methods.
/// </summary>
internal static class StackFrameAssemblies
{
    /// <summary>
    /// Adds the declaring assembly of each frame's method to <paramref name="assemblies"/>.
    /// A frame is a method name such as <c>Namespace.Type.Method(Args)</c>; trailing segments are
    /// stripped until a type resolves through <see cref="Type.GetType(string)"/>, so only types visible
    /// to this assembly (its own and the core library) are found. Unresolvable frames are skipped.
    /// </summary>
    public static void Collect(IEnumerable<string> methods, ISet<Assembly> assemblies)
    {
        foreach (string method in methods)
        {
            if (string.IsNullOrEmpty(method))
                continue;

            int parameterListIndex = method.LastIndexOf('(');
            string sub = parameterListIndex > 0 ? method[..parameterListIndex] : method;
            int index;
            while ((index = sub.LastIndexOf('.')) != -1)
            {
                sub = sub[..index];
                Type foundType = Type.GetType(sub);
                if (foundType == null) continue;
                assemblies.Add(foundType.Assembly);
                break;
            }
        }
    }
}
