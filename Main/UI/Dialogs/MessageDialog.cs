using ThronefallMP.Patches;
using ThronefallMP.UI.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ThronefallMP.UI.Dialogs;

public class MessageDialog : BaseDialog
{
    public override string Name => "Message Dialog";
    public override bool Interactive => true;
    public override Selectable DefaultSelection => _button.Button;
    // It can pop up while the player is pressing buttons.
    public override float InputDelay => 0.4f;

    public delegate void ClickDelegate();

    public ClickDelegate OnClick;
    public ClickDelegate OnSecondClick;

    // Whether B or Esc presses the only button. Not for a button that does more than close the dialog.
    public bool BackPressesButton { get; set; } = true;

    public string Title
    {
        get => TitleText.text;
        set => TitleText.text = value;
    }

    public string Message
    {
        get => _message.text;
        set => _message.text = value;
    }

    public string ButtonText
    {
        get => _button.Text.text;
        set
        {
            _button.Text.text = value;
            _button.FitText();
        }
    }

    // A second button to decline with; hidden unless given a text.
    public string SecondButtonText
    {
        set
        {
            _secondButton.Text.text = value;
            _secondButton.FitText();
            _secondButton.gameObject.SetActive(true);
        }
    }

    public Color Color
    {
        get => _message.color;
        set => _message.color = value;
    }

    private TextMeshProUGUI _message;
    private ButtonControl _button;
    private ButtonControl _secondButton;

    public override void ConstructPanelContent()
    {
        var panel = CreateDialog(new Vector2(0.35f, 0.3f), new Vector2(0.65f, 0.7f), "Title");

        _message = UIHelper.CreateText(panel, "message", "Message");
        _message.alignment = TextAlignmentOptions.Center;

        var buttons = CreateButtonRow(panel);

        _button = UIHelper.CreateButton(buttons, "button", "Close");
        UIHelper.SetLayoutElement(_button.gameObject, minHeight: 48);
        _button.FitText();
        _button.OnClick += () =>
        {
            ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
            OnClick?.Invoke();
            Destroy(gameObject);
        };

        _secondButton = UIHelper.CreateButton(buttons, "second_button", "Cancel");
        UIHelper.SetLayoutElement(_secondButton.gameObject, minHeight: 48);
        _secondButton.FitText();
        _secondButton.OnClick += Decline;
        _secondButton.gameObject.SetActive(false);

        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)panel.transform.parent);
    }

    public override void OnBack()
    {
        if (_secondButton.gameObject.activeSelf)
        {
            Decline();
        }
        else if (BackPressesButton)
        {
            ExecuteEvents.Execute(_button.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        }
    }

    private void Decline()
    {
        ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
        OnSecondClick?.Invoke();
        Destroy(gameObject);
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        ++UIFramePatch.DisableGameUIInputCount;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        --UIFramePatch.DisableGameUIInputCount;
    }
}
