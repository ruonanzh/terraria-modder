#!/bin/bash
set -eo pipefail
umask 077
die() { echo "$*" >&2; exit 1; }
usage="Usage: ./run-mac.sh --app PATH/Terraria.app --data NEW_OR_LAB_DIR [--build-dir DIR] [-- HOST_ARGS...]"
root="$(cd "$(dirname "$0")" && pwd -P)"
build="$root/build/mac"
app=
data=
while (( $# )); do
    case "$1" in
        --help) echo "$usage"; exit 0 ;;
        --) shift; break ;;
        --app) app="$2" ;;
        --data) data="$2" ;;
        --build-dir) build="$2" ;;
        *) die "$usage" ;;
    esac
    (( $# >= 2 )) || die "$usage"
    shift 2
done
[[ -n "$app" && -n "$data" ]] || die "$usage"
app="$(cd "$app" && pwd -P)"
build="$(cd "$build" && pwd -P)"
bin="$app/Contents/MacOS"
res="$app/Contents/Resources"
[[ -x "$bin/Terraria.bin.osx" && -f "$res/Terraria.exe" && -d "$res/Content" ]] || die "Invalid Terraria.app"
[[ -f "$build/MintLab.exe" && -f "$build/TerrariaModder/core/TerrariaModder.Core.dll" ]] || die "Build Core and MintLab first"

# Resolve the parent before creating anything. Never adopt an existing save tree.
[[ ! -L "$data" ]] || die "Use a dedicated directory, not a symbolic link"
if [[ -d "$data" ]]; then
    data="$(cd "$data" && pwd -P)"
else
    data="$(cd "$(dirname "$data")" && pwd -P)/$(basename "$data")"
fi
official="$HOME/Library/Application Support/Terraria"
case "$data/" in
    "$app/"*|"$official/"*|"$build/"*|"$root/build/"*|*.app/*|*:* ) die "Unsafe lab path: $data" ;;
esac
state="$data/.mintlab"
mkdir -p "$data"
if [[ ! -f "$state/version" ]]; then
    [[ -z "$(ls -A "$data")" ]] || die "Choose an empty directory for a new lab"
    mkdir "$state"
    echo 1 > "$state/version"
fi
[[ "$(cat "$state/version")" == 1 ]] || die "Unknown lab format"
links="$(find "$data" -type l -print -quit)"
[[ -z "$links" ]] || die "Lab contains symbolic links"
shlock -p "$$" -f "$state/running" || die "This lab is in use"
kit=
cleanup() {
    cd "$root"
    if [[ "$kit" == "$state"/runtime.* && -d "$kit" ]]; then rm -R "$kit"; fi
    unlink "$state/running"
}
trap cleanup EXIT
mkdir -p "$state"/{home,logs,configs}
log="$(mktemp "$state/logs/host.XXXXXXXX")"
kit="$(mktemp -d "$state/runtime.XXXXXXXX")"
mac="$kit/Contents/MacOS"
resources="$kit/Contents/Resources"
mkdir -p "$mac" "$resources" "$kit/tmp"

# The bundled Mono runner selects the managed entry point by basename.
cp "$bin/Terraria.bin.osx" "$mac/MintLab.bin.osx"
cp -R "$bin/osx" "$mac/"
cp -cR "$res/Content" "$resources/" || cp -R "$res/Content" "$resources/"
cp "$res"/*.dll "$res"/*.dll.config "$res"/monoconfig "$res"/monomachineconfig "$res/Terraria.exe" "$resources/"
cp "$build/MintLab.exe" "$resources/"
cp -R "$build/TerrariaModder" "$resources/"
core="$resources/TerrariaModder/core"
ln -s "$state/logs" "$core/logs"
ln -s "$state/configs" "$core/configs"
# Storage Hub persists its character and world data next to the mod.
for dir in "$resources"/TerrariaModder/mods/*; do
    [[ -d "$dir" ]] || continue
    for folder in worlds characters; do
        persistent="$state/mod-data/$(basename "$dir")/$folder"
        mkdir -p "$persistent"
        ln -s "$persistent" "$dir/$folder"
    done
done
for name in config.ini config.json identity.json enabled-mods.json enabled-mods.client.json; do
    if [[ "$name" == enabled-mods* && -f "$core/$name" ]]; then continue; fi
    if [[ -f "$state/$name" ]]; then cp "$state/$name" "$core/"; fi
done

echo "Lab saves: $data"
echo "Host log: $log"
cd "$mac"
status=0
env -i HOME="$state/home" PATH=/usr/bin:/bin:/usr/sbin:/sbin LANG=en_US.UTF-8 \
    TMPDIR="$kit/tmp/" DYLD_LIBRARY_PATH="$mac/osx" TERM=dumb FNA_WORKAROUND_WINDOW_RESIZABLE=1 \
    MONO_PATH="$resources:$core:$core/deps" \
    "$mac/MintLab.bin.osx" "$data" "$@" >"$log" 2>&1 || status=$?
for name in config.ini config.json identity.json enabled-mods.json enabled-mods.client.json; do
    if [[ -f "$core/$name" ]]; then cp "$core/$name" "$state/"; fi
done
if (( status )); then tail -n 30 "$log" >&2; fi
exit "$status"
