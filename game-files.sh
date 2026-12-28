# Sourced by build.sh and test.sh: finds the installed game and what the mod is built against.
#
# MMHOOK is taken from the game folder, so the hooks match the installed game version. BepInEx must have run once for it to
# exist. LighterPatcher trims it to the hooks the installed mods use and keeps the full one as .backup; at launch it trims
# again from that when a mod needs other hooks, so the full one is right to build against.
#
# Set THRONEFALL_DIR if the game is somewhere else.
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
bepinex="$game/BepInEx/core"
mmhook="$game/BepInEx/plugins/MMHOOK/MMHOOK_Assembly-CSharp.dll"
[[ -f "$mmhook.backup" ]] && mmhook="$mmhook.backup"
[[ -f "$managed/Assembly-CSharp.dll" ]] || { echo "No Assembly-CSharp.dll under $game" >&2; exit 1; }
[[ -f "$mmhook" ]] || { echo "No $mmhook: start the game once with BepInEx" >&2; exit 1; }

sdk_image="mcr.microsoft.com/dotnet/sdk:10.0"
dll="com.badwolf.thronefall_mp.dll"
cache="${XDG_CACHE_HOME:-$HOME/.cache}/thronefall-mp-nuget"
mkdir -p "$cache"

# label=disable: SELinux would otherwise block the mounts, and relabelling the game folder is not ours to do.
container=(docker run --rm "--cpus=${BUILD_CPUS:-0}" --security-opt label=disable --user "$(id -u):$(id -g)"
    -e HOME=/tmp/home)
sdk=("${container[@]}" -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 -e NUGET_PACKAGES=/nuget
    -v "$repo:/repo:ro" -v "$managed:/game:ro" -v "$mmhook:/mmhook.dll:ro" -v "$cache:/nuget")

# Run inside the container: the sources and the DLLs they refer to, in /tmp/src.
copy_sources='
    mkdir -p /tmp/home /tmp/src/lib
    cp -r /repo/Main /repo/NuGet.Config /tmp/src/
    rm -rf /tmp/src/Main/bin /tmp/src/Main/obj
    cd /tmp/src
    for path in $(sed -n "s/.*<HintPath>\.\.\\\\lib\\\\\(.*\)<\/HintPath>.*/\1/p" Main/ThronefallMP.csproj); do
        [ "$path" = MMHOOK_Assembly-CSharp.dll ] || cp "/game/$path" lib/
    done
    cp /mmhook.dll lib/MMHOOK_Assembly-CSharp.dll
'
