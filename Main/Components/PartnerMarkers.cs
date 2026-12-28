using System.Collections.Generic;
using BepInEx.Configuration;
using Steamworks;
using ThronefallMP.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ThronefallMP.Components;

// Shows where the other players are: a crown at the edge of the screen, with an arrow and their health, while they are
// out of sight, and how long until they are back while they are knocked out. Also says who is calling the night.
public class PartnerMarkers : MonoBehaviour
{
    public static readonly Color PartnerColor = new(0.45f, 0.85f, 1f);
    // The crown itself is golden.
    private static readonly Color KnockedOutColor = new(0.6f, 0.45f, 0.45f, 0.9f);
    private static readonly Color HealthBackground = new(0f, 0f, 0f, 0.7f);

    private const float IconSize = 44f;
    private const float ArrowDistance = 40f;
    private const float EdgeMargin = 74f;
    private const float HealthOffset = 30f;
    private const float TextOffset = 48f;
    private const int LongestName = 14;
    // Short presses of the same button build and pay; they should not flash a message.
    private const float NightCallShownFrom = 0.15f;

    private class Marker
    {
        public GameObject Pawn;
        public Hp Hp;
        public AutoRevive Revive;
        public RectTransform Root;
        public Image Icon;
        public RectTransform Arrow;
        public GameObject Health;
        public RectTransform HealthFill;
        public TextMeshProUGUI Text;
        public string Name;
        public string Shown;
    }

    private readonly Dictionary<ushort, Marker> _markers = new();
    private readonly List<ushort> _gone = new();
    private ConfigEntry<bool> _enabled;
    private Sprite _crown;
    private Sprite _triangle;
    private RectTransform _layer;
    private GameObject _night;
    private ushort _nightCaller;
    private TextMeshProUGUI _nightText;
    private RectTransform _nightFill;

    private void Awake()
    {
        _enabled = Plugin.Instance.Config.Bind("UI", "PartnerMarker", true,
            "Show where the other players are, and how long until they are back when they are knocked out.");
    }

    private void LateUpdate()
    {
        var frames = UIFrameManager.instance;
        var canvas = ScreenMarkerCanvasHelper.instance;
        var view = Camera.main;
        if (!Plugin.Instance.Network.Online || frames == null || canvas == null || view == null ||
            frames.OnScreenMarkerContainer == null || SceneTransitionManager.instance == null ||
            SceneTransitionManager.instance.SceneTransitionIsRunning)
        {
            HideAll();
            return;
        }

        var parent = Layer(frames.OnScreenMarkerContainer);
        var size = new Vector2(canvas.Height * view.pixelRect.width / view.pixelRect.height, canvas.Height);
        PlayerNetworkData calling = null;
        foreach (var player in Plugin.Instance.PlayerManager.GetAllPlayers())
        {
            if (player.Id == Plugin.Instance.PlayerManager.LocalId || player.Object == null)
            {
                continue;
            }

            if (player.Shared.CallNightFill >= NightCallShownFrom)
            {
                calling = player.Data;
            }

            if (_enabled.Value)
            {
                Show(MarkerFor(player, parent), view, size);
            }
        }

        RemoveOld();
        ShowNightCall(calling, parent, size);
    }

    // Like the game's layer for its enemy markers, but above the night map and the treasure in the corners.
    private RectTransform Layer(RectTransform markers)
    {
        if (_layer != null)
        {
            return _layer;
        }

        _layer = (RectTransform)new GameObject("MP Markers", typeof(RectTransform)).transform;
        _layer.SetParent(markers.parent, false);
        _layer.anchorMin = markers.anchorMin;
        _layer.anchorMax = markers.anchorMax;
        _layer.pivot = markers.pivot;
        _layer.offsetMin = markers.offsetMin;
        _layer.offsetMax = markers.offsetMax;
        var map = markers.parent.Find("Minimap");
        _layer.SetSiblingIndex((map != null ? map : markers).GetSiblingIndex() + 1);
        return _layer;
    }

    private void HideAll()
    {
        foreach (var marker in _markers.Values)
        {
            if (marker.Root != null)
            {
                marker.Root.gameObject.SetActive(false);
            }
        }

        if (_night != null)
        {
            _night.SetActive(false);
        }
    }

    private void RemoveOld()
    {
        _gone.Clear();
        foreach (var marker in _markers)
        {
            var player = Plugin.Instance.PlayerManager.Get(marker.Key);
            if (player == null || player.Object == null || marker.Key == Plugin.Instance.PlayerManager.LocalId || !_enabled.Value)
            {
                _gone.Add(marker.Key);
            }
        }

        foreach (var id in _gone)
        {
            if (_markers[id].Root != null)
            {
                Destroy(_markers[id].Root.gameObject);
            }

            _markers.Remove(id);
        }
    }

    private void Show(Marker marker, Camera view, Vector2 size)
    {
        var knockedOut = marker.Hp != null && marker.Hp.KnockedOut;
        // Above the figure, where the name is.
        var screen = view.WorldToScreenPoint(marker.Pawn.transform.position + Vector3.up * 3f);
        var center = view.pixelRect.size * 0.5f;
        var position = new Vector2(screen.x - center.x, screen.y - center.y) * (size.y / view.pixelRect.height);
        var limit = size * 0.5f - new Vector2(EdgeMargin, EdgeMargin);
        var outside = Mathf.Abs(position.x) > size.x * 0.5f || Mathf.Abs(position.y) > size.y * 0.5f;
        marker.Root.gameObject.SetActive(outside || knockedOut);
        if (!outside && !knockedOut)
        {
            return;
        }

        if (outside)
        {
            // Along the line from the middle of the screen, so that the arrow points the way to walk.
            var scale = Mathf.Min(limit.x / Mathf.Max(1f, Mathf.Abs(position.x)), limit.y / Mathf.Max(1f, Mathf.Abs(position.y)));
            marker.Root.localPosition = position * Mathf.Min(1f, scale);
            var direction = position.normalized;
            marker.Arrow.localPosition = direction * ArrowDistance;
            marker.Arrow.localRotation = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.up, direction));
            // The arrow needs the space below the crown when it points down.
            PlaceLabels(marker, direction.y < 0f ? 1f : -1f);
        }
        else
        {
            marker.Root.localPosition = new Vector2(
                Mathf.Clamp(position.x, -limit.x, limit.x), Mathf.Clamp(position.y, -limit.y, limit.y));
            PlaceLabels(marker, -1f);
        }

        marker.Arrow.gameObject.SetActive(outside);
        marker.Icon.color = knockedOut ? KnockedOutColor : Color.white;
        marker.Health.SetActive(!knockedOut && marker.Hp != null);
        if (marker.Hp != null)
        {
            marker.HealthFill.anchorMax = new Vector2(Mathf.Clamp01(marker.Hp.HpPercentage), 1f);
        }

        var left = knockedOut && marker.Revive != null ? marker.Revive.TimeTillRevive : -1f;
        var text = left > 0f ? $"{marker.Name} {Mathf.CeilToInt(left)}s" : marker.Name;
        if (marker.Shown != text)
        {
            marker.Shown = text;
            marker.Text.text = text;
        }
    }

    private static void PlaceLabels(Marker marker, float side)
    {
        marker.Health.transform.localPosition = new Vector2(0f, side * HealthOffset);
        marker.Text.transform.localPosition = new Vector2(0f, side * TextOffset);
    }

    private static string ShortName(Steamworks.CSteamID player)
    {
        var name = SteamFriends.GetFriendPersonaName(player);
        return name.Length > LongestName ? name.Substring(0, LongestName - 2).TrimEnd() + ".." : name;
    }

    private Marker MarkerFor(Network.PlayerManager.Player player, RectTransform parent)
    {
        if (!_markers.TryGetValue(player.Id, out var marker) || marker.Root == null)
        {
            marker = Create(parent, ShortName(player.SteamID));
            _markers[player.Id] = marker;
        }

        if (marker.Pawn != player.Object)
        {
            // A new level, a new pawn.
            marker.Pawn = player.Object;
            marker.Hp = player.Object.GetComponent<Hp>();
            marker.Revive = player.Object.GetComponent<AutoRevive>();
        }

        return marker;
    }

    private Marker Create(RectTransform parent, string playerName)
    {
        if (_crown == null)
        {
            var crown = Plugin.Instance.TextureRepository.Crown;
            _crown = Sprite.Create(crown, new Rect(0, 0, crown.width, crown.height), new Vector2(0.5f, 0.5f));
            _triangle = CreateTriangle();
        }

        var marker = new Marker { Name = playerName, Root = Box("MP Partner Marker", parent, Vector2.zero, new Vector2(IconSize, IconSize)) };
        marker.Icon = Picture(Box("icon", marker.Root, Vector2.zero, new Vector2(IconSize, IconSize)), _crown, Color.white);
        marker.Icon.preserveAspect = true;
        marker.Arrow = Box("arrow", marker.Root, Vector2.zero, new Vector2(20f, 16f));
        Picture(marker.Arrow, _triangle, PartnerColor);
        var health = Box("health", marker.Root, new Vector2(0f, -HealthOffset), new Vector2(56f, 7f));
        Picture(health, null, HealthBackground);
        marker.Health = health.gameObject;
        marker.HealthFill = Fill(health, PartnerColor);
        marker.Text = Label(marker.Root, new Vector2(0f, -TextOffset), 22f);
        return marker;
    }

    private void ShowNightCall(PlayerNetworkData calling, RectTransform parent, Vector2 size)
    {
        if (calling == null || SceneTransitionManagerInLevelSelect || DayNightCycle.Instance == null ||
            DayNightCycle.Instance.CurrentTimestate != DayNightCycle.Timestate.Day)
        {
            if (_night != null)
            {
                _night.SetActive(false);
            }

            return;
        }

        if (_night == null)
        {
            var root = Box("MP Night Call", parent, Vector2.zero, new Vector2(320f, 8f));
            Picture(root, null, HealthBackground);
            _nightFill = Fill(root, PartnerColor);
            _nightText = Label(root, new Vector2(0f, 26f), 30f);
            _night = root.gameObject;
        }

        ((RectTransform)_night.transform).localPosition = new Vector2(0f, size.y * 0.3f);
        _nightFill.anchorMax = new Vector2(Mathf.Clamp01(calling.SharedData.CallNightFill), 1f);
        if (!_night.activeSelf || _nightCaller != calling.id)
        {
            _nightCaller = calling.id;
            _nightText.text = $"{SteamFriends.GetFriendPersonaName(calling.Player.SteamID)} is calling the night";
            _night.SetActive(true);
        }
    }

    private static bool SceneTransitionManagerInLevelSelect => Patches.SceneTransitionManagerPatch.InLevelSelect;

    private static RectTransform Box(string boxName, Transform parent, Vector2 position, Vector2 size)
    {
        var rect = (RectTransform)new GameObject(boxName, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.localPosition = position;
        return rect;
    }

    private static Image Picture(RectTransform rect, Sprite sprite, Color color)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RectTransform Fill(RectTransform bar, Color color)
    {
        var fill = Box("fill", bar, Vector2.zero, Vector2.zero);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = Vector2.one;
        fill.offsetMin = Vector2.zero;
        fill.offsetMax = Vector2.zero;
        Picture(fill, null, color);
        return fill;
    }

    private static TextMeshProUGUI Label(RectTransform parent, Vector2 position, float fontSize)
    {
        var label = Box("text", parent, position, new Vector2(500f, fontSize * 1.5f)).gameObject.AddComponent<TextMeshProUGUI>();
        label.font = UIManager.DefaultFont;
        label.fontSize = fontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        return label;
    }

    // Points up.
    private static Sprite CreateTriangle()
    {
        const int size = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (var y = 0; y < size; ++y)
        {
            for (var x = 0; x < size; ++x)
            {
                var inside = Mathf.Abs(x - (size - 1) * 0.5f) <= (size - 1 - y) * 0.5f;
                texture.SetPixel(x, y, inside ? Color.white : Color.clear);
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }
}
