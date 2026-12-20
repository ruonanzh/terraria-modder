#!/bin/bash
# Generate a fresh staging bundle. The installer owns promotion and rollback.
set -eu
umask 077
[[ $# == 4 && $1 == /* && $2 == /* && $3 == /* && $4 == /* ]] || exit 2
mkdir "$1"
mkdir -p "$1/Contents/MacOS"
cat > "$1/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>TerrariaModder</string>
<key>CFBundleIdentifier</key><string>io.github.ruonanzh.TerrariaModder</string>
<key>CFBundleName</key><string>TerrariaModder</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleVersion</key><string>1</string>
</dict></plist>
PLIST
launcher="$1/Contents/MacOS/TerrariaModder"
{
    echo '#!/bin/bash'
    printf 'runtime=%q\napp=%q\nbase=%q\n' "$2" "$3" "$4"
    hash=$(cd "$3/Contents/Resources" && shasum -a 256 Terraria.exe FNA.dll mscorlib.dll)
    printf 'hash=%q\n' "$hash"
    cat <<'LAUNCH'
export PATH=/usr/bin:/bin:/usr/sbin:/sbin
umask 077
launch() {
    cd "$app/Contents/Resources" || return 1
    shasum -a 256 -c - <<< "$hash" || return 1
    /bin/bash "$runtime/run-mac.sh" --mode player --app "$app" --data "$base/player" --mods "$base/TerrariaModder/mods"
}
log=$(mktemp "$base/launch.XXXXXXXX") && launch >"$log" 2>&1 && exit 0
message="TerrariaModder could not start. Check $app and close any running game. If Terraria moved or changed, locate it again and run install_runtime (modder).
Log: $log
$(tail -n 6 "$log")"
echo "$message" >&2
osascript - "$message" <<'ALERT'
on run args
    display alert "TerrariaModder" message (item 1 of args) as critical
end run
ALERT
exit 1
LAUNCH
} > "$launcher"
chmod 700 "$launcher"
