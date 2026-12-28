using System.Collections.Generic;
using System.Linq;
using Rewired;
using Steamworks;
using ThronefallMP.UI.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ThronefallMP.UI;

// Controller and keyboard control for the mod's own screens, through the same Rewired actions as the game's menus.
// Unity's input module, which these screens relied on before, reads the old input axes: those have no D-pad at all.
public class MenuNavigator : MonoBehaviour
{
    private static readonly (string Action, bool Negative, MoveDirection Direction)[] Directions =
    {
        ("Menu Right", false, MoveDirection.Right),
        ("Menu Left", false, MoveDirection.Left),
        ("Menu Up", false, MoveDirection.Up),
        ("Menu Down", false, MoveDirection.Down),
        ("Move Horizontal", false, MoveDirection.Right),
        ("Move Horizontal", true, MoveDirection.Left),
        ("Move Vertical", false, MoveDirection.Up),
        ("Move Vertical", true, MoveDirection.Down)
    };

    private static readonly string[] MenuButtons = { "Menu Apply", "Interact", "Cancel" };
    private static readonly string[] WorldButtons = { "Interact", "Cancel", "Call Night", "Smart Command Units" };

    private const float FramePadding = 8f;
    private const float PointerMoveThreshold = 8f;
    private const float KeyboardCloseDelay = 0.3f;

    private static int _lastActiveFrame = -10;
    private static bool _blocksWorldButtons;

    // True while a mod screen is open or a chat message is typed, and in the frame that ends: the press that closed it is
    // still "down" for the game's menus in that frame.
    public static bool BlocksGameMenus =>
        UIManager.TopScreen != null || Time.frameCount - _lastActiveFrame <= 1 || ChatKeepsKeyboard;

    public static bool ChatKeepsKeyboard => UIManager.ChatPanel != null && UIManager.ChatPanel.KeepsKeyboard;

    // The buttons that operate a mod screen also build, attack, start the night and call units. They count for the game
    // again once they were released.
    public static bool BlocksWorldButtons => _blocksWorldButtons || UIManager.TopScreen != null;

    private BaseUI _top;
    private EventSystem _eventSystem;
    private float _openedAt;
    private bool _buttonsArmed;
    private bool _directionsArmed;
    private Vector2? _lastPosition;
    private bool _wasTypingChat;

    private bool _pointerInUse;
    private Vector2 _pointerPosition;
    private RectTransform _frame;

    private bool _wasEditing;
    private ControllerType? _editStartedWith;
    private bool _keyboardOpen;
    private float? _keyboardClosedAt;
    private Callback<FloatingGamepadTextInputDismissed_t> _keyboardDismissed;

    private void Update()
    {
        if (!ReInput.isReady)
        {
            return;
        }

        var input = ReInput.players.GetPlayer(0);
        var top = UIManager.TopScreen;
        // By reference: a closed dialog is destroyed, which Unity's comparison calls equal to null.
        if (!ReferenceEquals(top, _top))
        {
            ChangeTop(top, input);
        }

        if (top == null || EventSystem.current == null)
        {
            // Also after a chat message: the controller's B closes the box and calls units.
            _blocksWorldButtons = ChatKeepsKeyboard ||
                                  (_blocksWorldButtons && (BlocksGameMenus || AnyHeld(input, WorldButtons)));
            return;
        }

        _lastActiveFrame = Time.frameCount;
        _blocksWorldButtons = true;
        // The chat box keeps the keyboard until it closes. The Enter that closed it is still down in that frame.
        var typingChat = UIManager.ChatPanel.Typing;
        if (typingChat || _wasTypingChat)
        {
            _wasTypingChat = typingChat;
            return;
        }

        var selected = KeepSelection(top);
        UpdatePointer();
        var field = selected as TMP_InputField;
        var editing = field != null && field.isFocused;
        // The Esc or Enter that ended typing is still down in this frame.
        var editingEnded = _wasEditing && !editing;
        if (editing != _wasEditing)
        {
            // What opened or closed the field, and a direction held meanwhile, must be let go first.
            _buttonsArmed = false;
            _directionsArmed = false;
        }

        if (editing && !_wasEditing)
        {
            EditingStarted(field);
        }

        _wasEditing = editing;
        if (editingEnded)
        {
            HideKeyboard();
            return;
        }

        if (editing && _keyboardClosedAt.HasValue && Time.unscaledTime - _keyboardClosedAt.Value > KeyboardCloseDelay)
        {
            _keyboardClosedAt = null;
            field.DeactivateInputField();
            return;
        }

        // The keyboard's keys are text while a field is being edited; the controller can always leave it.
        HandleInput(top, input, selected, editing ? field : null);
    }

    private void LateUpdate()
    {
        UpdateFrame();
    }

    // Nothing is selected while a screen waits with its controls hidden; B still works then.
    private void HandleInput(BaseUI top, Player input, Selectable selected, TMP_InputField editing)
    {
        var apply = Pressed(input, "Menu Apply", editing) || Pressed(input, "Interact", editing);
        var cancel = Pressed(input, "Cancel", editing);
        if (!_buttonsArmed)
        {
            // A press from before the screen opened does not count, nor does holding on to it.
            _buttonsArmed = Time.unscaledTime - _openedAt >= top.InputDelay &&
                            !AnyHeld(input, MenuButtons);
        }
        else if (cancel || (apply && !_keyboardOpen))
        {
            UsePointer(false);
            if (editing != null)
            {
                editing.DeactivateInputField();
            }
            else if (cancel)
            {
                top.OnBack();
            }
            else if (selected != null)
            {
                Apply(selected, FromController(input, "Menu Apply") || FromController(input, "Interact"));
            }

            return;
        }

        var direction = ReadDirection(input, editing, out var fresh);
        if (!_directionsArmed)
        {
            _directionsArmed = !DirectionHeld(input);
        }
        // While Steam's keyboard is open the controller operates that; only B is left as a way out.
        else if (direction != MoveDirection.None && !_keyboardOpen && selected != null)
        {
            UsePointer(false);
            if (editing != null)
            {
                editing.DeactivateInputField();
                HideKeyboard();
                _wasEditing = false;
            }

            Move(top, selected, direction, fresh);
        }
    }

    private void Apply(Selectable selected, bool fromController)
    {
        if (selected is TMP_InputField field)
        {
            _editStartedWith = fromController ? ControllerType.Joystick : ControllerType.Keyboard;
            field.ActivateInputField();
            return;
        }

        ExecuteEvents.Execute(selected.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
    }

    private void Move(BaseUI top, Selectable selected, MoveDirection direction, bool fresh)
    {
        if (top.OnMove(selected, direction))
        {
            ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonSelect);
            return;
        }

        var items = Items(top);
        var current = items.IndexOf(selected);
        if (current < 0)
        {
            return;
        }

        var rects = items.ConvertAll(i => top.NavigationRect(i, LocalRect((RectTransform)i.transform)));
        // Holding a direction stops at the end; pressing it again continues on the other side.
        var next = MenuGeometry.Next(rects, current, direction, fresh);
        if (next != current)
        {
            Select(top, items[next]);
            ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonSelect);
        }
    }

    public void Select(BaseUI top, Selectable selectable)
    {
        EventSystem.current.SetSelectedGameObject(selectable.gameObject);
        top.LastSelection = selectable;
        _lastPosition = LocalRect((RectTransform)selectable.transform).center;
        top.OnSelectionMoved(selectable);
    }

    private void ChangeTop(BaseUI top, Player input)
    {
        HideKeyboard();
        _top = top;
        _openedAt = Time.unscaledTime;
        _buttonsArmed = false;
        _directionsArmed = false;
        _lastPosition = null;
        _wasEditing = false;
        _editStartedWith = null;
        if (top == null)
        {
            if (_eventSystem != null)
            {
                _eventSystem.sendNavigationEvents = true;
            }

            _eventSystem = null;
            return;
        }

        if (EventSystem.current == null)
        {
            return;
        }

        // Or every stick movement and press would count twice.
        _eventSystem = EventSystem.current;
        _eventSystem.sendNavigationEvents = false;
        var last = input.controllers.GetLastActiveController();
        _pointerPosition = Input.mousePosition;
        _pointerInUse = last != null && last.type == ControllerType.Mouse;
        if (UIManager.ChatPanel.Typing)
        {
            return;
        }

        // A screen that was open before may still be "selected"; only a new selection highlights it.
        _eventSystem.SetSelectedGameObject(null);
        var selected = KeepSelection(top);
        if (selected is TMP_InputField field && (last == null || last.type != ControllerType.Joystick))
        {
            // Opened to type something, so with a keyboard that can start right away.
            _editStartedWith = last?.type == ControllerType.Keyboard ? ControllerType.Keyboard : null;
            field.ActivateInputField();
        }
    }

    // There is always something selected, or a controller would have nothing to move from. The selected element can go
    // away at any time (a lobby closes, the list refreshes), and clicking next to a button deselects.
    private Selectable KeepSelection(BaseUI top)
    {
        var current = EventSystem.current.currentSelectedGameObject;
        var selected = current != null ? current.GetComponent<Selectable>() : null;
        if (IsUsable(top, selected))
        {
            top.LastSelection = selected;
            _lastPosition = LocalRect((RectTransform)selected.transform).center;
            return selected;
        }

        selected = top.LastSelection;
        if (!IsUsable(top, selected))
        {
            var items = Items(top);
            if (items.Count == 0)
            {
                return null;
            }

            top.LastSelection = null;
            selected = _lastPosition.HasValue
                ? items[MenuGeometry.Nearest(items.ConvertAll(i => LocalRect((RectTransform)i.transform)), _lastPosition.Value)]
                : IsUsable(top, top.DefaultSelection) ? top.DefaultSelection : items[0];
        }

        if (selected == top.LastSelection)
        {
            // Nothing moved, so the list under a finger or the mouse must not scroll either.
            EventSystem.current.SetSelectedGameObject(selected.gameObject);
        }
        else
        {
            Select(top, selected);
        }

        return selected;
    }

    private static List<Selectable> Items(BaseUI top)
    {
        var items = new List<Selectable>(top.PanelRoot.GetComponentsInChildren<Selectable>());
        items.RemoveAll(i => !IsUsable(top, i));
        return items;
    }

    private static bool IsUsable(BaseUI top, Selectable selectable) =>
        selectable != null && selectable.IsActive() && selectable.IsInteractable() &&
        selectable.transform.IsChildOf(top.PanelRoot.transform);

    private static bool Pressed(Player input, string action, bool controllerOnly) =>
        input.GetButtonDown(action) &&
        (controllerOnly
            ? FromController(input, action)
            // Clicks reach the buttons themselves.
            : !input.IsCurrentInputSource(action, ControllerType.Mouse));

    public static bool AnyMenuInputHeld()
    {
        var input = ReInput.players.GetPlayer(0);
        return AnyHeld(input, MenuButtons) || Input.GetMouseButton(0) ||
               Directions.Any(d => d.Negative ? input.GetNegativeButton(d.Action) : input.GetButton(d.Action));
    }

    private static bool AnyHeld(Player input, string[] actions)
    {
        foreach (var action in actions)
        {
            if (input.GetButton(action))
            {
                return true;
            }
        }

        return false;
    }

    private static bool FromController(Player input, string action) =>
        input.IsCurrentInputSource(action, ControllerType.Joystick);

    private static MoveDirection ReadDirection(Player input, bool controllerOnly, out bool fresh)
    {
        foreach (var (action, negative, direction) in Directions)
        {
            if (!(negative ? input.GetNegativeButtonRepeating(action) : input.GetButtonRepeating(action)) ||
                (controllerOnly && !FromController(input, action)))
            {
                continue;
            }

            fresh = negative ? input.GetNegativeButtonDown(action) : input.GetButtonDown(action);
            return direction;
        }

        fresh = false;
        return MoveDirection.None;
    }

    private static bool DirectionHeld(Player input)
    {
        foreach (var (action, negative, _) in Directions)
        {
            if (negative ? input.GetNegativeButton(action) : input.GetButton(action))
            {
                return true;
            }
        }

        return false;
    }

    // A rectangle in the coordinates of the mod's UI root, which every screen fills.
    public static Rect LocalRect(RectTransform transform) => LocalRect(transform, transform.rect);

    private static Rect LocalRect(RectTransform transform, Rect rect)
    {
        var root = UIManager.Root;
        var a = root.InverseTransformPoint(transform.TransformPoint(rect.min));
        var b = root.InverseTransformPoint(transform.TransformPoint(rect.max));
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    // Text entry

    private void EditingStarted(TMP_InputField field)
    {
        // Without a controller in play a tap on the Steam Deck's screen is the one case with no keyboard at hand.
        var needsKeyboard = _editStartedWith == ControllerType.Joystick ||
                            (_editStartedWith == null && SteamManager.Initialized && SteamUtils.IsSteamRunningOnSteamDeck());
        _editStartedWith = null;
        _keyboardClosedAt = null;
        if (!needsKeyboard || !SteamManager.Initialized)
        {
            return;
        }

        _keyboardDismissed ??= Callback<FloatingGamepadTextInputDismissed_t>.Create(OnKeyboardDismissed);
        var corners = new Vector3[4];
        ((RectTransform)field.transform).GetWorldCorners(corners);
        var mode = field.contentType is TMP_InputField.ContentType.DecimalNumber or TMP_InputField.ContentType.IntegerNumber
            ? EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeNumeric
            : EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeSingleLine;
        _keyboardOpen = SteamUtils.ShowFloatingGamepadTextInput(
            mode,
            (int)corners[1].x,
            (int)(Screen.height - corners[1].y),
            (int)(corners[2].x - corners[1].x),
            (int)(corners[1].y - corners[0].y));
        Plugin.Log.LogInfo($"Menu> on-screen keyboard for '{field.name}': {(_keyboardOpen ? "shown" : "not available")}");
    }

    private void OnKeyboardDismissed(FloatingGamepadTextInputDismissed_t _)
    {
        if (!_keyboardOpen)
        {
            return;
        }

        _keyboardOpen = false;
        // Its Enter key closes it as well and may reach the field only after this.
        _keyboardClosedAt = Time.unscaledTime;
    }

    private void HideKeyboard()
    {
        if (_keyboardOpen)
        {
            _keyboardOpen = false;
            SteamUtils.DismissFloatingGamepadTextInput();
        }
    }

    // The frame around the selected element. Hidden while the mouse is in use, which shows what it points at itself.

    private void UpdatePointer()
    {
        if (!_pointerInUse && (Input.GetMouseButtonDown(0) ||
                               ((Vector2)Input.mousePosition - _pointerPosition).magnitude > PointerMoveThreshold))
        {
            UsePointer(true);
        }
    }

    private void UsePointer(bool value)
    {
        _pointerInUse = value;
        if (value || _top == null)
        {
            return;
        }

        // The pointer stays where it was left (or where the screen was last touched); its highlight would look like a
        // second selection.
        _pointerPosition = Input.mousePosition;
        foreach (var button in _top.PanelRoot.GetComponentsInChildren<ButtonControl>())
        {
            button.ClearHover();
        }

        foreach (var toggle in _top.PanelRoot.GetComponentsInChildren<ToggleControl>())
        {
            toggle.ClearHover();
        }
    }

    private void UpdateFrame()
    {
        var selected = _top != null && !_pointerInUse && !UIManager.ChatPanel.Typing ? _top.LastSelection : null;
        if (selected == null || !IsUsable(_top, selected))
        {
            if (_frame != null)
            {
                _frame.gameObject.SetActive(false);
            }

            return;
        }

        if (_frame == null)
        {
            _frame = CreateFrame();
        }

        var rect = FrameRect(selected);
        _frame.gameObject.SetActive(true);
        if (_frame.GetSiblingIndex() != _frame.parent.childCount - 1)
        {
            _frame.SetAsLastSibling();
        }

        _frame.localPosition = rect.center;
        _frame.sizeDelta = rect.size + new Vector2(2 * FramePadding, 2 * FramePadding);
    }

    private static Rect FrameRect(Selectable selected)
    {
        var rect = LocalRect((RectTransform)selected.transform);
        if (selected.TryGetComponent<ButtonControl>(out var button))
        {
            // A text button's own rectangle is a layout cell that says little about where the text is.
            var bounds = button.Text.textBounds;
            if (bounds.size.x is > 0 and < 5000 && bounds.size.y is > 0 and < 5000)
            {
                rect = LocalRect(button.Text.rectTransform, new Rect(bounds.min, bounds.size));
            }
        }

        return rect;
    }

    private static RectTransform CreateFrame()
    {
        var frame = UIHelper.CreateUIObject("selection_frame", UIManager.Root.gameObject);
        const float width = 3f;
        AddLine("top", new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, width));
        AddLine("bottom", new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, width));
        AddLine("left", new Vector2(0, 0), new Vector2(0, 1), new Vector2(width, 0));
        AddLine("right", new Vector2(1, 0), new Vector2(1, 1), new Vector2(width, 0));
        return frame.GetComponent<RectTransform>();

        void AddLine(string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 size)
        {
            var line = UIHelper.CreateUIObject(name, frame);
            var image = line.AddComponent<Image>();
            image.color = UIManager.SelectionFrameColor;
            image.raycastTarget = false;
            var transform = line.GetComponent<RectTransform>();
            transform.anchorMin = anchorMin;
            transform.anchorMax = anchorMax;
            transform.sizeDelta = size;
        }
    }
}
