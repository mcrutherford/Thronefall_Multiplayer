using ThronefallMP.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ThronefallMP.UI.Dialogs;

public class PasswordDialog : BaseDialog
{
    public override string Name => "Password Dialog";
    public override bool Interactive => true;
    public override Selectable DefaultSelection => _input;

    public delegate void Confirm(string password);
    public delegate void Cancel();

    public Confirm OnConfirm;
    public Cancel OnCancel;

    private TMP_InputField _input;

    public override void ConstructPanelContent()
    {
        var panel = CreateDialog(new Vector2(0.35f, 0.4f), new Vector2(0.65f, 0.6f), "Password");

        _input = UIHelper.CreateInputField(panel, "password", null, "", 24);

        var buttons = CreateButtonRow(panel);

        var connect = UIHelper.CreateButton(buttons, "connect", "Connect");
        UIHelper.SetLayoutElement(connect.gameObject, minHeight: 48);
        connect.FitText(120);
        connect.OnClick += Accept;
        // Enter after typing the password.
        _input.onSubmit.AddListener(_ => Accept());

        var cancel = UIHelper.CreateButton(buttons, "cancel", "Cancel");
        UIHelper.SetLayoutElement(cancel.gameObject, minHeight: 48);
        cancel.FitText(120);
        cancel.OnClick += OnBack;

        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)panel.transform.parent);
    }

    private void Accept()
    {
        ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
        Destroy(gameObject);
        OnConfirm?.Invoke(_input.text);
    }

    public override void OnBack()
    {
        ThronefallAudioManager.Oneshot(ThronefallAudioManager.AudioOneShot.ButtonApply);
        Destroy(gameObject);
        OnCancel?.Invoke();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        ++UIFramePatch.DisableGameUIInputCount;
        if (_input != null)
        {
            _input.text = "";
        }
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        --UIFramePatch.DisableGameUIInputCount;
    }
}
