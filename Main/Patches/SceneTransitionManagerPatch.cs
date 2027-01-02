using System.Collections;
using System.Linq;
using HarmonyLib;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.Game;
using UnityEngine.SceneManagement;

namespace ThronefallMP.Patches;

public static class SceneTransitionManagerPatch
{
    private static bool _transitionHookEnabled = true;

    public static void Apply()
    {
        On.SceneTransitionManager.TransitionToScene += TransitionToScene;
        On.SceneTransitionManager.SceneTransitionAnimation += SceneTransitionAnimation;

        SceneManager.sceneLoaded += OnSceneChanged;
    }

    private static (string to, string from)? _queuedTransition;

    // Waits for the end screen, see AfterMatchSave.
    private static (string to, string from)? _deferredUntilSaved;

    private static IEnumerator TransitionAfterMatchSave()
    {
        var ending = AfterMatchSave.Finish();
        while (ending.MoveNext())
        {
            yield return ending.Current;
        }

        var deferred = _deferredUntilSaved;
        _deferredUntilSaved = null;
        if (deferred.HasValue)
        {
            Transition(deferred.Value.to, deferred.Value.from);
        }
    }

    // The level was entered online and the session has ended since, for example by Disconnect. Nothing of it may be
    // saved any more: the files are the singleplayer ones again.
    private static bool _enteredOnline;
    private static bool _enteringOnline;
    public static bool EnteredOnline => _enteredOnline;
    public static bool LeftOnlineLevel => _enteredOnline && !Plugin.Instance.Network.Online;

    // The host's level goes on behind the clouds. What still happens in it must not reach the clients' next one.
    public static bool LeavingLevel => PendingLevel != null ||
        (SceneTransitionManager.instance != null && SceneTransitionManager.instance.SceneTransitionIsRunning);

    [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.SaveGame))]
    private static class LeftLevelPatch
    {
        private static bool Prefix()
        {
            return !LeftOnlineLevel;
        }
    }

    // The level this machine still has to go to, after the one it is loading or showing now.
    public static string PendingLevel => _deferredUntilSaved?.to ?? _queuedTransition?.to;

    // Drops level changes that still wait for the current one, e.g. after leaving the session.
    public static void ForgetPending()
    {
        _queuedTransition = null;
        _deferredUntilSaved = null;
        LevelLoadQueue.Forget();
        WeaponQuestion.Close();
    }

    // The host is at this level: forget a change to another one that it has since left again.
    public static void HostIsAt(string level)
    {
        if (_queuedTransition.HasValue && _queuedTransition.Value.to != level)
        {
            _queuedTransition = null;
        }
    }

    public static void Transition(string to, string from)
    {
        if (AfterMatchSave.Pending && !LeftOnlineLevel)
        {
            if (_deferredUntilSaved == null)
            {
                if (Plugin.Instance.PlayerManager.GetAllPlayers().Count() > 1)
                {
                    Plugin.Instance.Network.SendServerMessage("The host is still on the end screen.");
                }

                Plugin.Log.LogInfo($"Waiting for the end screen to save before going to '{to}'");
                Plugin.Instance.StartCoroutine(TransitionAfterMatchSave());
            }

            _deferredUntilSaved = (to, from);
            return;
        }

        if (SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            _queuedTransition = (to, from);
            return;
        }

        GoTo(to, from);
    }

    private static void GoTo(string to, string from)
    {
        WeaponQuestion.Close();
        if (Scenes.InLevelSelect && to != Scenes.StartMenu && !Scenes.IsLevelSelect(to))
        {
            // Everyone returns to this level's place on the map, not only the player whose game started it.
            SceneTransitionManager.instance.SetLastLevelEntered(to);
        }

        // Peers that did not press the button still show the After Match (Defeat/Victory) frame otherwise.
        if (UIFrameManager.instance != null)
        {
            // An open loadout grid (the host pressed Start while ours was open) would revert the loadout just
            // applied from the host's SyncLevelDataPacket when closed; lock it in first. CloseAllFrames then
            // drops the frame stack without re-showing level select (its OnShow reloads the save's loadout).
            UI.LoadoutFrames.LockInActiveGrid();
            UIFrameManager.instance.CloseAllFrames();
        }

        var gameplayScene = Traverse.Create(SceneTransitionManager.instance).Field<string>("comingFromGameplayScene");
        gameplayScene.Value = from;
        // TransitionFromNullToLevel remembers the active scene as the level select to return to, or the base one when
        // the active scene is a level (a restart), so after a restarted Craaghelm level the end screen went to the
        // base game's map. Keep the remembered one unless we are leaving a level select.
        var levelSelect = Traverse.Create(SceneTransitionManager.instance).Field<string>("currentlevelSelectScene");
        var remembered = levelSelect.Value;
        _transitionHookEnabled = false;
        try
        {
            SceneTransitionManager.instance.TransitionFromNullToLevel(to);
        }
        finally
        {
            _transitionHookEnabled = true;
        }

        if (Scenes.IsLevelSelect(to))
        {
            levelSelect.Value = to;
        }
        else if (!Scenes.IsLevelSelect(SceneManager.GetActiveScene().name) && !string.IsNullOrEmpty(remembered))
        {
            levelSelect.Value = remembered;
        }
    }

    private static IEnumerator SceneTransitionAnimation(On.SceneTransitionManager.orig_SceneTransitionAnimation original, SceneTransitionManager self, string scene)
    {
        var animation = original(self, scene);
        while (animation.MoveNext())
        {
            yield return animation.Current;
        }

        // Only now is the old level gone for certain.
        _enteredOnline = _enteringOnline;

        // The host changed level again while this one was still loading here (it loads faster than we do).
        if (!_queuedTransition.HasValue)
        {
            yield break;
        }

        var (to, from) = _queuedTransition.Value;
        _queuedTransition = null;
        // Back on the title screen what was queued belongs to the level that was left. Online it is the way into a game that
        // was joined while the clouds were still opening: Local() has cleared everything older.
        if ((Scenes.Current != Scenes.StartMenu || Plugin.Instance.Network.Online) && (to != Scenes.Current || to == from))
        {
            Transition(to, from);
        }
        else
        {
            LevelLoadQueue.Apply();
        }
    }

    private static void TransitionToScene(On.SceneTransitionManager.orig_TransitionToScene original, SceneTransitionManager self, string scene)
    {
        if (_transitionHookEnabled && scene != Scenes.StartMenu && Plugin.Instance.Network.Online)
        {
            if (DlcOwnership.BlockTransition(scene))
            {
                return;
            }

            RequestLevel(scene);
            return;
        }

        Scenes.Current = scene;
        Scenes.InLevelSelect = Scenes.IsLevelSelect(scene);
        Plugin.Log.LogInfo($"Transitioning '{scene}'");
        // While another change is running the game ignores this one.
        if (!self.SceneTransitionIsRunning)
        {
            // Counts once the new scene is there. Restarting a level after leaving the session changes nothing.
            _enteringOnline = (Plugin.Instance.Network.Online || LeftOnlineLevel) && !Scenes.InLevelSelect && scene != Scenes.StartMenu;
            if (scene != Scenes.StartMenu)
            {
                PartnerProgress.SwitchNow();
            }

            if (_enteringOnline)
            {
                // Somebody who last played Eternal Trials keeps that mode, and a defeat would end the run there.
                LocalGamestate.SelectedGameMode = LocalGamestate.GameMode.Classic;
                if (Plugin.Instance.Network.Server)
                {
                    Plugin.Instance.Network.CloseLobbyToOthers();
                }
                else
                {
                    RememberLevel(scene);
                    // The last level's gold, until the host has loaded and says how much there is.
                    GlobalData.Reset();
                }
            }

            LevelLoadQueue.LevelLoading();
        }

        Plugin.Instance.PlayerManager.LeaveScene();
        original(self, scene);
    }

    // The host decides, see LevelDataSync.
    private static void RequestLevel(string scene)
    {
        var frame = UIFrameManager.instance.ActiveFrame;
        var grid = frame != null ? frame.GetComponent<LoadoutUIHelper>() : null;
        var packet = new RequestLevelPacket
        {
            To = scene,
            From = Scenes.Current,
            // Continue or a new run, so that every machine loads the same.
            OverwriteSave = MatchSaveLoadHandler.OverwriteCurrentSave,
            PickWeapons = grid != null && grid.inMatch
        };

        foreach (var item in PerkManager.instance.CurrentlyEquipped)
        {
            packet.Perks.Add(Equip.Convert(item.name));
        }

        if (Plugin.Instance.Network.Server)
        {
            PacketHandler.Handle(Plugin.Instance.Network.Owner, packet);
        }
        else
        {
            Plugin.Instance.Network.Send(packet);
        }

        if (!AfterMatchSave.Pending)
        {
            // Closing it would stop the end screen before it has saved.
            UIFrameManager.instance.CloseAllFrames();
        }
    }

    // The game notes the level when its popup opens or its save is loaded, and a client can be taken along without either.
    // It then stood on the last level it had looked at, or on the tutorial, where Try Again starts over without asking.
    private static void RememberLevel(string scene)
    {
        Traverse.Create(typeof(MatchSaveLoadHandler)).Field<string>("currentMap").Value = scene;
        var level = LevelProgressManager.instance != null
            ? LevelProgressManager.instance.GetLevelInfoFromSceneName(scene)
            : null;
        if (level != null)
        {
            LevelInteractor.lastActiveLevelInfo = level;
        }
    }

    // The gate to the other map. Refused only in TransitionToScene, the game had already changed to that map's loadout.
    [HarmonyPatch(typeof(SceneTransitionManager), nameof(SceneTransitionManager.TransitionFromLevelSelectToLevelSelect))]
    private static class GatePatch
    {
        private static bool Prefix(string _levelname) => !DlcOwnership.BlockTransition(_levelname);
    }

    private static void OnSceneChanged(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == Scenes.Current)
        {
            _enteredOnline |= _enteringOnline;
            Plugin.Instance.StartCoroutine(LevelLoadQueue.ReadyAfterLoad());
            if (_enteringOnline)
            {
                CoopScores.LevelStarted();
            }
        }
    }
}
