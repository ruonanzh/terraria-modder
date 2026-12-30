#!/bin/bash
set -eo pipefail
umask 077
die() { echo "$*" >&2; exit 1; }
usage="Usage: ./run-mac.sh --app PATH/Terraria.app --data NEW_OR_LAB_DIR [--build-dir DIR] [--mode test|player] [--mods DIR] [-- HOST_ARGS...]"
root="$(cd "$(dirname "$0")" && pwd -P)"
build="$root/build/mac"
mode=
mods=
app=
data=
while (( $# )); do
    case "$1" in
        --help) echo "$usage"; exit 0 ;;
        --) shift; break ;;
        --mode) mode="$2" ;;
        --mods) mods="$2" ;;
        --app) app="$2" ;;
        --data) data="$2" ;;
        --build-dir) build="$2" ;;
        *) die "$usage" ;;
    esac
    (( $# >= 2 )) || die "$usage"
    shift 2
done
[[ -n "$app" && -n "$data" ]] || die "$usage"
case "$mode" in
    player) [[ "$mods" == /* ]] || die "$usage" ;;
    test|"") [[ -z "$mods" ]] || die "$usage" ;;
    *) die "$usage" ;;
esac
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
logs="$state/logs"
if [[ "$mode" == player ]]; then
    [[ ! -e "$(dirname "$data")/.updating" ]] || die "Update in progress"
elif [[ "$mode" == test ]]; then
    logs="$build/logs"
    mkdir -p "$logs"
fi
log="$(mktemp "$logs/host.XXXXXXXX")"
kit="$(mktemp -d "$state/runtime.XXXXXXXX")"
mac="$kit/Contents/MacOS"
resources="$kit/Contents/Resources"
mkdir -p "$mac" "$resources" "$kit/tmp"

check_metadata() {
    local key value
    for key in name author description version; do
        value=$(plutil -extract "$key" raw -expect string -o - "$1") || return 1
        [[ "$value" =~ [^[:space:]] ]] || return 1
    done
    [[ "$value" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[a-zA-Z0-9_.-]+)?(\+[a-zA-Z0-9_.-]+)?$ ]]
}

# Installed packages contain only the declared entry DLL, manifest and PNGs.
# Collect candidates first so that no duplicate ID wins by directory order.
stage_player_mods() {
    local dir manifest id entry invalid first candidate
    local index="$kit/candidates" target="$resources/TerrariaModder/mods"
    mkdir "$index" "$target"
    [[ ! -L "$mods" && ! -L "$(dirname "$mods")" ]] || die "Unsafe library path"
    for dir in "$mods"/*; do
        [[ -d "$dir" && ! -L "$dir" ]] || continue
        manifest="$dir/manifest.json"
        if ! invalid=$(find "$dir" ! -type d ! -type f -print -quit) ||
           [[ -n "$invalid" || ! -f "$manifest" ]] ||
           ! id=$(plutil -extract id raw -expect string -o - "$manifest") ||
           ! entry=$(plutil -extract entry_dll raw -expect string -o - "$manifest") ||
           [[ ! "$id" =~ ^[a-z0-9][a-z0-9-]*$ || ! "$entry" =~ ^[a-zA-Z0-9_.-]+\.[dD][lL][lL]$ ||
              ! -s "$dir/$entry" || -e "$dir/worlds" || -e "$dir/characters" ]] ||
           ! check_metadata "$manifest" ||
           ! invalid=$(cd "$dir" && find . -type f ! -iname '*.png' ! -path ./manifest.json ! -path "./$entry" -print -quit) ||
           [[ -n "$invalid" ]]; then
            echo "Invalid installed mod: $dir" >&2
            continue
        fi
        candidate="$index/$id"
        if [[ -f "$candidate" ]]; then
            first=$(cat "$candidate")
            echo "Duplicate mod $id: $first and $dir" >&2
            touch "$index/.$id"
        else
            printf '%s' "$dir" > "$candidate"
        fi
    done
    for candidate in "$index"/*; do
        [[ -f "$candidate" ]] || continue
        id=$(basename "$candidate")
        [[ ! -f "$index/.$id" ]] || continue
        dir=$(cat "$candidate")
        cp -R "$dir" "$target/$id"
    done
}

# The bundled Mono runner selects the managed entry point by basename.
cp "$bin/Terraria.bin.osx" "$mac/MintLab.bin.osx"
cp -R "$bin/osx" "$mac/"
cp -cR "$res/Content" "$resources/" || cp -R "$res/Content" "$resources/"
cp "$res"/*.dll "$res"/*.dll.config "$res"/monoconfig "$res"/monomachineconfig "$res/Terraria.exe" "$resources/"
cp "$build/MintLab.exe" "$resources/"
if [[ "$mode" == player ]]; then
    mkdir "$resources/TerrariaModder"
    cp -R "$build/TerrariaModder/core" "$resources/TerrariaModder/"
    stage_player_mods
else
    cp -R "$build/TerrariaModder" "$resources/"
fi
core="$resources/TerrariaModder/core"
ln -s "$logs" "$core/logs"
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
    if [[ -n "$mode" && "$name" == enabled-mods* ]]; then continue; fi
    if [[ "$name" == enabled-mods* && -f "$core/$name" ]]; then continue; fi
    if [[ -f "$state/$name" ]]; then cp "$state/$name" "$core/"; fi
done

extra=()
if [[ "$mode" == player ]]; then
    extra=(TERRARIAMODDER_MODE=player TERRARIAMODDER_SELECTION="$state/enabled-mods.client.json"
           TERRARIAMODDER_WORLDPACKS="$(dirname "$mods")/WorldPacks")
elif [[ "$mode" == test ]]; then
    extra=(TERRARIAMODDER_MODE=test TERRARIAMODDER_SELECTION="$core/enabled-mods.client.json"
           TERRARIAMODDER_WORLDPACKS="$build/TerrariaModder/WorldPacks")
fi
echo "Lab saves: $data"
echo "Host log: $log"
cd "$mac"
status=0
env -i "${extra[@]}" HOME="$state/home" PATH=/usr/bin:/bin:/usr/sbin:/sbin LANG=en_US.UTF-8 \
    TMPDIR="$kit/tmp/" DYLD_LIBRARY_PATH="$mac/osx" TERM=dumb FNA_WORKAROUND_WINDOW_RESIZABLE=1 \
    MONO_PATH="$resources:$core:$core/deps" \
    "$mac/MintLab.bin.osx" "$data" "$@" >"$log" 2>&1 || status=$?
for name in config.ini config.json identity.json enabled-mods.json enabled-mods.client.json; do
    if [[ -n "$mode" && "$name" == enabled-mods* ]]; then continue; fi
    if [[ -f "$core/$name" ]]; then cp "$core/$name" "$state/"; fi
done
if (( status )); then tail -n 30 "$log" >&2; fi
exit "$status"
