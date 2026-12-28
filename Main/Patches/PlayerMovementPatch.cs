using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pathfinding.RVO;
using Rewired;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ThronefallMP.Patches;

static class PlayerMovementPatch
{
    private static readonly int Moving = Animator.StringToHash("Moving");
    private static readonly int Sprinting = Animator.StringToHash("Sprinting");
    
    public static void Apply()
    {
        On.PlayerMovement.Awake += Awake;
        On.PlayerMovement.Start += Start;
        On.PlayerMovement.Update += Update;
        On.PlayerMovement.TeleportTo += TeleportTo;
        On.CameraRig.Start += Start;
    }

    // The rig is relocated in PlayerMovement.Awake, so we deliberately skip vanilla CameraRig.Start (it would
    // re-parent the rig). But vanilla Start also wires the Rewired zoom input, currentTarget, and default zoom
    // that the game's UpdateZoom/Update now require — replicate just those bits here (Start runs once ReInput is
    // ready). Without this, UpdateZoom NREs on a null 'input' and the camera would zoom to targetOrthSize 0.
    private static void Start(On.CameraRig.orig_Start original, CameraRig self)
    {
        var t = Traverse.Create(self);
        t.Field<Transform>("currentTarget").Value = t.Field<Transform>("cameraTarget").Value;
        t.Field<Rewired.Player>("input").Value = Rewired.ReInput.players.GetPlayer(0);
        var zoomLevels = t.Field<float[]>("zoomLevels").Value;
        if (zoomLevels != null && zoomLevels.Length > 0)
        {
            t.Field<float>("targetOrthSize").Value = zoomLevels[0];
        }
        // v2.13: SetCameraShadows (every frame) and OnDestroy need these from vanilla Start.
        // Unity 6: the URP asset type derives from RenderPipelineAsset<T>, which the NuGet Unity 2022 references lack,
        // so the asset is handled untyped.
        object urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
        t.Field("urpSettings").SetValue(urp);
        if (urp != null)
        {
            t.Field<float>("defaultShadowDist").Value = Traverse.Create(urp).Property<float>("shadowDistance").Value;
        }
        var cameras = t.Field<System.Collections.Generic.List<Camera>>("cameras").Value;
        if (cameras != null && cameras.Count > 0)
        {
            t.Field<Vector3>("mainCamLocalPos").Value = cameras[0].transform.localPosition;
        }
    }

    private static void Awake(On.PlayerMovement.orig_Awake original, PlayerMovement self)
    {
        var vanillaPlayer = self.GetComponent<PlayerNetworkData>() == null;
        if (!vanillaPlayer)
        {
            return;
        }
        
        var rig = self.GetComponentInChildren<CameraRig>();
        Traverse.Create(rig).Field<Quaternion>("startRotation").Value = rig.transform.rotation;
        Traverse.Create(rig).Field<Transform>("cameraTarget").Value = rig.transform.parent;
        rig.transform.SetParent(null);
        
        Plugin.Instance.PlayerManager.SetPrefab(self.gameObject);
        self.enabled = false;
        Object.Destroy(self.gameObject);
    }
    
    
    private static void Start(On.PlayerMovement.orig_Start original, PlayerMovement self)
    {
        var vanillaPlayer = self.gameObject.GetComponent<PlayerNetworkData>() == null;
        if (!vanillaPlayer)
        {
            original(self);
            // Where MoveScript puts a player who fell through the map.
            var player = self.GetComponent<PlayerNetworkData>().Player;
            if (player != null)
            {
                Traverse.Create(self).Field<Vector3>("startPosition").Value = player.SpawnLocation;
            }
        }
    }

    private static void Update(On.PlayerMovement.orig_Update original, PlayerMovement self)
    {
        var playerNetworkData = self.GetComponent<PlayerNetworkData>();
        if (playerNetworkData == null)
        {
            return;
        }

        // Vanilla sets the PlayerMovement.instance singleton in Awake, which we skip for networked players.
        // Various vanilla systems (e.g. MinimapRenderer.DrawPlayer) read it, so point it at the local player.
        if (playerNetworkData.IsLocal && PlayerMovement.instance != self)
        {
            PlayerMovement.instance = self;
        }

        // Only alone: the speed of the others would stay as it is.
        if (playerNetworkData.IsLocal && !Plugin.Instance.Network.Online &&
            ReInput.players.GetPlayer(0).GetButtonDown("Change Timescale"))
        {
            PlayerMovement.ToggleTimeScale();
        }

        var fields = Traverse.Create(self);
        if (fields.Field<Transform>("viewTransform").Value == null)
        {
            return;
        }

        if (self is PlayerBallMovement)
        {
            MoveBall(self, playerNetworkData);
            return;
        }

        var data = playerNetworkData.SharedData;
        var input = PlayerInput(playerNetworkData);
        var sprinting = UpdateSprinting(self, playerNetworkData);

        // Slow sources (e.g. the Blood Wand self-slow) call PlayerMovement.Slow locally on the machine they run on,
        // writing slowedFor. The OWNER derives Slowed from its own slowedFor and the input sync carries it to the
        // host and other peers; the server also derives it for its own view. NOTE: a slow applied host-side to a
        // REMOTE pawn does not reach that pawn's owner (input sync never echoes a player's own data back), so what slows
        // a pawn has to run on its owner's machine as well (see SpearPatch).
        var slowedFor = fields.Field<float>("slowedFor");
        if (Plugin.Instance.Network.Server || playerNetworkData.IsLocal)
        {
            data.Slowed = slowedFor.Value > Time.deltaTime;
        }
        else
        {
            slowedFor.Value = data.Slowed ? 2f * Time.deltaTime : -1f;
        }

        // The game's own movement: day and night speeds, the speed while dead, gravity, slows and perks.
        self.MoveScript(input);

        // Match vanilla: only push velocity into the RVO agent when the controller is enabled. On the overworld
        // the RVO agent isn't registered with a simulator, and set_velocity NREs otherwise.
        var velocity = self.Velocity;
        var rvoController = fields.Field<RVOController>("rvoController").Value;
        if (rvoController != null && rvoController.enabled)
        {
            rvoController.velocity = velocity;
        }

        velocity.y = 0f;
        var moving = velocity.sqrMagnitude > 0.1f;
        fields.Field<bool>("moving").Value = moving;
        var desiredMeshRotation = fields.Field<Quaternion>("desiredMeshRotation");
        if (moving)
        {
            desiredMeshRotation.Value = Quaternion.LookRotation(velocity.normalized, Vector3.up);
        }
        if (desiredMeshRotation.Value != self.meshParent.rotation)
        {
            self.meshParent.rotation = Quaternion.RotateTowards(self.meshParent.rotation, desiredMeshRotation.Value, self.maxMeshRotationSpeed * Time.deltaTime);
        }

        self.meshAnimator.SetBool(Moving, moving);
        self.meshAnimator.SetBool(Sprinting, sprinting);
    }

    private static bool UpdateSprinting(PlayerMovement self, PlayerNetworkData playerData)
    {
        var fields = Traverse.Create(self);
        var hp = fields.Field<Hp>("hp").Value;
        var sprinting = playerData.SharedData.SprintButton
            && (hp.HpPercentage >= 1f || fields.Field<bool>("canAlwaysSprintEquipped").Value);
        fields.Field<bool>("sprinting").Value = sprinting;
        return sprinting;
    }

    private static Vector2 PlayerInput(PlayerNetworkData data)
    {
        return LocalGamestate.Instance.PlayerFrozen && data.IsLocal
            ? Vector2.zero
            : new Vector2(data.SharedData.MoveVertical, data.SharedData.MoveHorizontal);
    }

    // The bowling challenge has one ball in the level, outside the player object, so every pawn sits in the same ball.
    // Each machine moves it once per frame with everybody's input together; PositionSync corrects the clients.
    private static void MoveBall(PlayerMovement self, PlayerNetworkData data)
    {
        if (!data.IsLocal)
        {
            return;
        }

        var input = Vector2.zero;
        foreach (var pawn in Plugin.Instance.PlayerManager.GetAllPlayerData())
        {
            if (pawn != null)
            {
                input += PlayerInput(pawn);
            }
        }

        UpdateSprinting(self, data);
        // The ball hurts what it hits as long as somebody is alive in it.
        var dead = self.Dead;
        self.Dead = Plugin.Instance.PlayerManager.GetAllPlayers()
            .All(p => p.Object == null || p.Object.GetComponent<Hp>().KnockedOut);
        try
        {
            self.MoveScript(Vector2.ClampMagnitude(input, 1f));
        }
        finally
        {
            self.Dead = dead;
        }
    }

    private static void TeleportTo(On.PlayerMovement.orig_TeleportTo original, PlayerMovement self, Vector3 position)
    {
        // On the level-select hub, TelePlayer moves the player to the level they came from. It still holds the vanilla
        // player object, which our Awake destroyed and replaced, so move our own pawn instead. Every peer does this for
        // its own pawn.
        if (self == null)
        {
            var local = Plugin.Instance.PlayerManager.LocalPlayer;
            var pawn = local?.Object != null ? local.Object.GetComponent<PlayerMovement>() : null;
            if (SceneTransitionManagerPatch.InLevelSelect && pawn != null)
            {
                pawn.TeleportTo(Network.PlayerManager.SpawnPoint(position, local.SpawnID));
            }

            return;
        }

        var playerNetworkData = self.GetComponent<PlayerNetworkData>();
        if (playerNetworkData == null)
        {
            return;
        }

        if (playerNetworkData.IsLocal)
        {
            var packet = new TeleportPlayerPacket
            {
                PlayerId = playerNetworkData.id,
                Position = position
            };
            Plugin.Instance.Network.Send(packet);
        }
        
        original(self, position);
    }
}
