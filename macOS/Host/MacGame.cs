// Offline client for a private, disposable copy of the user's Mac game.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Initializers;
using Terraria.Localization;
using Terraria.Social;
using TerrariaModder.Core;
using GameMain = Terraria.Main;

internal static class Entry
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0) throw new ArgumentException("Use run-mac.sh with a dedicated lab directory.");
            string data = Path.GetFullPath(args[0]);
            if (File.ReadAllText(Path.Combine(data, ".mintlab", "version")).Trim() != "1")
                throw new InvalidDataException("Invalid lab directory");
            var game = typeof(Terraria.Program).Assembly;
            Directory.SetCurrentDirectory(Path.GetDirectoryName(game.Location));
            AppDomain.CurrentDomain.AssemblyResolve += (_, request) => Resolve(game, request);
            Terraria.Program.SavePath = data;
            ThreadPool.SetMinThreads(8, 8);
            Console.WriteLine($"Offline Mac client: {game.FullName}, saves: {data}");
            Run(args);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static Assembly Resolve(Assembly game, ResolveEventArgs request)
    {
        string file = new AssemblyName(request.Name).Name + ".dll";
        var core = Path.Combine(Path.GetDirectoryName(game.Location), "TerrariaModder", "core");
        if (file == "TerrariaModder.Core.dll") return Assembly.LoadFrom(Path.Combine(core, file));
        if (file == "0Harmony.dll") return Assembly.LoadFrom(Path.Combine(core, "deps", file));

        var resource = Array.Find(game.GetManifestResourceNames(),
            name => name.EndsWith("." + file, StringComparison.OrdinalIgnoreCase) || name == file);
        if (resource == null) return null;
        using (var input = game.GetManifestResourceStream(resource))
        using (var bytes = new MemoryStream())
        {
            input.CopyTo(bytes);
            return Assembly.Load(bytes.ToArray());
        }
    }

    // Resolve the game's embedded dependencies before Mono loads the client types.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string[] args)
    {
        LanguageManager.Instance.SetLanguage(GameCulture.DefaultCulture);
        using (var game = new MacGame(args))
        {
            Lang.InitializeLegacyLocalization();
            SocialAPI.Initialize(SocialMode.None);
            try
            {
                LaunchInitializer.LoadParameters(game);
                GameMain.OnEnginePreload += Terraria.Program.StartForceLoad;
                PluginLoader.LoadPlugins();
                try { game.Run(); }
                finally { PluginLoader.OnShutdown(); }
            }
            finally { SocialAPI.Shutdown(); }
        }
    }
}

internal sealed partial class MacGame : GameMain
{
    private readonly string[] _args;
    private int _frames;
    private bool _exiting;

    public MacGame(string[] args) { _args = args; }

    protected override void Initialize()
    {
        base.Initialize();
        PluginLoader.OnGameReady();
    }

    protected override void LoadContent()
    {
        base.LoadContent();
        PluginLoader.OnContentLoaded();
        if (Environment.GetEnvironmentVariable("TERRARIAMODDER_MODE") == "test")
        {
            foreach (var mod in PluginLoader.Mods)
                Console.WriteLine($"MINT_MOD {mod.Manifest.Id} {mod.Manifest.Version} {mod.State}");
            Console.WriteLine("MINT_END");
        }
    }

    protected override void Update(GameTime time)
    {
        if (++_frames == 1) PluginLoader.OnFirstUpdate();
        base.Update(time);
        if (_exiting || showSplash || _frames < 30) return;
        if (_args.Length == 2 && _args[1] == "--smoke-test")
        {
            foreach (var mod in PluginLoader.Mods)
                if (mod.State != ModState.Loaded && mod.State != ModState.Disabled)
                    throw new InvalidOperationException($"Mod {mod.Manifest.Id}: {mod.State}");
            Console.WriteLine($"Client ready: {GraphicsDevice.Viewport.Width}x{GraphicsDevice.Viewport.Height}, mods: {PluginLoader.Mods.Count}");
            _exiting = true;
            Exit();
            return;
        }
        RunChecks(_args);
    }

    // Inert unless built with the optional integration test source.
    partial void RunChecks(string[] args);
}
