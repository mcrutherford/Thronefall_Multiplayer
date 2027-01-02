# Thronefall Multiplayer

Co-op multiplayer for Thronefall over Steam lobbies, kept working on the current game version.

This continues a chain of community forks. All credit for the mod itself goes to
**Rikhardur Bjarni Einarsson (BadWolf)**, author of the original
[MunWolf/thronefall_multiplayer](https://github.com/MunWolf/thronefall_multiplayer), who invited anyone to
fork and release their own version as long as they give credit. This repository continues from
[Bemno/Thronefall_Multiplayer](https://github.com/Bemno/Thronefall_Multiplayer) 1.3.9. The fork before that,
[Bwarhness/thronefall_multiplayer](https://github.com/Bwarhness/thronefall_multiplayer) (released on Thunderstore as
ThronefallMultiplayerContinued 1.2.2), stopped working with Thronefall v2.13. Its full history is kept in this repository.

Bemno's fork (1.2.6 to 1.3.9) was developed with the help of Claude (Anthropic), an AI assistant, which wrote much of
the code and documentation under human direction and in-game testing.

## Install

1. Find the game folder: in Steam, right-click Thronefall -> Manage -> Browse local files. It is usually
   `C:\Program Files (x86)\Steam\steamapps\common\Thronefall\` or `<your Steam library>\steamapps\common\Thronefall\`.
2. Extract [BepInExPack_Thronefall](https://thunderstore.io/c/thronefall/p/BepInEx/BepInExPack_Thronefall/) into that
   folder, so that `winhttp.dll` and the `BepInEx` folder sit next to `Thronefall.exe`.
3. Linux and Steam Deck only: right-click Thronefall -> Properties, and put
   `WINEDLLOVERRIDES="winhttp=n,b" %command%` into the launch options. Without it Proton ignores BepInEx.
4. Start the game once and close it, so BepInEx creates its folders.
5. Download `com.badwolf.thronefall_mp.dll` from the [Releases](../../releases) page and put it in
   `Thronefall\BepInEx\plugins\ThronefallMultiplayer\` (create the `ThronefallMultiplayer` folder if it does not exist).

After that the mod offers new versions on the title screen.

Resulting layout:

```
Thronefall\
  Thronefall.exe
  winhttp.dll
  BepInEx\
    plugins\
      ThronefallMultiplayer\
        com.badwolf.thronefall_mp.dll
```

All players must run the same build.

## Building and testing

The game's own DLLs are not part of this repository; everything is built against the installed game, where BepInEx has to
have run once.

On Linux, with Docker:

- `./build.sh` builds the DLL in a .NET container. `./build.sh --install` also copies it into the game.
- `./test.sh` runs the tests: the mod's own logic, that everything it uses exists in the installed game, and that every
  patch attaches to the game's code. It takes a few seconds and does not start the game.

Set `THRONEFALL_DIR` if the game is not in one of Steam's own folders.

On Windows, run `setup.ps1` to copy the game's DLLs into `lib/`, then `dotnet build Main/ThronefallMP.csproj -c Release`.
The DLL ends up in `bin/Main/Release/netstandard2.1/`; copy it to `BepInEx/plugins/ThronefallMultiplayer/`.
`installer/build-installer.ps1 -Game <Thronefall folder>` packs BepInEx from that game folder and the built DLL into
`dist/Thronefall-Multiplayer-Installer.exe` (uses IExpress, built into Windows).

# Versions

## 1.3.9.18: leaderboards for groups

All players need this version.

- Scores of levels played together go to Steam leaderboards of their own, with the names of everyone who played. They never
  count for the game's own leaderboards.
- In a lobby, a level's leaderboard shows groups and solo scores in one ranked list. Every group is there once, with its best
  score. Offline it shows the solo scores as always.
- "Friends Rank" in a lobby is the place of the players who are in it.
- Not sent: scores from playing alone in a lobby, and from lobbies with cheats allowed. An entry holds the Steam accounts of
  everyone who played; `UploadCoopScores` under `[Leaderboards]` in the mod's config turns sending yours off.

## 1.3.9.17: the Challenge of the Thistle

All players need this version.

- Craaghelm's Challenge of the Thistle: only your own hits hurt you. When two kings had the same weapon, a hit of either one
  could take health off both.

## 1.3.9.16: every king's own marks

All players need this version.

- Shadow Codex and Craaghelm's Stormcoil: you see only the circles of your own marks, no longer those of the other players.
- Both weapons go by their own king's marks when they choose whom to hit next. They passed over enemies that another king
  had marked, and forgot their own marks when that king used the ability.

## 1.3.9.15: descriptions of the shared perks

All players need this version.

- With several kings, the descriptions of Power Tower, Lead by Example and the Ring of Resurrection say what each king
  brings, on the perk screen and in the pause menu. What the mod adds to them is in English in every language.

## 1.3.9.14: perks shared between kings

All players need this version.

Three perks were worth more with every player, because each king brought the whole of it to the same tower or the same
units. Now every king brings a share: half with two kings, a third with three. Alone nothing changes. The game's own
descriptions still show the numbers for one king.

- Power Tower: the tower closest to each king gets +133% attack speed with two kings instead of +266%. Two kings at the same
  tower give it the whole bonus.
- Lead by Example: units deal +15% damage for each of two kings close to them, +30% close to both. It was +30% close to
  either. Units also keep what they gain from Experience Gain and the Commander upgrade when a king rides off.
- Ring of Resurrection: every king is still back at once the first time it falls in a night, but only the first one of the
  night brings the units back.

## 1.3.9.13: many more bugs

All players need this version. Found by reading the code against the game's; most were not seen in a match.

Playing
- Long spear enemies hurt and slow every player who rides into them. They ignored everybody but the host.
- In a level the game had lost track of "the player". Building tooltips, gold interest, the Empire upgrade, Craaghelm's
  thieves and the gold bonus at a victory work again, and sounds are heard from your king instead of the middle of the map.
- Two players who pay for the same upgrade at once: the slower one gets the coins back. The same goes for coins already in a
  building when the partner upgrades the castle, and the next price shows right after the partner has built.
- Quests that ask for a weapon count when any of the players carried it.
- The other players' hoofbeats, weapons, abilities and hits get quieter with distance. The hoofbeats are silent from a
  little beyond the edge of the screen. A player falling or coming back is still heard everywhere.
- The other players' target markers are hidden, they looked like your own.
- Snow, rain and embers are back, and so is the burst of coins when paying.
- A new building does not close around a player who stands in it.
- An ability that is ready on your screen is always used, once. The host could ignore it, or use it twice.
- The enemies set free when a big one dies, and the damage it does, are the same for everybody. So are the holes moles dig.
- A king coming back to life is heard by everybody, and a unit that was thrown back is no longer shown as following you.
- A player's king and units no longer walk on by themselves while that player's computer is still loading.
- A summoning circle bought after nightfall no longer keeps the night from ending.
- The gallop toggle works for every player, and the host pushing the ball in the bowling challenge does damage again.

Runs and restarts
- "Try Again" pressed by a player who had joined without seeing the loadout screen threw the run away without asking.
- "Start Over" keeps the chosen perks when both players had the perk screen open.
- Whoever hosts a saved run next keeps their own weapon.
- A level that is being restarted does not start the next one at night.
- Joining from an invite while standing on the map shows the group's progress right away.
- After a broken connection the Interact button works again.
- A singleplayer run that was saved without the mod keeps its gold, and the other way round.
- What the host builds while the other machine still loads a saved run no longer counts twice there.
- An invite that fails or is cancelled leaves a singleplayer level alone, and "Friend is hosting" is not missed any more.
  Joining right after leaving a game, while the title screen is still opening, works.
- Nordfels Siege starts with its gold, and the bonus of the Treasure Hunter counts at the start of every level.
- Freifort's Reversed Siege can be played: enemies die for everybody, and both players get the same score for the night.
- After the host leaves a Craaghelm level, the others land on the Craaghelm map.

Craaghelm
- The Royal Forge keeps its research. It could be bought again and again, and was gone after a reload.
- The archers that jump off an Oliphaunt can be seen and hit by everybody, and Bootleggers heal visibly.
- The Lava Golem and the Crystal Dragon change at the same time for everybody, and the dragon hunts every player. The
  Corrupt King appears at the same place. An angry Crystal Dragon no longer follows a knocked-out player around.
- Dwarven Tech no longer weakens the Royal Spanner a bit more with every use, and a Barrage no longer takes the speed of
  Dwarven Nobility away. That is in co-op; alone the game still does both.
- Coins of a building that is replaced come back as coins instead of energy cores, and the cores cannot go below zero.
- Light Spear, Pickaxe and Falchion heal by your own bonuses, and the Royal Spanner's wrench flies back to its owner.

Menus
- Esc closes the chat box instead of opening the menu behind it.
- The text of selected buttons no longer breaks in the middle of a word ("Updat e"), and the invite text fits its box.
- The player list goes away with the session, and games that have closed leave the list of lobbies.
- Leaderboard and Back in the level window do not put the perks of the last run back for everybody.
- A button held down while the other player opens the perk screen no longer presses something there.
- The box after an update has a "Later" button.
- Frostsee's Great Wall: buildings can be built.
- Alone, the "Change Timescale" key works.
- The game's control groups work, alone and together. Every player has their own. They are switched on in the game's settings.
- Scores of levels played alone go to Steam's leaderboards again. Those of online games still do not.

## 1.3.9.12: updates from GitHub

All players need this version.

- The game offers new versions on the title screen again. It found them, but always said it was up to date. Versions
  before this one have to be updated by hand or from the host.
- After an update on Linux or the Steam Deck the message says to start the game again; it does not restart by itself there.

## 1.3.9.11: weapon names

All players need this version.

- The line below the loadout uses the game's names for weapons. The Shadow Codex was called "Cursed Blowpipe".

## 1.3.9.10: partner marker, night call, backups

All players need this version.

New:

- A crown at the edge of the screen shows where another player is, with an arrow and their health. While they are knocked
  out it shows how long until they are back. The night map shows them too, in blue. Switch the crown off with
  `PartnerMarker` under `[UI]` in the config file.
- When another player calls the night you hear it and see who it is. The horn at nightfall is no longer cut off.
- Before each session the group's progress and runs, and your singleplayer progress, are copied to
  `BepInEx/config/ThronefallMP backups`. The last 10 copies are kept; to keep one for good, move it somewhere else. To go
  back, copy the files of a folder into the game's save folder while the game is closed.
- "Friend is hosting" has a Join button.
- Less work for each message and each frame, and a much shorter log.

Fixed:

- Totend: the host's game could freeze when the dragon died while a lost final night was being left.
- Units that followed a player who quits or loses the connection fight again, and enemies stop chasing the empty spot.
- Retry or Start Over waits for the host's end screen. The other player used to start alone and saw a ruined castle.
- Starting the same level again while another player is still on the end screen no longer leaves them on the map.
- A player who was still connecting when the host quit is told so, instead of standing on the map without a character.
- A build that waits for a level to load is not repeated on top of a newer save.
- Eternal Trials cannot be opened in multiplayer. They are not supported, and losing there ended your own run.

## 1.3.9.9: the rest of the known bugs

All players need this version.

- Saved runs: Start Over followed by another player's Retry no longer brings the old run back. Leaving the session inside
  a level goes to the title screen and saves nothing to your singleplayer files. A host who leaves the end screen open
  still gets the win.
- Groups of three or more: everyone switches to the same progress when somebody joins, and the rest goes on with it when
  somebody leaves or the host changes. Runs and progress of different groups no longer mix.
- Enemies that appear while your machine is still loading are there when it is ready.
- Moorweg: the Ghost Queen's fire storms are visible for all players, and her bolts fall around each of them in turn.
- The Ice and Fire temple's bolts fall near each living player in turn and look the same for everyone.
- Risk Taker uses the health of the player whose trap, mine, lightning strike or horse it is.
- A lost message no longer keeps another player running.
- The Long Bow's stab and hits on shields sound right for all players.
- A failed join says why.
- Craaghelm: hosting works when its map was open last, the Ancient Cannon is shared, armoured units and players die in
  time, Absolute Order and Tower Order follow every player's target, Lead by Example and the Moth God count every player,
  platforms and drawbridges move everyone to safety, tunnels always get both entrances, and the Arc Pylon slows only the
  player it hits.

## 1.3.9.8: connection, saved runs, victory

All players need this version.

- A joining player no longer becomes a second host when a message to somebody else fails at the wrong moment.
- Every dawn is saved on all machines right away. When the player who left first hosted the next time, the run went back
  to an older day.
- A short connection gap no longer loses builds or the start of the night. A machine that drops out of the lobby, for
  example a Steam Deck that was asleep, returns to the title screen with a message instead of being stuck.
- Your outfit stays your own when the host's progress is taken over.
- Lock Target works for every player, not only for the host.
- Victory waits for the last sunrise, so that morning's income counts for the score again. This was also missing in
  singleplayer.
- Menus pause the game in singleplayer again.
- Glass Cannon no longer cuts the health twice after Continue or Retry Day.
- The Heavy Sword's extra health goes to the player who carries it.
- Hold position markers disappear in the morning for all players.

## 1.3.9.7: Potion Vials, early builds

All players need this version.

- Potion Vials belong to the player who picked them. They counted as a perk, so every player carried them next to their
  own weapon, and the line at the bottom of the screen showed no weapon for that player.
- Healing no longer looks like a hit on the other players' screens.
- What the host builds while another player is still loading shows up there too. That player was missing it for the
  whole level, usually the castle.

## 1.3.9.6: controller support, wardrobe

All players need this version.

- All of the mod's own screens work with a controller: the lobby list, hosting, the password prompt, messages and the
  weapon choice after a restart. The D-pad or a stick moves, A selects and B goes back. A frame shows what is selected.
  Before, they ignored the D-pad and some controls could not be reached at all.
- Selecting a text field with a controller opens Steam's on-screen keyboard. Left and right change the player limit.
- Selecting a lobby with a controller joins it.
- The weapon choice shows the name of the highlighted weapon.
- Button presses in these screens no longer reach the game behind them.
- Esc closes the multiplayer screens every time, not only the first time after starting the game.
- Hosting works again after a failed attempt.
- Every player gets the same time bonus in the night's score. The XP for the same match came out different on each
  machine.
- Everyone sees the crown, armour, cape and mount each player chose. Before, every player wore your own outfit on your
  screen.
- The wardrobe tent on the map works in multiplayer. It opened without any items and its menu could not be closed again
  until the game was restarted.

## 1.3.9.3: choosing weapons and perks

All players need this version.

- Your weapon stays the one you picked. Each time somebody changed a perk, the other players' weapons went back to the ones
  they had in the last level, while the screen still showed the new pick. Opening a level with a saved run gave everyone
  the host's weapon.
- The level starts once everyone has pressed Play (or Continue), so nobody is taken along while still choosing. The line at
  the bottom shows each player's weapon and who is ready. Going back means you are choosing again.
- With a controller you keep your place in the grid when another player changes something. Before, no button could be
  reached until the grid was opened again.
- A player who was still loading when a level was opened gets the screen as soon as they are there.
- A saved run is only replaced when somebody chose a new run and nobody pressed Continue. A player who joins is offered
  Continue when the host has a saved run.
- Opening a level that the host has not unlocked closes the screen again with a message.
- Start Over in a level: the new weapon counts, and the other players can choose theirs too.
- The weapon question that appears when no weapon was picked works with a controller, starts at your current weapon and no
  longer stays open in the level.
- Looking at the leaderboard no longer closes the screen for the others, and everyone returns to the level's place on the
  map.

## 1.3.9.2: gold, movement, day and night, and many smaller fixes

All players need this version. The fixes marked with * are by
[daniilvaino](https://github.com/daniilvaino), from the pull requests on Bemno's repository.

**Gold and energy cores**
- Retry Day no longer loses the gold that was still flying to the players when the day was saved.*
- Dusk ran twice per night. Interest was paid double, and temple bonuses were added twice but removed once.
- Letting go of a building that costs energy cores gives cores back instead of gold.
- A building is paid for before it is confirmed, so an error while building no longer makes it free.
- The endless challenge in Totend starts with 20 gold instead of 43.

**Players**
- Everyone walks at the game's own speed. By day players were about 30% too slow.
- The always-sprint perk, falling and the speed while knocked out work like in singleplayer.
- Every player gets their own weapon, for all weapons.* Weapon effects and perks act on the player who has them*, and
  this now includes Risk Taker, Healing Gold, health regeneration, Dwarven Tech, Weapon Savvy, Absolute Order, Tower
  Order and Commander.
- Back on the map, everyone stands at the level they came from.

**Nights and enemies**
- Boss nights no longer get stuck or end in an instant win.* Totend's last boss and Freifort's reverse siege are
  synced*, and so are the waves the Scrapper and the Construct Colossus call in.
- Durststein Speedrun's night starts, and the nights of Freifort and Wildbach that have a time limit end on time.
- One failing object no longer cancels the rest of a dawn, including its income.
- The endless challenge has the same waves for everyone.

**Units and buildings**
- Units: the command toggle, the "smart" command key and calling all units of a barracks work. Flying units are placed
  correctly.
- The upgrade outline is refreshed after another player builds.* Free buildings placed by a level are free for
  everyone, and an open upgrade choice no longer blocks Interact.*
- The Dwarven Bridge can be switched for everyone.*

**Sessions**
- Clients use the host's save when a level starts and on Retry Last Day.*
- A short connection drop no longer removes a player. When the host leaves, the others connect to the new host.
- A level change is no longer lost on a computer that is still loading the previous level.
- Chat: messages over 60 characters, accents and other alphabets, and keys that can be changed.*
- Lobby passwords are no longer written to the log.

Not covered: control groups and the Eternal Trials. Joining is only possible in level select.

## 1.3.9.1: update check for this fork

- The mod looks for new versions on this repository's Releases page instead of Bemno's. Nothing else changed since 1.3.9.
- Versions from this fork have a fourth number (1.3.9.1 is Bemno's 1.3.9 plus this fork's changes), so the two are never
  mistaken for each other. All players still need the same version.

## 1.3.9: tutorial unit command step

- The tutorial's "build barracks, hold R and move to select your units" step never advanced in multiplayer: like
  the melee counter it watched the level's original player instead of the networked one. It now follows the local
  player's unit command, so the host can complete it.

## 1.3.8: tutorial melee counter

- The tutorial's "melee 0/3" step never counted hits in multiplayer: it watched the level's original player, which
  the mod replaces with networked players. It now follows the local player's melee attack, so the tutorial can be
  completed online. The host's hits are the ones that end the tutorial wave.

## 1.3.7: shared progress stays in sync

- Each player kept their own copy of a group's progress, and the copies drifted apart (different perk levels and
  unlocks). When a player joins, the copy with the most progress now wins and is copied to the other; after that the
  host sends its copy after every save. Copies are only swapped in level select.

## 1.3.6: walls, wins and unit commands

- Walls built by a client are built and paid for as one group, like the host's own builds. Before, every wall piece was
  requested and charged separately, the gold ran out halfway and parts of the wall were missing.
- A win is saved for every player: a level change started by another player now waits until your own end screen has
  saved the beaten level, score and XP.
- Calling units: an empty commanding state no longer blocks calling new units, and knocked-out units are dropped
  from a player's group so they can be called again after respawning.

## 1.3.5: gates, host migration and restarts

- Gates in walls built by another player are now built for everyone. Before, the host could end up with a hole in
  the wall, and enemies walked straight to the castle.
- Starting a level over now starts fresh for everyone, also when the host presses New game.
- The Defeat/Victory screen now closes for every player when the level changes.
- If the host leaves, another player becomes host and lands in level select; Continue goes on from the last dawn,
  and the old host can join again.
- After an update the game restarts by itself.

## 1.3.3: fixes and updates from GitHub

- The host's match save now reaches the other players again (broken in 1.3.0), so Retry Day and continuing a run
  load the same buildings for everyone. Starting a level over now starts fresh for everyone.
- The mod checks GitHub for a newer release when the game starts and can install it from the title screen
  (turn off with `Update.CheckGitHub`).
- The host window remembers name, password, player count and options.
- Units can be called again after being placed; previously they could only be called once.
- Building health is synced from each slot's own building, which should fix new walls looking partly destroyed.
- The tutorial no longer shows its "dead" tip for living players online.
- Leaving a level after a defeat no longer floods errors and stalls the After Match screen.

## 1.3.0: progress per group of players

- Online, progress (perk level, XP, beaten levels, highscores) is kept per group of players. The first game with a
  friend starts from zero, and the next time you play together you keep what you unlocked together. Your singleplayer
  save is never written while playing online and is loaded again when you return to the main menu.
- Match saves are kept per group too, so a run with one friend does not continue with another.
- The original save files are copied once to `*.sav.mp-backup`. Turn the feature off with
  `Progress.SeparateProgressPerPartner` in the mod's config.

## 1.2.9: joining works again

- Fixed joining hanging on "Connecting". The host ignored the join request when a Steam connection to that player
  was already open (the recent-partners list opens one), and did not read any messages before the first player was
  approved. A Steam session that failed once also refused all later messages; sessions now restart automatically.
- The Multiplayer window shows a **Recent players** row: everyone you played with, with a **Join** button for those
  currently hosting.

## Craaghelm DLC support (1.2.7, experimental)

1.2.7 adds support for the Craaghelm DLC. It has only been tested in singleplayer so far; online play on
Craaghelm maps is untested. The same build works with and without the DLC.

- Energy cores are a shared currency like gold, building boosts are synced, thieves steal once, and enemies that
  split on death spawn the same copies for everyone.
- DLC weapons and perks are synced in the loadout.
- The host is told which player is missing the DLC when a Craaghelm map is started; base-game maps still work.
- Build slots and their units are now numbered in a stable traversal order, because Craaghelm maps nest build slots
  in groups and the old numbering put purchases on the wrong building.
- Fixes for errors with the Craaghelm player rig and the barrage weapon's steering.

## Changes since 1.2.2 (up to 1.2.6)

**Fixes for Thronefall v2.13**
- `UnitRespawnerForBuildings.RespawnAKnockedOutUnit` now returns `int`; the hook was rebuilt so the plugin loads again.
- New references (`PackageTools`, `Drawing`, URP runtime) required by the updated pathfinding and camera code.
- `CameraRig.Start` replacement now sets the URP shadow fields, removing a per-frame NullReferenceException.
- The main menu became a campaign carousel; the Multiplayer button is now found by name instead of a fixed path.
- Null guards for a remote player's manual attack and for destroyed players at dawn.

**New**
- Online matches use their own save files (`mp_<level>.json`), so multiplayer never loads or overwrites your singleplayer runs.
- The host's save is sent to clients when a level starts and at every dawn, so everyone continues the same match.
- In-lobby updater: if your build differs from the host's and the host is a Steam friend, you can download the
  host's DLL directly (SHA256-checked) and restart.
- Recent partners: people you played with are remembered, and you are told when one of them is hosting, even when
  Steam shows them as Invisible.
- Hosting copies a `steam://joinlobby/...` link to the clipboard, a fallback when the lobby list does not show the game.
- Invites: the host gets a popup with the invite after loading in, **Copy Invite** in the Esc menu copies it again, and
  **Direct Connect** (or Ctrl+V) in the Multiplayer menu joins the lobby from an invite on the clipboard.
