#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
scratch=$(mktemp -d)
trap 'rm -rf "$scratch"' EXIT
base="$(cd "$scratch" && pwd -P)/玩家 home"
app="$base/Game.app"
res="$app/Contents/Resources"
bin="$app/Contents/MacOS"
runtime="$base/runtime/mac"
build="$runtime/build/mac"
core="$build/TerrariaModder/core"
mods="$base/TerrariaModder/mods"
mkdir -p "$bin/osx" "$res/Content" "$core" "$mods" "$build/logs"
touch "$res"/{FNA.dll,mscorlib.dll,FNA.dll.config,monoconfig,monomachineconfig,Terraria.exe} "$build/MintLab.exe" "$core/TerrariaModder.Core.dll"
cp run-mac.sh "$runtime/"
cat > "$bin/Terraria.bin.osx" <<'MOCK'
#!/bin/bash
set -eu
cd ../Resources/TerrariaModder
case "${TERRARIAMODDER_MODE:-}" in
    player)
        [[ "$(ls mods)" == mint && -f mods/mint/Item.dll ]] || exit 2
        [[ "$TERRARIAMODDER_SELECTION" == "$1/.mintlab/enabled-mods.client.json" ]]
        [[ ! -e core/enabled-mods.client.json ]]
        echo "worlds: ${TERRARIAMODDER_WORLDPACKS:-missing} $(cat "$TERRARIAMODDER_WORLDPACKS/lake/world.wld")"
        [[ ! -e "$1/Worlds" ]]
        echo '[]' > "$TERRARIAMODDER_SELECTION"
        echo stale > core/enabled-mods.client.json ;;
    test)
        [[ -f "$TERRARIAMODDER_SELECTION" ]]
        echo "worlds: ${TERRARIAMODDER_WORLDPACKS:-missing} $(cat "$TERRARIAMODDER_WORLDPACKS/lake/world.wld")"
        echo test-log ;;
    "") [[ -z "${TERRARIAMODDER_WORLDPACKS:-}" ]]; echo legacy ;;
    *) exit 1 ;;
esac
MOCK
chmod +x "$bin/Terraria.bin.osx"
install_sample() {
    mkdir "$mods/$1"
    echo '{"id":"'"$2"'","entry_dll":"Item.dll","name":"Item","version":"1.0.0","author":"A","description":"B"}' > "$mods/$1/manifest.json"
    echo sample > "$mods/$1/Item.dll"
}
install_sample "我的 mod" mint
install_sample a dup
install_sample b dup
install_sample linked symlink
ln -s / "$mods/linked/assets"
install_sample extra unknown
touch "$mods/extra/X.dll"
install_sample .previous-old mint
mkdir -p "$base/TerrariaModder/WorldPacks/lake" "$build/TerrariaModder/WorldPacks/lake"
echo player > "$base/TerrariaModder/WorldPacks/lake/world.wld"
echo test > "$build/TerrariaModder/WorldPacks/lake/world.wld"
bundle="$base/TerrariaModder.app"
bash macOS/create-player-app.sh "$bundle" "$runtime" "$app" "$base"
plutil -lint "$bundle/Contents/Info.plist"
for i in 1 2; do
    PATH=/usr/bin:/bin:/usr/sbin:/sbin "$bundle/Contents/MacOS/TerrariaModder"
    [[ "$(cat "$base/player/.mintlab/enabled-mods.client.json")" == '[]' ]]
done
grep -F "worlds: $base/TerrariaModder/WorldPacks player" "$base"/player/.mintlab/logs/host.*
grep -F "Duplicate mod dup:" "$base"/launch.*
mkdir "$base/.updating"
if bash "$runtime/run-mac.sh" --mode player --app "$app" --data "$base/player" --mods "$mods"; then exit 1; fi
rmdir "$base/.updating"
[[ ! -e "$base/player/.mintlab/running" ]]
install_sample invalid broken
echo '{"id":"broken","entry_dll":"Item.dll"}' > "$mods/invalid/manifest.json"
bash "$runtime/run-mac.sh" --mode player --app "$app" --data "$base/player" --mods "$mods"
touch "$core/enabled-mods.client.json"
bash "$runtime/run-mac.sh" --mode test --app "$app" --data "$base/test"
grep -F "worlds: $build/TerrariaModder/WorldPacks test" "$build"/logs/host.*
grep test-log "$build"/logs/host.*
bash "$runtime/run-mac.sh" --app "$app" --data "$base/manual"
grep legacy "$base/manual"/.mintlab/logs/host.*
