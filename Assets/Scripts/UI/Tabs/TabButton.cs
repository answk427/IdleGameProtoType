using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 하단 탭바의 버튼 하나(프리팹 TabButton). 자기 부품의 참조를 갖고 받은 값을 그리기만 한다.
// 예전에는 TabBar가 자식을 이름("Icon", "Label", "LockOverlay", "RedDot")으로 찾았다: 프리팹에서 이름을 바꾸면 에러 없이 빈 버튼이 됐다.
// 참조는 직렬화 칸이라 화면 참조 검사(UIReferenceCheck)가 빠진 연결을 빌드 전에 막는다(docs/UI_DESIGN.md 10-12).
[RequireComponent(typeof(UIButton))]
public sealed class TabButton : MonoBehaviour
{
    [SerializeField] private UIButton button;
    [SerializeField] private Image background;
    [SerializeField] private Image icon;
    [SerializeField] private TextMeshProUGUI label;
    [SerializeField] private GameObject lockOverlay;
    [SerializeField] private GameObject badge; // 레드닷

    private Color normalColor;

    // TabBar가 만든 직후 한 번. 누르면 tapped를 부른다. 처음 모양은 잠김, 레드닷 없음이다(Presenter가 정하기 전).
    public void Bind(Sprite iconSprite, Action tapped)
    {
        if (tapped == null) throw new ArgumentNullException(nameof(tapped));

        normalColor = background.color;
        if (iconSprite != null) icon.sprite = iconSprite; // 아이콘이 없는 탭은 프리팹의 그림 그대로
        lockOverlay.SetActive(true);
        badge.SetActive(false);
        button.onClick.AddListener(() => tapped());
    }

    public void SetLabel(string text) => label.text = text;

    public void SetLocked(bool locked) => lockOverlay.SetActive(locked);

    public void SetBadge(bool visible) => badge.SetActive(visible);

    // 선택된 탭은 배경색이 selectedColor, 아니면 프리팹의 원래 색이다.
    public void SetSelected(bool selected, Color selectedColor) => background.color = selected ? selectedColor : normalColor;
}
