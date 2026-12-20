#!/bin/bash
set -eu
root="$(cd "$(dirname "$0")" && pwd)"
exec dotnet run --project "$root/macOS/Compiler" -- "$root" "$@"
