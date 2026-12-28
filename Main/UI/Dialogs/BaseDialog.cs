using ThronefallMP.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ThronefallMP.UI.Dialogs;

// A box in the middle of the screen: a title, something below it and a row of buttons.
public abstract class BaseDialog : BaseUI
{
    protected TextMeshProUGUI TitleText { get; private set; }

    // The anchors are the corners of the box, as a part of the screen.
    protected GameObject CreateDialog(Vector2 anchorMin, Vector2 anchorMax, string title)
    {
        // Darkens what is behind.
        var background = UIHelper.CreateUIObject("background", PanelRoot);
        {
            var image = background.AddComponent<Image>();
            image.type = Image.Type.Sliced;
            image.color = UIManager.TransparentBackgroundColor;
            var rectTransform = background.GetComponent<RectTransform>();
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
            var rectTransform = panelBorders.GetComponent<RectTransform>();
            rectTransform.anchorMin = anchorMin;
            rectTransform.anchorMax = anchorMax;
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

        TitleText = UIHelper.CreateText(titleContainer, "title", title);
        TitleText.fontSize = 36;
        TitleText.alignment = TextAlignmentOptions.Center;
        return panel;
    }

    protected static GameObject CreateButtonRow(GameObject panel, float bottom = 0.1f, float top = 0.3f)
    {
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
            rectTransform.anchorMin = new Vector2(0.0f, bottom);
            rectTransform.anchorMax = new Vector2(1.0f, top);
        }
        return buttons;
    }

    // The game's own menus get no input meanwhile.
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
