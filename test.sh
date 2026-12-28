#!/usr/bin/env bash
# Tests the mod without starting the game. Takes about a minute; run it before installing or releasing a build.
#
#   Tests/Unit             the mod's own logic: messages, saves, updates, menus
#   Tests/CheckReferences  everything the mod uses of the game, by reference or by name, exists in the installed version
#   Tests/AttachPatches    every patch attaches to the game's code
#
# What only shows in the running game (Unity, Steam, two machines) still has to be played.
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$repo/game-files.sh"

out="$repo/bin/Tests"
mkdir -p "$out"

echo "== Unit tests and references"
"${sdk[@]}" -v "$bepinex:/bepinex:ro" -v "$out:/out" -e THRONEFALL_DLLS=/tmp/src/lib:/game:/bepinex "$sdk_image" bash -euc "$copy_sources"'
    cp -r /repo/Tests /repo/README.md .
    dotnet test Tests/Unit/ThronefallMP.Tests.csproj -c Release -v quiet --nologo -p:WarningLevel=0 -p:RunAnalyzers=false --logger "console;verbosity=minimal"
    cp Tests/Unit/bin/Release/*/com.badwolf.thronefall_mp.dll /out/
    dotnet run --project Tests/CheckReferences -c Release -v quiet -- /out/com.badwolf.thronefall_mp.dll /game /bepinex lib
'

echo "== Patches"
"${container[@]}" --network none -v "$repo/Tests/AttachPatches:/src:ro" -v "$managed:/managed:ro" -v "$bepinex:/core:ro" \
    -v "$mmhook:/hooks/MMHOOK_Assembly-CSharp.dll:ro" -v "$out:/mod:ro" mono:6.12 bash -euc '
        mcs -nologo -out:/tmp/attach.exe /src/Program.cs
        # Mono complains at length that Unity and its own class libraries do not belong together.
        mono /tmp/attach.exe /mod/com.badwolf.thronefall_mp.dll /core /managed /hooks /mod 2>/dev/null | grep -E "^(FAILED|Harmony)"
        exit "${PIPESTATUS[0]}"
    '
echo "All tests passed."
