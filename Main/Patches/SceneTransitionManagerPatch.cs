using System.Collections;
using System.Linq;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Network.Sync;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThronefallMP.Patches;

public static class SceneTransitionManagerPatch
{
    public static string CurrentScene;
    public static bool InLevelSelect;
    
    private static bool _transitionHookEnabled = true;
    
    public static void Apply()
    {
        On.SceneTransitionManager.TransitionToScene += TransitionToScene;
        On.SceneTransitionManager.SceneTransitionAnimation += SceneTransitionAnimation;

        SceneManager.sceneLoaded += OnSceneChanged;
    }

    private static (string to, string from)? _queuedTransition;

    // The end screen awards XP and saves the beaten level, score and progress only at the end of its animation.
    // A transition started by another player cut that short, so only the player who pressed Continue kept the win.
    private static bool _afterMatchSaved = true;
    private static (string to, string from)? _deferredUntilSaved;
    // From then on unlocks are accepted for a player who left the end screen open.
    private const float AcceptUnlocksAfter = 45f;
    private const float AfterMatchSaveTimeout = 90f;

    public static bool WaitingForAfterMatchSave =>
        !_afterMatchSaved && LocalGamestate.Instance != null &&
        LocalGamestate.Instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat;

    // Waits until the end screen has saved the match, and helps it along when nobody is looking.
    public static IEnumerator FinishEndScreen()
    {
        var waited = 0f;
        while (WaitingForAfterMatchSave && waited < AfterMatchSaveTimeout)
        {
            waited += Time.unscaledDeltaTime;
            if (waited > AcceptUnlocksAfter)
            {
                AcceptUnlock();
            }

            yield return null;
        }

        if (WaitingForAfterMatchSave)
        {
            SaveBeatenLevel();
        }

        _afterMatchSaved = true;
    }

    private static IEnumerator TransitionAfterMatchSave()
    {
        var ending = FinishEndScreen();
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

    // The end screen stops at every unlock until it is accepted, and goes on by itself otherwise.
    public static void AcceptUnlock()
    {
        var frames = UIFrameManager.instance;
        if (frames != null && frames.ActiveFrame != null &&
            frames.ActiveFrame == Traverse.Create(frames).Field<UIFrame>("levelUpRewardFrame").Value)
        {
            frames.CloseActiveFrame();
        }
    }

    // The last resort: what the game saves at the end of the end screen. Missing XP comes from the other players' copy.
    private static void SaveBeatenLevel()
    {
        if (LocalGamestate.SelectedGameMode != LocalGamestate.GameMode.Classic)
        {
            return;
        }

        try
        {
            var level = SceneTransitionManager.instance.ComingFromGameplayScene;
            Plugin.Log.LogInfo($"The end screen of '{level}' was left open, saving the result without it");
            LevelProgressManager.instance.GetLevelDataForScene(level).SaveScoreAndStatsToBestIfBest(true);
            SaveLoadManager.instance.SaveGame();
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogError($"Could not save the result: {e}");
        }
    }

    // The level was entered online and the session has ended since, for example by Disconnect. Nothing of it may be
    // saved any more: the files are the singleplayer ones again.
    private static bool _enteredOnline;
    private static bool _enteringOnline;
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

    [HarmonyPatch(typeof(LocalGamestate), nameof(LocalGamestate.SetState))]
    private static class SetStatePatch
    {
        private static void Postfix(LocalGamestate __instance)
        {
            if (__instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat)
            {
                // The screen between two Eternal Trials stages saves nothing.
                _afterMatchSaved = __instance.CurrentState == LocalGamestate.State.AfterMatchVictory &&
                                   LocalGamestate.SelectedGameMode == LocalGamestate.GameMode.EternalTrial;
            }
        }
    }

    [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.SaveGame))]
    private static class SaveGamePatch
    {
        private static void Postfix()
        {
            if (LocalGamestate.Instance != null &&
                LocalGamestate.Instance.CurrentState is LocalGamestate.State.AfterMatchVictory or LocalGamestate.State.AfterMatchDefeat)
            {
                _afterMatchSaved = true;
            }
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
        LevelDataSync.CloseWeaponDialog();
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
        if (WaitingForAfterMatchSave && !LeftOnlineLevel)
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
        }
        else
        {
            LevelDataSync.CloseWeaponDialog();
            if (InLevelSelect && to != "_StartMenu" && !DlcOwnership.IsLevelSelect(to))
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

            if (DlcOwnership.IsLevelSelect(to))
            {
                levelSelect.Value = to;
            }
            else if (!DlcOwnership.IsLevelSelect(SceneManager.GetActiveScene().name) && !string.IsNullOrEmpty(remembered))
            {
                levelSelect.Value = remembered;
            }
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
        if (CurrentScene != "_StartMenu" && (to != CurrentScene || to == from))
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
        if (_transitionHookEnabled && scene != "_StartMenu" && Plugin.Instance.Network.Online)
        {
            if (DlcOwnership.BlockTransition(scene))
            {
                return;
            }

            var frame = UIFrameManager.instance.ActiveFrame;
            var grid = frame != null ? frame.GetComponent<LoadoutUIHelper>() : null;
            var packet = new RequestLevelPacket
            {
                To = scene,
                From = CurrentScene,
                // Carries the presser's fresh-vs-continue choice (RestartLastDay sets false,
                // Start Over sets true) so all peers' save-load passes agree. Only consumed for
                // To==From restarts; normal level entry intentionally ignores it.
                OverwriteSave = MatchSaveLoadHandler.OverwriteCurrentSave,
                PickWeapons = grid != null && grid.inMatch
            };
            
            foreach (var item in PerkManager.instance.CurrentlyEquipped)
            {
                packet.Perks.Add(Equip.Convert(item.name));
            }

            if (Plugin.Instance.Network.Server)
            {
                var id = new SteamNetworkingIdentity();
                id.SetSteamID(Plugin.Instance.Network.Owner);
                PacketHandler.HandlePacket(id, packet);
            }
            else
            {
                Plugin.Instance.Network.Send(packet);
            }

            if (!WaitingForAfterMatchSave)
            {
                // Closing it would stop the end screen before it has saved.
                UIFrameManager.instance.CloseAllFrames();
            }

            return;
        }
        
        CurrentScene = scene;
        InLevelSelect = DlcOwnership.IsLevelSelect(scene);
        Plugin.Log.LogInfo($"Transitioning '{scene}'");
        // While another change is running the game ignores this one.
        if (!self.SceneTransitionIsRunning)
        {
            // Counts once the new scene is there. Restarting a level after leaving the session changes nothing.
            _enteringOnline = (Plugin.Instance.Network.Online || LeftOnlineLevel) && !InLevelSelect && scene != "_StartMenu";
            if (scene != "_StartMenu")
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

    private static GameObject _networkRoot;
    private static void OnSceneChanged(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == CurrentScene)
        {
            _enteredOnline |= _enteringOnline;
            Plugin.Instance.StartCoroutine(LevelLoadQueue.ReadyAfterLoad());
        }

        if (InLevelSelect)
        {
            // Repurpose this into something else.
            //InitializeLevelSelectObjects();
        }
        else if (_networkRoot != null)
        {
            Object.Destroy(_networkRoot);
        }
    }

    private static void InitializeLevelSelectObjects()
    {
        _networkRoot = new GameObject("Network")
        {
            transform = { position = new Vector3(26.3f, 0.0f, 19.0f) }
        };
        var flag = Object.Instantiate(GameObject.Find("Levels/Neuland/Unlocked Level"), _networkRoot.transform);
        flag.transform.localPosition = new Vector3(25.0f - 26.3f, 0.05f, 16.4f - 19.0f);
        // TODO: Add interaction component
        
        var panel = Object.Instantiate(GameObject.Find("Levels/Neuland/Quest Counter"), _networkRoot.transform);
        panel.transform.localPosition = new Vector3(25.0f - 26.3f, 11.2f, 16.4f - 19.0f);
        Object.Destroy(panel.transform.Find("Quests Canvas/Focus Panel").gameObject);
        Object.Destroy(panel.transform.Find("Quests Canvas/Background").gameObject);
        
        var text = panel.transform.Find("Quests Canvas/Cant be Played Panel").gameObject;
        text.transform.localPosition = Vector3.zero;
        text.GetComponentInChildren<TextMeshProUGUI>().text = "Multiplayer";
        text.SetActive(false);

        var interactor = flag.AddComponent<MpFlagInteractor>();
        interactor.Indicator = text;
        interactor.InteractionDistance = 3.5f;
        
        var outline = Object.Instantiate(GameObject.Find("Terrain/LevelOutlines/Pathline"), _networkRoot.transform);
        outline.transform.localPosition = new Vector3(0.0f, 0.05f, 0.0f);
        while (outline.transform.childCount > 0)
        {
            Object.DestroyImmediate(outline.transform.GetChild(0).gameObject);
        }
        
        var outlinePoints = new []
        {
            new Vector3(14.5f - 26.3f, 0.0f, 22.8f - 19.0f),
            new Vector3(22.6f - 26.3f, 0.0f, 6.0f - 19.0f),
            new Vector3(30.7f - 26.3f, 0.0f, 10.1f - 19.0f),
            new Vector3(35.34f - 26.3f, 0.0f, 25.1f - 19.0f),
            new Vector3(28.2f - 26.3f, 0.0f, 31.2f - 19.0f)
        };
        
        foreach (var point in outlinePoints)
        {
            var obj = new GameObject();
            obj.transform.parent = outline.transform;
            obj.transform.localPosition = point;
            obj.transform.localScale = new Vector3(0.2f, 0.4f, 0.4f);
        }
        
        var path = outline.GetComponent<PathMesher>();
        path.UpdateMesh();

        var plane = Object.Instantiate(GameObject.Find("Terrain/Planes/Neuland"), _networkRoot.transform);
        plane.transform.localPosition = new Vector3(0.0f, 0.0f, 0.0f);
        plane.transform.localScale = new Vector3(1, 1, 1);
        plane.transform.rotation = Quaternion.Euler(0, 0, 0);
        var mesh = new Mesh
        {
            name = "Network Land",
            vertices = outlinePoints,
            normals = new []
            {
                Vector3.up,
                Vector3.up,
                Vector3.up,
                Vector3.up,
                Vector3.up
            },
            triangles = new[]
            {
                0, 2, 1,
                0, 3, 2,
                0, 4, 3
            }
        };
        
        var filter = plane.GetComponent<MeshFilter>();
        filter.mesh = mesh;
        
        var renderer = plane.GetComponent<MeshRenderer>();
        renderer.material = new Material(renderer.material)
        {
            color = new Color(0.4f, 0.3f, 0.15f)
        };
    }
}