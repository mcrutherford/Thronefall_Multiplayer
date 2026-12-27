#!/usr/bin/env bash
# Builds the mod on Linux in a .NET container, against the DLLs of the installed game.
#
#   ./build.sh            build only, result in bin/Release/
#   ./build.sh --install  build, then copy the DLL into the game (refuses while the game runs)
#
# The game's DLLs are mounted read-only and copied inside the container, so they never land in this repository.
# MMHOOK is taken from the game folder too, so the hooks match the installed game version. BepInEx must have run once for
# it to exist. LighterPatcher trims it to the hooks the installed mods use and keeps the full one as .backup; at launch it
# trims again from that when a mod needs other hooks, so the full one is right to build against.
#
# Set THRONEFALL_DIR if the game is somewhere else, and BUILD_CPUS to limit the build to that many cores.
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
image="mcr.microsoft.com/dotnet/sdk:10.0"
dll="com.badwolf.thronefall_mp.dll"
cache="${XDG_CACHE_HOME:-$HOME/.cache}/thronefall-mp-nuget"

if [[ -z "${THRONEFALL_DIR:-}" ]]; then
    for candidate in \
        "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/common/Thronefall" \
        "$HOME/.local/share/Steam/steamapps/common/Thronefall"; do
        if [[ -f "$candidate/winhttp.dll" ]]; then
            THRONEFALL_DIR="$candidate"
            break
        fi
    done
fi

game="${THRONEFALL_DIR:?Thronefall with BepInEx not found, set THRONEFALL_DIR}"
managed="$(find "$game" -maxdepth 2 -type d -name Managed -print -quit)"
mmhook="$game/BepInEx/plugins/MMHOOK/MMHOOK_Assembly-CSharp.dll"
[[ -f "$mmhook.backup" ]] && mmhook="$mmhook.backup"
[[ -f "$managed/Assembly-CSharp.dll" ]] || { echo "No Assembly-CSharp.dll under $game" >&2; exit 1; }
[[ -f "$mmhook" ]] || { echo "No $mmhook: start the game once with BepInEx" >&2; exit 1; }

out="$repo/bin/Release"
mkdir -p "$out" "$cache"

# label=disable: SELinux would otherwise block the mounts, and relabelling the game folder is not ours to do.
docker run --rm --cpus="${BUILD_CPUS:-0}" --security-opt label=disable --user "$(id -u):$(id -g)" \
    -e HOME=/tmp/home -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 -e NUGET_PACKAGES=/nuget \
    -v "$repo:/repo:ro" -v "$managed:/game:ro" -v "$mmhook:/mmhook.dll:ro" -v "$cache:/nuget" -v "$out:/out" \
    "$image" bash -euc '
        mkdir -p /tmp/home /tmp/src/lib
        cp -r /repo/Main /repo/NuGet.Config /tmp/src/
        rm -rf /tmp/src/Main/bin /tmp/src/Main/obj
        cd /tmp/src
        for path in $(sed -n "s/.*<HintPath>\.\.\\\\lib\\\\\(.*\)<\/HintPath>.*/\1/p" Main/ThronefallMP.csproj); do
            [ "$path" = MMHOOK_Assembly-CSharp.dll ] || cp "/game/$path" lib/
        done
        cp /mmhook.dll lib/MMHOOK_Assembly-CSharp.dll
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
