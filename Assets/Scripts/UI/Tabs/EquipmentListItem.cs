using TMPro;
using UnityEngine;

// 장비 탭의 줄 하나(이름·등급 색, 개수, 장비 하나의 효과). 0개면 흐리게 보인다. 등급 색은 창이 화면 설정에서 골라 넘긴다.
[RequireComponent(typeof(CanvasGroup))]
public sealed class EquipmentListItem : MonoBehaviour
{
    [Tooltip("0개(가지지 않은 장비)인 줄의 투명도(0~1)")]
    [Range(0f, 1f)] [SerializeField] private float notOwnedAlpha = 0.4f;

    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI countText;
    [SerializeField] private TextMeshProUGUI effectText;

    private CanvasGroup group;

    public void Show(EquipmentRow row, Color nameColor)
    {
        if (group == null) group = GetComponent<CanvasGroup>();

        if (nameText != null)
        {
            nameText.text = row.Name;
            nameText.color = nameColor;
        }
        if (countText != null) countText.text = row.Count;
        if (effectText != null) effectText.text = row.Effect;
        group.alpha = row.Owned ? 1f : notOwnedAlpha;
    }
}
