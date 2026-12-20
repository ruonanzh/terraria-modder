#!/bin/bash
set -eu
root="$(cd "$(dirname "$0")/.." && pwd)"
scratch="$(mktemp -d)"
trap 'rm -rf "$scratch"' EXIT
cd "$scratch"

# Select the SDK from the caller's directory, as build-mac.sh does.
tested=0
for version in $(dotnet --list-sdks | awk '{print $1}'); do
    major=${version%%.*}
    if (( major < 8 )); then continue; fi
    printf '{"sdk":{"version":"%s","rollForward":"disable"}}\n' "$version" > global.json
    actual=$(dotnet msbuild "$root/macOS/Compiler/Build.csproj" -getProperty:TargetFramework)
    if [[ "$actual" != "net$major.0" ]]; then
        echo "SDK $version expected net$major.0, got $actual" >&2
        exit 1
    fi
    "$root/build-mac.sh" --help | grep 'Usage: ./build-mac.sh'
    echo "PASS SDK $version ($actual)"
    tested=1
done
test "$tested" = 1

# Simulate an unsupported SDK without installing it.
if dotnet msbuild "$root/macOS/Compiler/Build.csproj" -t:PrepareForBuild -p:NETCoreSdkVersion=7.0.410 > old-sdk.log 2>&1; then
    echo "Expected SDK 7 to be rejected" >&2
    exit 1
fi
grep -F 'Requires .NET SDK 8 or later' old-sdk.log
