#!/usr/bin/env bash
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
case "${1:-}" in
    build|test) command=$1; shift ;;
    *) printf 'Usage: tools/game.sh build|test [dotnet options]\n' >&2; exit 2 ;;
esac
if [[ -x "$HOME/tools/dotnet-sdk-10/dotnet" ]]; then
    export DOTNET_ROOT="$HOME/tools/dotnet-sdk-10"
    dotnet="$DOTNET_ROOT/dotnet"
else
    dotnet=$(command -v dotnet) || { printf '.NET 10 SDK not found.\n' >&2; exit 1; }
fi
export FFX_NO_STEAM=1
export FFXU_REPO_ROOT="$root"
exec "$root/tools/capped.sh" nice -n 10 "$dotnet" "$command" "$root/game/FFXU.Game.sln" --nologo "$@"
