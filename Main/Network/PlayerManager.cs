using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network.Packets.Game;
using ThronefallMP.Patches;
using ThronefallMP.Utils;
using TMPro;
using UnityEngine;

namespace ThronefallMP.Network;

public class PlayerManager
{
    public delegate void PlayerDelegate(Player player);

    public event PlayerDelegate OnPlayerAdded;
    public event PlayerDelegate OnPlayerInstantiated;
    public event PlayerDelegate OnPlayerRemoved;
    public event PlayerDelegate OnPlayerPingUpdated;
    
    public class Player
    {
        private uint _ping;
        
        public ushort Id;
        public CSteamID SteamID;
        public byte SpawnID;
        public GameObject Object;
        public PlayerNetworkData Data;
        public readonly PlayerNetworkData.Shared Shared = new();
        public CharacterController Controller;
        public Equipment Weapon = Equipment.LongBow;
        public OutfitPacket Outfit;

        public uint Ping
        {
            get => _ping;
            set
            {
                _ping = value;
                Plugin.Instance.PlayerManager.OnPlayerPingUpdated?.Invoke(this);
            }
        }
        
        public Vector3 SpawnLocation => SpawnPoint(Plugin.Instance.PlayerManager.SpawnLocation, SpawnID);
    }

    private ushort _localId;
    public ushort LocalId
    {
        get => _localId;
        set
        {
            _localId = value;
            Plugin.Log.LogInfoFiltered("Network", $"Local player set to {value}");
        }
    }

    public Player LocalPlayer => _players.TryGetValue(LocalId, out var value) ? value : null;
    
    private Dictionary<int, Player> _players = new();
    private Dictionary<CSteamID, Player> _steamToPlayer = new();
    private GameObject _playerContainer;
    private GameObject _playerPrefab;

    private Vector3 _spawn;

    public Vector3 SpawnLocation
    {
        get => _spawn;
        set
        {
            _spawn = value;
            foreach (var pair in _players)
            {
                if (pair.Value.Object != null)
                {
                    pair.Value.Object.transform.position = pair.Value.SpawnLocation;
                }
            }
        }
    }
    
    // Together the players stand around the game's own spot, alone right on it.
    public static Vector3 SpawnPoint(Vector3 position, int spawnId)
    {
        return Plugin.Instance.Network.Online ? Helpers.GetSpawnLocation(position, spawnId) : position;
    }

    public ushort GenerateID()
    {
        ushort id;
        do { id = (ushort)Random.Range(0, ushort.MaxValue); }
        while (_players.ContainsKey(id));
        return id;
    }
    
    public Player CreateOrGet(CSteamID steamId, ushort id)
    {
        if (!_players.TryGetValue(id, out var player))
        {
            Plugin.Log.LogInfo($"Creating player {steamId}:{id}");
            player = new Player
            {
                Id = id,
                SteamID = steamId
            };
        
            _players[id] = player;
            _steamToPlayer[steamId] = player;
            OnPlayerAdded?.Invoke(player);
        }
        else
        {
            Plugin.Log.LogInfo($"Updating Player {steamId}:{id}");
        }

        return player;
    }

    public void Remove(int player)
    {
        if (!_players.ContainsKey(player))
        {
            return;
        }
        
        // TODO: Add a smoke poof effect when a player is destroyed.
        var data = _players[player];
        OnPlayerRemoved?.Invoke(data);
        Plugin.Log.LogInfo($"Destroying player {data.SteamID}:{player}");
        LeaveLevel(data.Object);
        Object.Destroy(data.Object);
        _steamToPlayer.Remove(data.SteamID);
        _players.Remove(player);
        // A choice of somebody who left must not decide over the others' level start.
        LoadoutState.Forget((ushort)player);
        
        // TODO: Update spawn ids.
    }

    // What a pawn leaves behind when its player quits inside a level.
    private static void LeaveLevel(GameObject pawn)
    {
        if (pawn == null || TagManager.instance == null)
        {
            return;
        }

        // Units that followed it would stand still, out of the fight, until somebody called them.
        var command = pawn.GetComponent<CommandUnits>();
        if (command != null)
        {
            if (Plugin.Instance.Network.Server && command.PlayerUnitsCommanding.Count > 0)
            {
                // Spread out and on the ground, as if the player had placed them here. The others are told.
                command.commanding = true;
                command.PlaceCommandedUnitsAndCalculateTargetPositions(false);
            }

            foreach (var unit in command.PlayerUnitsCommanding.Where(u => u != null).ToArray())
            {
                CommandUnitsPatch.PlaceUnit(command, unit, unit.HomePosition);
            }

            command.commanding = false;
        }

        foreach (var enemy in TagManager.instance.EnemyUnits)
        {
            var movement = enemy != null ? enemy.GetComponent<PathfindMovementEnemy>() : null;
            if (movement == null)
            {
                continue;
            }

            var traverse = Traverse.Create(movement);
            var attacker = traverse.Field<TaggedObject>("agroPlayerTarget");
            if (attacker.Value != null && attacker.Value.transform.IsChildOf(pawn.transform))
            {
                // The pawn is still there until the end of the frame and would be chosen again.
                attacker.Value = null;
                traverse.Field<float>("remainingPlayerAgroTime").Value = 0f;
            }

            var target = traverse.Field<TaggedObject>("seekToTaggedObj");
            if (target.Value != null && target.Value.transform.IsChildOf(pawn.transform))
            {
                // Looks for somebody else at once instead of running after a pawn that is gone.
                target.Value = null;
                traverse.Field<bool>("currentlyChasingPlayer").Value = false;
                traverse.Field<float>("recalculatePathCooldown").Value = 0f;
            }
        }

        ForgetTags(pawn);
    }

    // The pawns go with the scene. What they were doing must not go on: a machine that has loaded earlier kept moving the
    // other player's new pawn, and calling units for it, with the last input from before.
    public void LeaveScene()
    {
        foreach (var player in _players.Values)
        {
            player.Shared.Set(new PlayerNetworkData.Shared());
            if (player.Object == null)
            {
                continue;
            }

            // It is only gone at the end of the frame and would read the input once more.
            player.Data.enabled = false;
            ForgetTags(player.Object);
            Object.Destroy(player.Object);
        }
    }

    // A TaggedObject only leaves the TagManager when it is disabled, which does not happen to one that is destroyed
    // while inactive, and never leaves its list of players: gates and pushing then trip over the destroyed pawn.
    public static void ForgetTags(GameObject pawn)
    {
        if (TagManager.instance == null)
        {
            return;
        }

        var players = Traverse.Create(TagManager.instance).Field<List<TaggedObject>>("bufferedPlayers").Value;
        foreach (var tagged in pawn.GetComponentsInChildren<TaggedObject>(true))
        {
            TagManager.instance.RemoveTaggedObject(tagged);
            players?.Remove(tagged);
        }
    }

    public bool InstantiatePlayer(Player player, Vector3 position)
    {
        // Between two scenes the container of the old one is gone. SetPrefab makes everybody in the new one.
        if (_playerPrefab == null || _playerContainer == null)
        {
            return false;
        }

        if (player.Object != null)
        {
            Object.Destroy(player.Object);
        }
        
        Plugin.Log.LogInfo($"Instantiating player {player.SteamID}:{player.Id} at {player.SpawnLocation}");
        player.Object = Object.Instantiate(_playerPrefab, _playerContainer.transform);
        player.Controller = player.Object.GetComponent<CharacterController>();
        player.Data = player.Object.GetComponent<PlayerNetworkData>();
        player.Data.Player = player;
        player.Data.SharedData = player.Shared;
        player.Data.id = player.Id;
        
        var identifier = player.Object.GetComponent<Identifier>();
        identifier.SetIdentity(IdentifierType.Player, player.Id);
        player.Object.transform.position = position;
        player.Object.SetActive(true);

        // Vanilla sets the PlayerMovement.instance singleton in Awake, which networked players skip. Several
        // vanilla systems read it (e.g. MinimapRenderer.DrawPlayer), so bind it to the local player here.
        if (player.Id == LocalId)
        {
            var movement = player.Object.GetComponent<PlayerMovement>();
            if (movement != null)
            {
                PlayerMovement.instance = movement;
            }
        }
        else
        {
            PartnerSounds.AddTo(player.Object);
            ManualAttackPatch.HideMarkers(player.Object);
        }

        var label = new GameObject($"player_{player.Id}_label");
        label.SetActive(false);
        label.AddComponent<TextMeshPro>();
        var follower = label.AddComponent<PlayerLabelFollower>();
        follower.TargetPlayer = player.Id;
        label.SetActive(true);
        OnPlayerInstantiated?.Invoke(player);
        return true;
    }

    public Player Get(int id)
    {
        return _players.TryGetValue(id, out var player) ? player : null;
    }

    public Player Get(CSteamID id)
    {
        return _steamToPlayer.TryGetValue(id, out var player) ? player : null;
    }

    public IEnumerable<Player> GetAllPlayers()
    {
        return _players.Select(p => p.Value);
    }

    public IEnumerable<PlayerNetworkData> GetAllPlayerData()
    {
        return _players.Select(p => p.Value.Data);
    }

    public void SetPrefab(GameObject prefab)
    {
        if (_playerPrefab != null)
        {
            Object.Destroy(_playerPrefab);
            _playerPrefab = null;
        }

        if (prefab == null)
        {
            return;
        }
        
        _playerContainer = prefab.transform.parent.gameObject;
        _playerPrefab = Helpers.InstantiateDisabled(prefab, Plugin.Instance.transform, worldPositionStays: true);
        
        var data = _playerPrefab.AddComponent<PlayerNetworkData>();
        data.id = 0;
        _playerPrefab.AddComponent<Identifier>();
        
        
        Plugin.Log.LogInfo("Initialized player prefab");

        SpawnLocation = prefab.transform.position;
        foreach (var player in _players)
        {
            InstantiatePlayer(player.Value, player.Value.SpawnLocation);
        }
    }

    public void Clear()
    {
        foreach (var pair in _players)
        {
            if (pair.Value.Object != null)
            {
                ForgetTags(pair.Value.Object);
                Object.Destroy(pair.Value.Object);
            }
        }
        
        _players.Clear();
        _steamToPlayer.Clear();
    }
}