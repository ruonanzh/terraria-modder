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
