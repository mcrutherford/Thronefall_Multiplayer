using System.Collections.Generic;
using HarmonyLib;
using MPUIKIT;
using Steamworks;
using ThronefallMP.Components;
using ThronefallMP.Network;
using ThronefallMP.Network.Sync;
using ThronefallMP.Patches;
using ThronefallMP.UI.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ThronefallMP.UI.Dialogs;

public class WeaponDialog : BaseUI
{
    public override string Name => "Weapon Dialog";
    public override bool Interactive => true;
    public override Selectable DefaultSelection => _icons.TryGetValue(_selectedEquipment, out var icon) ? icon : _button.Button;
    // It opens in the middle of a level, whenever the other player starts over.
    public override float InputDelay => 0.4f;

    public string ButtonText
    {
        get => _button.Text.text;
        set => _button.Text.text = value;
    }

    private delegate void WeaponChanged();

    private event WeaponChanged OnWeaponChanged;
    private TextMeshProUGUI _title;
    private GameObject _background;
    private ButtonControl _button;
    private TextMeshProUGUI _weaponName;
    private readonly Dictionary<Equipment, Selectable> _icons = new();
    private Equipment _selectedEquipment;
    
    public override void ConstructPanelContent()
    {
        _background = UIHelper.CreateUIObject("background", PanelRoot);
        {
            var image = _background.AddComponent<Image>();
            image.type = Image.Type.Sliced;
            image.color = UIManager.TransparentBackgroundColor;
            var rectTransform = _background.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0, 0);
            rectTransform.anchorMax = new Vector2(1, 1);
        }
        
        var panelBorders = UIHelper.CreateUIObject("panel", PanelRoot);
        {
            var image = panelBorders.AddComponent<Image>();
            image.type = Image.Type.Sliced;
            image.color = UIManager.DarkBackgroundColor;
            UIHelper.SetLayoutGroup<VerticalLayoutGroup>(
                panelBorders,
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
            // TODO: Change this to fit content automatically.
            var rectTransform = panelBorders.GetComponent<RectTransform>();
            // Nine weapons side by side, at the Steam Deck's UI scale of 0.8 too.
            rectTransform.anchorMin = new Vector2(0.24f, 0.32f);
            rectTransform.anchorMax = new Vector2(0.76f, 0.64f);
        }
        
        var panel = UIHelper.CreateUIObject("panel", panelBorders);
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
                20,
                60,
                60,
                TextAnchor.MiddleCenter
            );
            var rectTransform = panel.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0.0f, 0.0f);
            rectTransform.anchorMax = new Vector2(1.0f, 1.0f);
        }

        var titleContainer = UIHelper.CreateUIObject("titleContainer", panel);
        {
            UIHelper.SetLayoutGroup<HorizontalLayoutGroup>(
                titleContainer,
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
            UIHelper.SetLayoutElement(titleContainer, ignoreLayout: true);
            var rectTransform = titleContainer.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0.0f, 0.7f);
            rectTransform.anchorMax = new Vector2(1.0f, 0.9f);
        }
        
        _title = UIHelper.CreateText(titleContainer, "title", "Weapon Selection");
        _title.fontSize = 36;
        _title.alignment = TextAlignmentOptions.Center;

        var weapons = UIHelper.CreateUIObject("weapons", panel);
        {
            UIHelper.SetLayoutGroup<HorizontalLayoutGroup>(
                weapons,
                false,
                false,
                false,
                false,
                20,
                0,
                0,
                0,
                0,
                TextAnchor.MiddleCenter
            );
        }

        var nameContainer = UIHelper.CreateUIObject("nameContainer", panel);
        {
            UIHelper.SetLayoutElement(nameContainer, ignoreLayout: true);
            var rectTransform = nameContainer.GetComponent<RectTransform>();
            rectTransform.anchorMin = new Vector2(0.0f, 0.26f);
            rectTransform.anchorMax = new Vector2(1.0f, 0.38f);
        }

        _weaponName = UIHelper.CreateText(nameContainer, "weapon_name", "");

        var choices = SelectableWeapons();
        foreach (var choice in choices)
        {
            _icons[choice] = AddWeaponIcon(weapons, choice).GetComponent<Selectable>();
        }

        // Confirming without choosing keeps the weapon this player had.
        var current = SceneTransitionManagerPatch.InLevelSelect
            ? Equip.LocalWeapon
            : Plugin.Instance.PlayerManager.LocalPlayer?.Weapon ?? Equipment.Invalid;
        _selectedEquipment = choices.Contains(current) ? current : choices[0];
        OnWeaponChanged?.Invoke();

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
            rectTransform.anchorMin = new Vector2(0.0f, 0.06f);
            rectTransform.anchorMax = new Vector2(1.0f, 0.24f);
        }
        
        _button = UIHelper.CreateButton(buttons, "button", "Confirm");
        UIHelper.SetLayoutElement(_button.gameObject, minHeight: 48);
        _button.FitText(140);
        _button.OnClick += () =>
        {
            ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
            // Before answering: the answer can start the level at once.
            Destroy(gameObject);
            LevelDataSync.AnswerWeaponRequest(_selectedEquipment);
        };

        LayoutRebuilder.ForceRebuildLayoutImmediate(panelBorders.GetComponent<RectTransform>());
    }

    // The weapons of the current content pack that can be picked; the base game's three were offered in Craaghelm too,
    // where none of them exists and the host replaced every pick with the same weapon.
    private static List<Equipment> SelectableWeapons()
    {
        var result = new List<Equipment>();
        var pack = Equippable.CurrentContentPack;
        foreach (var equippable in PerkManager.instance.allEquippables)
        {
            if (equippable is not EquippableWeapon || !equippable.IsAvailableInContentPack(pack))
            {
                continue;
            }

            bool unlocked;
            try
            {
                unlocked = equippable.IsUnlocked;
            }
            catch (System.Exception)
            {
                unlocked = false;
            }

            var equipment = Equip.Convert(equippable);
            // EquippableIsUnlockedPatch adds the host's unlocks in the level select only.
            unlocked |= HostUnlocks.Contains(equipment);
            if (unlocked && equipment != Equipment.Invalid && !result.Contains(equipment))
            {
                result.Add(equipment);
            }
        }

        if (result.Count == 0)
        {
            result.AddRange(new[] { Equipment.LongBow, Equipment.LightSpear, Equipment.HeavySword });
        }

        return result;
    }

    private GameObject AddWeaponIcon(GameObject parent, Equipment equipment)
    {
        var normal = new Color(0.153f, 0.216f, 0.294f, 1);
        var selected = new Color(0.106f, 0.322f, 0.584f, 1);
        var outlineNormal = new Color(0.784f, 0.651f, 0.455f, 1);
        var outlineSelected = new Color(1, 0.906f, 0.769f, 1);
        
        var frame = UIHelper.CreateUIObject($"weapon_{equipment}", parent);
        var icon = UIHelper.CreateUIObject($"weapon_{equipment}", frame);

        var tweeen = frame.AddComponent<TweenScale>();
        {
            var rectTransform = frame.GetComponent<RectTransform>();
            rectTransform.pivot = new Vector2(0.5f, 0.5f);
            rectTransform.sizeDelta = new Vector2(64, 64);

            var image = frame.AddComponent<MPImageBasic>();
            image.type = Image.Type.Simple;
            image.color = normal;
            image.OutlineColor = outlineNormal;
            image.OutlineWidth = 4;
            image.fillCenter = true;
            image.fillMethod = Image.FillMethod.Radial360;
            image.fillAmount = 1;
            image.CircleFitToRect = true;
            image.Shape = DrawShape.Circle;
            
            var button = frame.AddComponent<Button>();
            button.image = image;
            button.colors = new ColorBlock()
            {
                normalColor = Color.white,
                pressedColor = Color.white,
                selectedColor = Color.white,
                highlightedColor = Color.white,
                disabledColor = Color.white,
                colorMultiplier = 1,
                fadeDuration = 0
            };
            
            frame.AddComponent<EventTrigger>();
            UIHelper.AddEvent(frame, EventTriggerType.PointerClick, (_) =>
            {
                _selectedEquipment = equipment;
                ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
                OnWeaponChanged?.Invoke();
            });
            UIHelper.AddEvent(frame, EventTriggerType.Submit, (_) =>
            {
                _selectedEquipment = equipment;
                ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
                OnWeaponChanged?.Invoke();
                // Pressing again confirms.
                _button.Button.Select();
            });

            UIHelper.AddEvent(frame, EventTriggerType.PointerEnter, (_) => Highlight());
            UIHelper.AddEvent(frame, EventTriggerType.Select, (_) => Highlight());
            UIHelper.AddEvent(frame, EventTriggerType.PointerExit, (_) => Unhighlight());
            UIHelper.AddEvent(frame, EventTriggerType.Deselect, (_) => Unhighlight());

            void Highlight()
            {
                _weaponName.text = DisplayName(equipment);
                image.OutlineColor = outlineSelected;
                tweeen.Tween(new Vector3(1.2f, 1.2f, 1.2f), 0.1f, 0.03f);
            }

            void Unhighlight()
            {
                _weaponName.text = DisplayName(_selectedEquipment);
                image.OutlineColor = _selectedEquipment == equipment
                    ? outlineSelected
                    : outlineNormal;
                var iconImage = icon.GetComponent<Image>();
                iconImage.color = _selectedEquipment == equipment
                    ? outlineSelected
                    : outlineNormal;
                if (_selectedEquipment != equipment)
                {
                    tweeen.Tween(Vector3.one, 0.3f, 0.05f);
                }
            }
        }
        
        {
            var rectTransform = icon.GetComponent<RectTransform>();
            rectTransform.pivot = new Vector2(0.5f, 0.5f);
            rectTransform.sizeDelta = new Vector2(32, 32);
            var image = icon.AddComponent<Image>();
            image.type = Image.Type.Filled;
            image.sprite = Traverse.Create(Equip.Convert(equipment)).Field<Sprite>("icon").Value;
            image.color = outlineNormal;
        }
        
        OnWeaponChanged += () =>
        {
            var iconImage = icon.GetComponent<Image>();
            var image = frame.GetComponent<MPImageBasic>();
            _weaponName.text = DisplayName(_selectedEquipment);
            image.color = _selectedEquipment == equipment
                ? selected
                : normal;
            image.OutlineColor = _selectedEquipment == equipment
                ? outlineSelected
                : outlineNormal;
            iconImage.color = _selectedEquipment == equipment
                ? outlineSelected
                : outlineNormal;
            tweeen.Tween(
                _selectedEquipment != equipment ? Vector3.one : new Vector3(1.2f, 1.2f, 1.2f),
                0.3f,
                0.05f
            );
        };

        return frame;
    }

    // There is no way out of choosing, but B goes back from the button to the weapons.
    public override void OnBack()
    {
        if (_icons.TryGetValue(_selectedEquipment, out var icon))
        {
            icon.Select();
        }
    }

    private static string DisplayName(Equipment equipment)
    {
        var equippable = Equip.Convert(equipment);
        return equippable != null ? TextTranslator.Translate(equippable.LOCIDENTIFIER_NAME) : "";
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        ++UIFramePatch.DisableGameUIInputCount;
        // In a level the end screen may be underneath, and it saves the match's rewards only when it has finished.
        if (UIFrameManager.instance != null && SceneTransitionManagerPatch.InLevelSelect)
        {
            UIFrameManager.instance.CloseAllFrames();
        }

        if (LocalGamestate.Instance != null)
        {
            LocalGamestate.Instance.SetPlayerFreezeState(true);
        }
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        --UIFramePatch.DisableGameUIInputCount;
        if (LocalGamestate.Instance != null)
        {
            var frame = UIFrameManager.instance != null ? UIFrameManager.instance.ActiveFrame : null;
            LocalGamestate.Instance.SetPlayerFreezeState(frame != null && frame.freezePlayer);
        }
    }
}