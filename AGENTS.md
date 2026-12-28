# Working on this mod

A BepInEx 5 plugin (C#) that adds co-op to Thronefall. BadWolf wrote it, Bemno and others kept it alive, and
`mcrutherford/Thronefall_Multiplayer` is the fork this file describes. Work goes directly on `main`.

## Commands

| | |
|---|---|
| `./test.sh` | Builds the mod and tests it without starting the game. Run it before every commit. |
| `./build.sh` | Builds `bin/Release/com.badwolf.thronefall_mp.dll`. |
| `./build.sh --install` | Also copies it into the game, unless the game is running. |

Both need Docker and an installed game in which BepInEx has run once; `THRONEFALL_DIR` points to a game in another place.
`test.sh` has three parts:

- `Tests/Unit`: what the mod does without the game (messages, saves, updates, menu navigation).
- `Tests/CheckReferences`: everything the mod uses of the game exists in the installed version, also the names in
  `Traverse.Create(x).Field<T>("name")`. Keep those names literal, right in the call, or this test cannot see them. It
  also reports when the game has changed a method we have our own version of. Replacing hooks are found by themselves; add
  other copies to `copied-methods.txt` by hand.
- `Tests/AttachPatches`: every patch attaches to the game's real code, in the order the plugin uses, and every method of the
  mod compiles with the game's files. `PlayerMovementPatch` needs Unity and is left out.

What only shows in the running game (Unity, Steam, two machines) has to be played.

## How it works

- **The host decides.** It runs the enemies, the gold, the nights and the victory. The others show what it says and send
  requests. Every machine has a pawn for every player.
- **Gold and energy cores** are shared and live in `GlobalData`. A client keeps what it has spent and the host has not yet
  confirmed apart from that.
- **Perks and mutators are shared, a weapon belongs to one player** (`Player.Weapon`).
- **`Identifier`** numbers players, enemies, units, buildings and build slots the same way on all machines. The host hands
  out the enemies' numbers (`EnemyIds`); the rest follows the order in the level (`BuildingIds`). Something without one
  exists on its own machine only.
- **`LevelLoadQueue`** holds messages about a level back until this machine has loaded it.

| Folder | |
|---|---|
| `Main/Network` | Lobby, connection, sending and receiving (`Network*.cs`), saves and progress of a group, updates |
| `Main/Network/Packets` | One class per message |
| `Main/Network/Handlers` | What happens when a message arrives |
| `Main/Network/Sync` | State that is sent again whenever it changes: positions, health, paths, input, gold, level |
| `Main/Patches` | Changes to the game's own methods, one file per class or subject |
| `Main/Components` | Our own components on pawns and enemies |
| `Main/UI` | Our screens, dialogs and controller support |
| `Main/Equip.cs` | Perks and weapons by number. The order of `Equipment` is sent, like `PacketId` |

## Adding things

**A message**
1. A number at the **end** of `PacketId`. The number is what is sent.
2. A class in `Packets`. `Send` and `Receive` must agree on every field; `Tests/Unit` checks that for all of them.
3. A line in `PacketHandler`, with the method that handles it. State that a sync repeats has `RegisterForSync` there
   instead, and the sync's `CanHandle` names it.

`ShouldPropagate` makes the host pass a client's message on to the others, so a handler never does that itself.
`Send(packet, handleLocal: true)` handles it here as well. Changing a message means everybody needs the new version; the
version check refuses anything else.

**A patch**
- An `On.Type.Method +=` hook in an `Apply` method that is listed in `PatchList`, or a Harmony attribute class. Some types
  of the game have no `On.` hooks.
- Mono builds tiny methods into their callers as soon as a caller is patched, and a patch on the tiny method then does
  nothing. `PatchList.BeforeHarmony` is for those; `Tests/AttachPatches` finds them.
- Prefer calling the game's method and correcting around it. The bugs in this mod came mostly from copies of game methods
  that the game has changed since.

## What usually goes wrong

- `X.instance`, statics and `GetComponentInParent` that mean "the player". There are two of them.
- The level contains its own player object. It wakes up after the pawns made from it and is destroyed at the end of the
  first frame.
- Messages that arrive before the slower machine has loaded, or after it has left the level.
- State that is not reset between levels, retries and sessions.
- An exception in one handler or list that skips the rest of a frame.

## Conventions

- Comments say why, where the code cannot. They are short and in plain English.
- No file of the game goes into this repository: no DLLs, no decompiled code. `lib/` is ignored.
- The plugin's id `com.badwolf.thronefall_mp` never changes; saves, settings and the updater depend on it.
- One change per commit. The first line says what is different for a player or a developer.

## Releasing

1. Set `<Version>` in `Main/ThronefallMP.csproj` and describe it in the README under `## <version>:` (tested). A fourth
   number marks this fork's versions; the first three are those of the original it is based on.
2. `./test.sh`, `./build.sh`, and play it on two machines.
3. Create a GitHub release with the tag `v<version>` and the DLL. Installed copies offer it on the title screen. Keep the DLL
   under 500 KB: a host cannot pass on a larger one, and versions up to 1.3.9.12 do not download it either. Publishing
   would also start the upload to Nexus (`.github/workflows/nexus.yml`), which is switched off in this fork.
