#!/usr/bin/env bash
# Builds the mod on Linux in a .NET container, against the DLLs of the installed game.
#
#   ./build.sh            build only, result in bin/Release/
#   ./build.sh --install  build, then copy the DLL into the game (refuses while the game runs)
#
# The game's DLLs are mounted read-only and copied inside the container, so they never land in this repository.
# Set THRONEFALL_DIR if the game is somewhere else, and BUILD_CPUS to limit the build to that many cores.
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$repo/game-files.sh"

out="$repo/bin/Release"
mkdir -p "$out"

"${sdk[@]}" -v "$out:/out" "$sdk_image" bash -euc "$copy_sources"'
    dotnet build Main/ThronefallMP.csproj -c Release -v minimal -o /tmp/build
    cp /tmp/build/com.badwolf.thronefall_mp.* /out/
'

echo "Built $out/$dll"
sha256sum "$out/$dll"

if [[ "${1:-}" == "--install" ]]; then
    if ps -eo args | grep -i '[t]hronefall\.exe' >/dev/null; then
        echo "Thronefall is running: close it, then run this again. Nothing was installed." >&2
        exit 1
    fi
    target="$game/BepInEx/plugins/ThronefallMultiplayer"
    mkdir -p "$target"
    cp "$out/$dll" "$target/$dll"
    echo "Installed to $target"
fi
