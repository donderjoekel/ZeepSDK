using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using JetBrains.Annotations;
using MoonSharp.Interpreter;
using ZeepSDK.ChatCommands;
using ZeepSDK.Scripting.ZUA;
using ZeepSDK.Scripting.ZUA.Commands;
using ZeepSDK.Utilities;

namespace ZeepSDK.Scripting;

/// <summary>
/// 
/// </summary>
[PublicAPI]
public static class ScriptingApi
{
    private static readonly ManualLogSource logger = LoggerFactory.GetLogger(typeof(Zua));
    private static readonly Dictionary<string, Zua> loadedScripts =
        new(StringComparer.OrdinalIgnoreCase);
    private static LuaScriptIndex scriptIndex;

    internal static void Initialize()
    {
        ChatCommandApi.RegisterLocalChatCommand<ZuaLoadCommand>();
        ChatCommandApi.RegisterLocalChatCommand<ZuaUnloadCommand>();
        ChatCommandApi.RegisterLocalChatCommand<ZuaReloadCommand>();
        
        Script.WarmUp();
        Script.GlobalOptions.CustomConverters.SetClrToScriptCustomConversion<ulong>(
            (_, value) => DynValue.NewString(value.ToString()));
        Script.GlobalOptions.CustomConverters.SetScriptToClrCustomConversion(DataType.String, typeof(ulong),
            value =>
            {
                if (ulong.TryParse(value.String, out ulong result))
                    return result;
                throw new InvalidCastException($"Cannot convert string to ulong; {value.String}");
            });
    }

    internal static void Shutdown()
    {
        foreach (Zua zua in loadedScripts.Values.ToArray())
            zua.Unload();
        loadedScripts.Clear();
        scriptIndex = null;
    }

    /// <summary>
    /// Calls a Lua function by name with the specified arguments on all loaded scripts
    /// </summary>
    /// <param name="name">The name of the function to call</param>
    /// <param name="args">The arguments to pass to the lua function</param>
    public static void CallFunction(string name, params object[] args)
    {
        foreach (KeyValuePair<string, Zua> kvp in loadedScripts)
        {
            kvp.Value.CallFunction(name, args);
        }
    }

    /// <summary>
    /// Registers a function into the cache for new scripts and injects it into all loaded scripts
    /// </summary>
    public static void RegisterFunction<TFunction>()
        where TFunction : ILuaFunction, new()
    {
        ZuaFunctionCache.CacheFunction<TFunction>();
        
        foreach ((string _, Zua zua) in loadedScripts)
        {
            zua.RegisterFunction<TFunction>();
        }
    }

    /// <summary>
    /// Registers a type into the lua userdata system
    /// </summary>
    public static void RegisterType<TType>()
    {
        if (UserData.IsTypeRegistered(typeof(TType)))
        {
            logger.LogInfo($"Type '{typeof(TType).FullName}' is already registered. Skipping.");
            return;
        }

        try
        {
            UserData.RegisterType<TType>();
            logger.LogInfo($"Successfully registered type '{typeof(TType).FullName}'.");
        }
        catch (Exception e)
        {
            logger.LogError($"Error registering type '{typeof(TType).FullName}': {e.Message}");
            logger.LogError(e);
        }
    }

    /// <summary>
    /// Registers an event into the cache for new scripts and injects it into all loaded scripts
    /// </summary>
    public static void RegisterEvent<TEvent>()
        where TEvent : ILuaEvent, new()
    {
        ZuaEventCache.CacheEvent<TEvent>();
        
        foreach ((string _, Zua zua) in loadedScripts)
        {
            zua.RegisterEvent<TEvent>();
        }
    }

    /// <summary>
    /// Loads a lua script by absolute path
    /// </summary>
    /// <param name="filePath">The path to the lua script</param>
    /// <returns>Zua instance if successful, null if either already loaded, or an error occured</returns>
    public static Zua LoadLuaByPath(string filePath)
    {
        string canonicalPath;
        try
        {
            canonicalPath = LuaScriptIndex.CanonicalizePath(filePath);
        }
        catch (Exception ex)
        {
            logger.LogError($"Invalid Lua script path: {ex.Message}");
            return null;
        }

        if (loadedScripts.ContainsKey(canonicalPath))
        {
            logger.LogError($"This script has already been loaded '{canonicalPath}'");
            return null;
        }

        try
        {
            Zua zua = Zua.LoadLuaByPath(canonicalPath);
            loadedScripts.Add(canonicalPath, zua);
            return zua;
        }
        catch (SyntaxErrorException ex)
        {
            logger.LogError($"An error occured trying to load a lua script. {ex.DecoratedMessage}");
            return null;
        }
        catch (FileNotFoundException ex)
        {
            logger.LogError(ex.Message);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogError($"An error occured trying to load a lua script.");
            logger.LogError(ex);
            return null;
        }
    }

    /// <summary>
    /// Loads a lua script by name, searching for a matching file in the plugins folder
    /// </summary>
    /// <param name="name">The name of the file to search for, excluding the extension</param>
    /// <returns>Zua instance if successful, null if either already loaded, or an error occured</returns>
    public static Zua LoadLuaByName(string name)
    {
        RefreshLuaScriptIndex();
        if (scriptIndex == null)
            return null;
        if (scriptIndex.TryResolve(name, out string path, out string error))
            return LoadLuaByPath(path);

        logger.LogError(error);
        return null;
    }

    /// <summary>
    /// Unloads a lua script by absolute path
    /// </summary>
    /// <param name="path">The absolute path to the lua script</param>
    public static bool UnloadLuaByPath(string path)
    {
        string canonicalPath;
        try
        {
            canonicalPath = LuaScriptIndex.CanonicalizePath(path);
        }
        catch (Exception ex)
        {
            logger.LogError($"Invalid Lua script path: {ex.Message}");
            return false;
        }

        if (loadedScripts.TryGetValue(canonicalPath, out Zua zua))
        {
            zua.Unload();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Unloads a lua script by name, searching the loaded scripts in the plugins folder
    /// </summary>
    /// <param name="name">The name of the file to search for, excluding the extension</param>
    public static bool UnloadLuaByName(string name)
    {
        List<string> matches = FindLoadedByName(name);

        if (matches == null)
        {
            logger.LogError("Lua script name must be a literal filename without a path.");
            return false;
        }

        if (matches.Count == 0)
        {
            logger.LogError($"No loaded Lua script named '{name}' was found.");
            return false;
        }

        if (matches.Count > 1)
        {
            logger.LogError($"Lua script name '{name}' is ambiguous.");
            return false;
        }

        return UnloadLuaByPath(matches[0]);
    }

    /// <summary>
    /// Reloads a lua script by name, preferring the path in the plugins folder it is
    /// already loaded from
    /// </summary>
    /// <param name="name">The name of the file to search for, excluding the extension</param>
    public static bool ReloadLuaByName(string name)
    {
        List<string> matches = FindLoadedByName(name);

        if (matches == null)
        {
            logger.LogError("Lua script name must be a literal filename without a path.");
            return false;
        }

        if (matches.Count > 1)
        {
            logger.LogError($"Lua script name '{name}' is ambiguous.");
            return false;
        }

        if (matches.Count == 0)
            return LoadLuaByName(name) != null;

        string path = matches[0];
        UnloadLuaByPath(path);

        if (File.Exists(path))
            return LoadLuaByPath(path) != null;

        return LoadLuaByName(name) != null;
    }

    /// <summary>
    /// Every path of a loaded script in the plugins folder whose file name matches, or
    /// null when the name itself cannot be used. Scripts loaded from elsewhere, which
    /// only a mod can do, are left out: loading by name cannot reach them, so unloading
    /// by name would be a one way door.
    /// </summary>
    private static List<string> FindLoadedByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            !string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal) ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return null;
        }

        return loadedScripts.Keys
            .Where(IsInPluginPath)
            .Where(x => string.Equals(
                Path.GetFileNameWithoutExtension(x), name, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static bool IsInPluginPath(string canonicalPath)
    {
        string root;
        try
        {
            root = Path.GetFullPath(Paths.PluginPath);
        }
        catch (Exception)
        {
            return false;
        }

        if (root[root.Length - 1] != Path.DirectorySeparatorChar)
            root += Path.DirectorySeparatorChar;

        return canonicalPath.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Rebuilds the cached index used by name-based Lua load and unload operations.
    /// Call this after adding, removing, or renaming Lua files at runtime.
    /// </summary>
    public static void RefreshLuaScriptIndex()
    {
        try
        {
            scriptIndex ??= new LuaScriptIndex(Paths.PluginPath);
            scriptIndex.Refresh();
        }
        catch (Exception ex)
        {
            scriptIndex = null;
            logger.LogError($"Failed to refresh Lua script index: {ex}");
        }
    }

    internal static void UnloadZua(Zua zua)
    {
        (string path, Zua existingZua) = loadedScripts.FirstOrDefault(x => x.Value == zua);
        if (existingZua != null && existingZua == zua)
        {
            loadedScripts.Remove(path);
        }
    }
}
