# macOS offline client

Tested on Apple Silicon with the Steam build of Terraria 1.4.6.2 (27049944),
FNA 26.3 and .NET SDKs 8.0.428, 9.0.321 and 10.0.405. Use your own local game installation.
This is an experimental single-player build. Steam, multiplayer, Workshop
and cloud saves are outside the tested path.

## Build and launch

Install the .NET SDK 8 or later. Run `dotnet --version` in the directory
where you invoke the build to check which SDK is selected. The build tool
targets that SDK's major version and uses its bundled Roslyn compiler.
The host, Core and mods still compile against the installed game and FNA.

Run from the repository root. Change `app` if Steam uses another library.

```sh
app="$HOME/Library/Application Support/Steam/steamapps/common/Terraria/Terraria.app"
data="$HOME/Library/Application Support/TerrariaModder-Lab"
./build-mac.sh --app "$app" --mod src/SkipIntro
./run-mac.sh --app "$app" --data "$data" -- --smoke-test
./run-mac.sh --app "$app" --data "$data"
```

Use an empty or new directory for the first launch. The launcher creates a
private data directory with a `.mintlab/version` marker. It rejects the
normal player directory and symbolic links. Reuse the same lab directory
to keep progress. The smoke test closes the client after the splash screen.
Check the host and Core logs under `.mintlab/logs/` for errors.

The build fetches [Lib.Harmony 2.4.2](https://www.nuget.org/packages/Lib.Harmony/2.4.2)
from NuGet and verifies its SHA-256. For offline builds pass
`--harmony /path/to/lib.harmony.2.4.2.nupkg`. The Windows project keeps its
existing XNA references. No Windows launcher is required on macOS.

Repeat `--mod DIR` for each trusted source directory. Each directory needs
`manifest.json`, C# sources and any referenced assets. A build replaces
`build/mac/`. Only the selected mods are included. Compiling a mod does not
establish that all its features work on macOS. Mods run with your user
permissions. Keep private data out of the runtime copy.

The runner uses a temporary copy of the game and its bundled Mono runtime.
It keeps saves in the lab directory, Core logs and settings under `.mintlab/`,
and per-mod `worlds/` and `characters/` data under `.mintlab/mod-data/`.
Other files created inside the temporary game copy disappear on exit.
Never put original saves in the lab. Keep a separate backup of all save data.
Do not redistribute the copied game or dependencies as part of a mod.

## Development

Run `bash tests/mac-sdk.sh` to check each installed SDK version 8 or later.

The default host in `Host/` calls the Core lifecycle in the offline client.
For a test build, copy the host to a scratch directory and add the other
part of `MacGame` with a `partial void RunChecks(string[] args)` implementation.
Pass that directory via `--host DIR`. The runner passes the canonical lab
path as the first argument. Additional arguments follow `--`.
Wait for the game's save completion callback before loading another world.

## Installed player and isolated tests

For a staged deployment, copy `run-mac.sh`, `build/mac/MintLab.exe` and
`build/mac/TerrariaModder/core/` under the stable runtime directory. Keep
their relative paths. Supply absolute paths to the bundle generator.

```sh
bash macOS/create-player-app.sh "$staging/TerrariaModder.app" "$runtime" "$app" "$userRoot"
```

The generator requires a new bundle path. The installer promotes the bundle
after validation. Launch checks Terraria.exe, FNA.dll and mscorlib.dll
against their deployment hashes. Check `launch.*` under the user root for
startup errors and skipped installations. The app uses the system shell
and the game's Mono runtime. It needs no SDK or source checkout.

The app runs `--mode player` with saves under `player/`. It scans
`TerrariaModder/mods/` for unpacked installations with one declared DLL,
a manifest and optional PNG files. These checks establish package structure
only. Install code from trusted sources. F6 saves the next launch selection
directly to `player/.mintlab/enabled-mods.client.json`.

### World presets

Place templates under `TerrariaModder/WorldPacks/<project>/<world-id>.wld`
beside the `mods/` directory. World presets need no mod DLL or F6 selection.
Use the player app, select a single-player character and open **World Presets**
on the world selection screen. Choose **Create World**, enter a name and
submit it. The game adds a new save under `player/Worlds/`. Repeated imports
use distinct display names and exploration maps. Updating or removing a
template preserves previously created worlds. Steam starts the original
game with its own saves.

The test launcher reads templates only from
`<build-dir>/TerrariaModder/WorldPacks/`. Manual lab launches do not load
the player's library. Run `dotnet run --project tests/Selection` to check
template discovery and duplicate names.

For isolated tests pass `--mode test`, a separate `--data` path and a
`--build-dir` containing the test mods and `TerrariaModder/core/enabled-mods.client.json`.
Read per-mod host records from `logs/host.*` under that build directory.
Omitting the mode preserves manual lab behavior. Run `bash tests/mac-player.sh`
for a local launcher test with a mock game executable.
