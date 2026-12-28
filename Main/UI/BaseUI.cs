using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ThronefallMP.UI;

public abstract class BaseUI : MonoBehaviour
{
    public Canvas Canvas { get; set; }
    public GameObject PanelRoot { get; set; }

    public bool Enabled
    {
        get => PanelRoot.activeSelf;
        set => PanelRoot.SetActive(value);
    }
    
    public abstract string Name { get; }
    public abstract void ConstructPanelContent();

    // A screen the player operates. MenuNavigator moves around in the topmost one with the controller or keyboard and
    // keeps the presses away from the game underneath.
    public virtual bool Interactive => false;

    // What is selected when the screen opens.
    public virtual Selectable DefaultSelection => null;

    // Seconds before a press counts, for screens that can appear while the player is pressing buttons.
    public virtual float InputDelay => 0f;

    // Where the selection was, to return to it when something on top of this screen closes.
    public Selectable LastSelection { get; set; }

    // B or Esc.
    public virtual void OnBack()
    {
    }

    // A direction was pressed. Return true if the selected element used it itself.
    public virtual bool OnMove(Selectable selected, MoveDirection direction) => false;

    public virtual void OnSelectionMoved(Selectable selected)
    {
    }

    // The rectangle to navigate by, when it is not where the element is on screen.
    public virtual Rect NavigationRect(Selectable selectable, Rect rect) => rect;

    protected virtual void OnEnable()
    {
    }

    protected virtual void OnDisable()
    {
        LastSelection = null;
    }

    public static T Create<T>(GameObject canvas, GameObject container) where T : BaseUI
    {
        var panelObject = new GameObject("Temp", typeof(RectTransform));
        panelObject.transform.SetParent(container.transform, false);
        var panel = panelObject.AddComponent<T>();
        panel.Canvas = canvas.GetComponent<Canvas>();
        panel.PanelRoot = panelObject;
        panel.PanelRoot.name = panel.Name;
        var rectTransform = panelObject.GetComponent<RectTransform>();
        rectTransform.anchorMin = new Vector2(0, 0);
        rectTransform.anchorMax = new Vector2(1, 1);
        rectTransform.offsetMin = new Vector2(0, 0);
        rectTransform.offsetMax = new Vector2(0, 0);
        panel.ConstructPanelContent();
        panel.Enabled = false;
        return panel;
    }
}
