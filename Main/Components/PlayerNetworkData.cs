using System;
using HarmonyLib;
using Rewired;
using ThronefallMP.UI;
using ThronefallMP.Utils;
using UnityEngine;

namespace ThronefallMP.Components;

public class PlayerNetworkData : MonoBehaviour
{
    public class Shared
    {
        public float MoveHorizontal;
        public float MoveVertical;
        public bool SprintButton;
        public bool InteractButton;
        public bool CallNightButton;
        public float CallNightFill;
        public bool CommandUnitsButton;
        public bool Slowed;
        public bool SelectAllArmy;
        public bool SelectAllMelee;
        public bool SelectAllRanged;
        public bool SelectAllHeroes;
        public bool SmartCommandButton;

        public void Set(Shared a)
        {
            MoveHorizontal = a.MoveHorizontal;
            MoveVertical = a.MoveVertical;
            SprintButton = a.SprintButton;
            InteractButton = a.InteractButton;
            CallNightButton = a.CallNightButton;
            CallNightFill = a.CallNightFill;
            CommandUnitsButton = a.CommandUnitsButton;
            Slowed = a.Slowed;
            SelectAllArmy = a.SelectAllArmy;
            SelectAllMelee = a.SelectAllMelee;
            SelectAllRanged = a.SelectAllRanged;
            SelectAllHeroes = a.SelectAllHeroes;
            SmartCommandButton = a.SmartCommandButton;
        }

        public bool Compare(Shared b)
        {
            return Math.Abs(MoveHorizontal - b.MoveHorizontal) < Helpers.Epsilon
                && Math.Abs(MoveVertical - b.MoveVertical) < Helpers.Epsilon
                && SprintButton == b.SprintButton
                && InteractButton == b.InteractButton
                && CallNightButton == b.CallNightButton
                && Math.Abs(CallNightFill - b.CallNightFill) < Helpers.Epsilon
                && CommandUnitsButton == b.CommandUnitsButton
                && Slowed == b.Slowed
                && SelectAllArmy == b.SelectAllArmy
                && SelectAllMelee == b.SelectAllMelee
                && SelectAllRanged == b.SelectAllRanged
                && SelectAllHeroes == b.SelectAllHeroes
                && SmartCommandButton == b.SmartCommandButton;
        }
    }

    public const float NightFillSteps = 20f;

    public ushort id;
    public Network.PlayerManager.Player Player;

    public bool IsLocal => Plugin.Instance.PlayerManager.LocalId == id;

    // Shared variables
    public Shared SharedData = new();

    // Local variables
    public bool PlayerScepterInteractLast { get; set; }
    // Set while a Barrage lasts, see BarrageSpeedPatch.
    public (float speed, float sprintSpeed)? SpeedBeforeBarrage { get; set; }
    // When another player's ability was last used here.
    public float AbilityUsedAt { get; set; } = float.MinValue;
    public bool CallNightLast { get; set; }
    public bool CommandUnitsButtonLast { get; set; }
    public bool SelectAllArmyLast { get; set; }
    public bool SelectAllMeleeLast { get; set; }
    public bool SelectAllRangedLast { get; set; }
    public bool SelectAllHeroesLast { get; set; }
    // "Command Units Toggle" keeps the command button pressed until it is used again or the units are placed.
    public bool CommandUnitsToggledOn { get; set; }
    // The same for "Sprint Toggle". Only the owner knows: a machine that missed a press had it the wrong way round for the
    // rest of the level.
    private bool _sprintToggledOn;

    private void Update()
    {
        if (!IsLocal)
        {
            return;
        }

        var frozen = LocalGamestate.Instance.PlayerFrozen;
        // Walking and commanding go on behind a message; the buttons that operate it belong to it.
        var menu = MenuNavigator.BlocksWorldButtons;
        var input = ReInput.players.GetPlayer(0);
        SharedData.MoveHorizontal = frozen ? 0f : input.GetAxis("Move Horizontal");
        SharedData.MoveVertical = frozen ? 0f : input.GetAxis("Move Vertical");
        if (!frozen && input.GetButton("Move Towards Mouse"))
        {
            var direction = Vector2.ClampMagnitude(
                (Vector2)Input.mousePosition - new Vector2(Screen.width / 2f, Screen.height / 2f), 1f);
            SharedData.MoveHorizontal = direction.x;
            SharedData.MoveVertical = direction.y;
        }

        if (!frozen && input.GetButtonDown("Sprint Toggle"))
        {
            _sprintToggledOn = !_sprintToggledOn;
        }

        var sprintButton = input.GetButton("Sprint");
        if (sprintButton)
        {
            _sprintToggledOn = false;
        }

        SharedData.SprintButton = !frozen && (sprintButton || _sprintToggledOn);
        SharedData.InteractButton = !frozen && !menu && input.GetButton("Interact");
        SharedData.CallNightButton = !frozen && !menu && input.GetButton("Call Night");
        // In steps, so that it is not a new message every frame.
        SharedData.CallNightFill = frozen
            ? 0f
            // The game lets it run a little below zero after nightfall.
            : Mathf.Round(Mathf.Clamp01(Traverse.Create(NightCall.instance).Field<float>("currentFill").Value) * NightFillSteps) /
              NightFillSteps;
        if (!frozen && input.GetButtonDown("Command Units Toggle"))
        {
            CommandUnitsToggledOn = !CommandUnitsToggledOn;
        }

        var commandButton = input.GetButton("Command Units");
        if (commandButton)
        {
            CommandUnitsToggledOn = false;
        }

        SharedData.SmartCommandButton = !frozen && !menu && input.GetButton("Smart Command Units");
        SharedData.CommandUnitsButton = !frozen && (commandButton || SharedData.SmartCommandButton || CommandUnitsToggledOn);
        // Group-select hotkeys (1/2/3/4). Held state rather than GetButtonDown: the input sync sends
        // state changes, and the receiving side edge-detects via the *Last fields.
        SharedData.SelectAllArmy = !frozen && !menu && input.GetButton("Select All Army");
        SharedData.SelectAllMelee = !frozen && !menu && input.GetButton("Select All Melee");
        SharedData.SelectAllRanged = !frozen && !menu && input.GetButton("Select All Ranged");
        SharedData.SelectAllHeroes = !frozen && !menu && input.GetButton("Select All Heroes");
    }
}
