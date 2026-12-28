using Steamworks;
using ThronefallMP.Patches;
using ThronefallMP.UI.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Debug = System.Diagnostics.Debug;

namespace ThronefallMP.UI.Panels;

public class HostPanel : BaseUI
{
    public override string Name => "Host Panel";
    public override bool Interactive => true;
    public override Selectable DefaultSelection => Host.Button;

    private struct LobbyCreationRequest
    {
        public string Name;
        public string Password;
        public int MaxPlayers;
        public bool CheatsEnabled;
        public ELobbyType Type;
    }

    public ButtonControl Host { get; private set; }
    
    private const int LabelWidth = 140;
    private const int MinPlayers = 2;
    // The field takes two digits.
    private const int MostPlayers = 99;
    private readonly CallResult<LobbyCreated_t> _onLobbyCreatedCallResult;
    private LobbyCreationRequest? _currentRequest;
    private GameObject _window;
    private TMP_InputField _maxPlayersField;

    public HostPanel()
    {
        if (!SteamManager.Initialized)
        {
            return;
        }

        _onLobbyCreatedCallResult = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
    }
    
    public override void ConstructPanelContent()
    {
        var background = UIHelper.CreateUIObject("background", PanelRoot);
        {
            var image = background.AddComponent<Image>();
            image.type = Image.Type.Sliced;
            image.color = UIManager.TransparentBackgroundColor;
            var rectTransform = background.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0, 0);
            rectTransform.anchorMax = new Vector2(1, 1);
        }
        
        _window = UIHelper.CreateUIObject("panel", background);
        {
            var image = _window.AddComponent<Image>();
            image.type = Image.Type.Sliced;
            image.color = UIManager.DarkBackgroundColor;
            UIHelper.SetLayoutGroup<VerticalLayoutGroup>(
                _window,
                true,
                true,
                true,
                true,
                0,
                5,
                5,
                5,
                5,
                TextAnchor.MiddleLeft
            );
            var rectTransform = _window.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0.35f, 0.3f);
            rectTransform.anchorMax = new Vector2(0.65f, 0.7f);
        }
        
        var panel = UIHelper.CreateUIObject("panel", _window);
        {
            var image = panel.AddComponent<Image>();
            image.type = Image.Type.Sliced;
            image.color = UIManager.BackgroundColor;
            UIHelper.SetLayoutGroup<VerticalLayoutGroup>(
                panel,
                false,
                false,
                true,
                true,
                5,
                20,
                80,
                60,
                60,
                TextAnchor.MiddleLeft
            );
            var rectTransform = panel.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0.0f, 0.0f);
            rectTransform.anchorMax = new Vector2(1.0f, 1.0f);
        }
        
        // TODO: Add validation on the fields, don't allow hosting unless options are valid.
        var placeholder = SteamManager.Initialized ? SteamFriends.GetPersonaName() : "Unavailable";
        var config = Plugin.Instance.Config;
        var savedName = config.Bind("Host", "Name", "", "Last lobby name used when hosting (empty = '<you>'s Game').");
        var savedPassword = config.Bind("Host", "Password", "", "Last lobby password used when hosting.");
        var savedMaxPlayers = config.Bind("Host", "MaxPlayers", 8, "Last player limit used when hosting.");
        var savedFriendsOnly = config.Bind("Host", "FriendsOnly", false, "Last Friends Only choice when hosting.");
        var savedCheats = config.Bind("Host", "EnableCheats", false, "Last Enable Cheats choice when hosting.");
        var defaultName = string.IsNullOrEmpty(savedName.Value) ? $"{placeholder}'s Game" : savedName.Value;
        var nameField = UIHelper.CreateInputField(panel, "name", "Name", defaultName, LabelWidth, 24);
        var passwordField = UIHelper.CreateInputField(panel, "password", "Password", savedPassword.Value, LabelWidth, 24);
        passwordField.contentType = TMP_InputField.ContentType.Password;
        var maxPlayersField = UIHelper.CreateInputField(panel, "max_players", "Players", savedMaxPlayers.Value.ToString(), LabelWidth, 2);
        maxPlayersField.contentType = TMP_InputField.ContentType.IntegerNumber;
        _maxPlayersField = maxPlayersField;
        var friendsOnlyToggle = CreateToggle(panel, "friends_only", "Friends Only", savedFriendsOnly.Value);
        var enableCheatsToggle = CreateToggle(panel, "cheats_enabled", "Enable Cheats", savedCheats.Value);
        
        var buttons = UIHelper.CreateUIObject("buttons", panel);
        {
            UIHelper.SetLayoutGroup<HorizontalLayoutGroup>(
                buttons,
                false,
                false,
                true,
                true,
                20,
                0,
                0,
                0,
                0,
                TextAnchor.MiddleCenter
            );
            UIHelper.SetLayoutElement(buttons, ignoreLayout: true);
            var rectTransform = buttons.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0.0f, 0.1f);
            rectTransform.anchorMax = new Vector2(1.0f, 0.3f);
        }

        Host = UIHelper.CreateButton(buttons, "host", "Host");
        UIHelper.SetLayoutElement(Host.gameObject, minHeight: 48);
        Host.FitText();
        Host.OnClick += () =>
        {
            Plugin.Log.LogInfo($"Creating {(friendsOnlyToggle.Toggle.isOn ? "friends only" : "public")} lobby");
            savedName.Value = nameField.text == $"{placeholder}'s Game" ? "" : nameField.text;
            savedPassword.Value = passwordField.text;
            var maxPlayers = MaxPlayers(savedMaxPlayers.Value);
            maxPlayersField.text = maxPlayers.ToString();
            savedMaxPlayers.Value = maxPlayers;
            savedFriendsOnly.Value = friendsOnlyToggle.Toggle.isOn;
            savedCheats.Value = enableCheatsToggle.Toggle.isOn;
            config.Save();
            CreateLobby(new LobbyCreationRequest
            {
                Name = nameField.text,
                MaxPlayers = maxPlayers,
                Password = passwordField.text,
                CheatsEnabled = enableCheatsToggle.Toggle.isOn,
                Type = friendsOnlyToggle.Toggle.isOn ? ELobbyType.k_ELobbyTypeFriendsOnly : ELobbyType.k_ELobbyTypePublic
            });
            ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
        };
        
        var back = UIHelper.CreateButton(buttons, "back", "Back");
        UIHelper.SetLayoutElement(back.gameObject, minHeight: 48);
        back.FitText();
        back.OnClick += OnBack;

        LayoutRebuilder.ForceRebuildLayoutImmediate(_window.GetComponent<RectTransform>());
    }

    private static ToggleControl CreateToggle(GameObject panel, string name, string label, bool value)
    {
        var group = UIHelper.CreateUIObject($"{name}Group", panel);
        UIHelper.SetLayoutGroup<HorizontalLayoutGroup>(
            group,
            false,
            false,
            true,
            false,
            20,
            5,
            5,
            5,
            5,
            TextAnchor.MiddleLeft
        );
        UIHelper.SetLayoutElement(group, flexibleWidth: 1);

        var bg = UIHelper.CreateBox(group, $"{name}_label_bg", Color.clear);
        UIHelper.SetLayoutGroup<HorizontalLayoutGroup>(
            bg,
            childControlWidth: true,
            childAlignment: TextAnchor.MiddleLeft
        );
        UIHelper.SetLayoutElement(bg.gameObject, minWidth: LabelWidth, flexibleWidth: 0);
        bg.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var labelText = UIHelper.CreateText(bg, $"{name}_label", $"{label}: ");
        labelText.alignment = TextAlignmentOptions.Left;
        
        bg = UIHelper.CreateBox(group, $"{name}_bg", Color.clear);
        UIHelper.SetLayoutGroup<HorizontalLayoutGroup>(
            bg,
            childControlWidth: true,
            childAlignment: TextAnchor.MiddleCenter
        );
        UIHelper.SetLayoutElement(bg.gameObject, flexibleWidth: 1);
        bg.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var toggle = UIHelper.CreateToggle(bg, $"{name}", value);
        UIHelper.SetLayoutGroup<HorizontalLayoutGroup>(toggle.gameObject, childAlignment: TextAnchor.MiddleCenter);
        return toggle;
    }

    public override void OnBack()
    {
        if (!_window.activeSelf)
        {
            // Steam is still creating the lobby, which is then left again.
            _currentRequest = null;
            _window.SetActive(true);
            return;
        }

        Enabled = false;
        ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
    }

    // Left and right change the number of players without typing.
    public override bool OnMove(Selectable selected, MoveDirection direction)
    {
        if (selected != _maxPlayersField || direction is not (MoveDirection.Left or MoveDirection.Right))
        {
            return false;
        }

        var players = MaxPlayers(MinPlayers) + (direction == MoveDirection.Right ? 1 : -1);
        _maxPlayersField.text = Mathf.Clamp(players, MinPlayers, MostPlayers).ToString();
        return true;
    }

    private int MaxPlayers(int fallback) =>
        Mathf.Clamp(int.TryParse(_maxPlayersField.text, out var players) ? players : fallback, MinPlayers, MostPlayers);
    
    private bool CreateLobby(LobbyCreationRequest request)
    {
        if (_currentRequest.HasValue)
        {
            return false;
        }
        
        _window.SetActive(false);
        _currentRequest = request;
        if (request.Password == string.Empty)
        {
            request.Password = null;
        }
        
        _onLobbyCreatedCallResult.Set(SteamMatchmaking.CreateLobby(request.Type, request.MaxPlayers));
        return true;
    }

    private void OnLobbyCreated(LobbyCreated_t created, bool ioFailure)
    {
        if (!_currentRequest.HasValue)
        {
            if (!ioFailure && created.m_eResult == EResult.k_EResultOK)
            {
                SteamMatchmaking.LeaveLobby(new CSteamID(created.m_ulSteamIDLobby));
            }

            return;
        }

        _window.SetActive(true);
        if (ioFailure)
        {
            _currentRequest = null;
            UIManager.CreateMessageDialog("Error creating lobby",
                $"Lobby creation failed with io error'");
            return;
        }
        
        if (created.m_eResult != EResult.k_EResultOK)
        {
            _currentRequest = null;
            UIManager.CreateMessageDialog("Error creating lobby",
                $"Lobby creation failed with error '{created.m_eResult}'");
            return;
        }

        Debug.Assert(_currentRequest != null, nameof(_currentRequest) + " != null");
        var id = new CSteamID(created.m_ulSteamIDLobby);
        var password = _currentRequest.Value.Password;
        var hasPassword = string.IsNullOrEmpty(password) ? "no" : "yes";
        SteamMatchmaking.SetLobbyData(id, "name", _currentRequest.Value.Name);
        SteamMatchmaking.SetLobbyData(id, "password", hasPassword);
        SteamMatchmaking.SetLobbyData(id, "version", Plugin.VersionString);
        // TODO: Add an option in the UI for this.
        SteamMatchmaking.SetLobbyData(id, "cheats_enabled", _currentRequest.Value.CheatsEnabled ? "yes" : "no");
        Plugin.Log.LogInfo($"Lobby {created.m_ulSteamIDLobby} created with name '{_currentRequest.Value.Name}' password '{hasPassword}'");
        var joinLink = Network.Network.InviteLink(id);
        GUIUtility.systemCopyBuffer = joinLink;
        Plugin.Log.LogInfo($"Join link (copied to clipboard): {joinLink}");
        // The game goes to the map that was open last, which can be Craaghelm's.
        var started = false;
        Plugin.CallbackOnLoad(SceneTransitionManager.instance.levelSelectScene, false, StartHosting);
        Plugin.CallbackOnLoad(SceneTransitionManager.instance.levelSelectSceneCraaghelm, false, StartHosting);

        Enabled = false;
        UIManager.LobbyListPanel.Close();
        SceneTransitionManager.instance.TransitionFromNullToLevelSelect();
        return;

        void StartHosting()
        {
            if (started)
            {
                return;
            }

            started = true;
            Plugin.Instance.Network.Host(id, _currentRequest.Value.Password);
            _currentRequest = null;
            UIManager.CreateMessageDialog(
                "Invite",
                $"{joinLink}\n\nThe invite is copied to your clipboard. Send it to your friend: they press Direct Connect (or Ctrl+V) in the Multiplayer menu.\n\nYou can copy it again from the Esc menu.",
                "OK",
                onClick: () => GUIUtility.systemCopyBuffer = joinLink
            );
        }
    }
}