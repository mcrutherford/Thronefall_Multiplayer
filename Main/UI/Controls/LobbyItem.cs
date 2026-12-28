using ThronefallMP.Network;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
// ReSharper disable InconsistentNaming

namespace ThronefallMP.UI.Controls;

public class LobbyItem : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler, ISubmitHandler
{
    public delegate void HandleClick();
    public event HandleClick OnClick;
    public event HandleClick OnSubmitted;

    public GameObject LobbyGameObject;
    public Lobby LobbyInfo;
    public TextMeshProUGUI PlayerCount;

    private bool _chosen;
    private bool _hovering;

    public bool Chosen
    {
        set
        {
            _chosen = value;
            UpdateColor();
        }
    }
    
    public void OnPointerClick(PointerEventData eventData)
    {
        OnClick?.Invoke();
    }

    public void OnSubmit(BaseEventData eventData)
    {
        OnSubmitted?.Invoke();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        _hovering = true;
        UpdateColor();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _hovering = false;
        UpdateColor();
    }

    private void UpdateColor()
    {
        LobbyGameObject.GetComponent<Image>().color =
            _chosen ? UIManager.ChosenRowColor :
            _hovering ? UIManager.HoveredRowColor : UIManager.TransparentBackgroundColor;
    }
}
