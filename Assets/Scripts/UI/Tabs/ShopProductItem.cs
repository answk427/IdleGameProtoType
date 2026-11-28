using System;
using TMPro;
using UnityEngine;

// 상점 탭의 뽑기 상품 버튼 하나(이름, 보석 비용). 표시 문자열은 ShopTabPresenter가 만든다.
public sealed class ShopProductItem : MonoBehaviour
{
    [SerializeField] private UIButton button;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI costText;

    public void Bind(Action onTapped)
    {
        if (button == null) return;
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => onTapped?.Invoke());
    }

    public void Show(string name, string cost)
    {
        if (nameText != null) nameText.text = name;
        if (costText != null) costText.text = cost;
    }

    public void SetAvailable(bool available)
    {
        if (button != null) button.Available = available; // 모양만 불가: 누르면 이유가 나온다(보석 부족) 또는 그대로 보낸다(연결 끊김)
    }
}
