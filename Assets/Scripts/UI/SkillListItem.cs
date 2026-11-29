using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 스킬 관리 창 하단 목록의 셀 하나. 표시와 탭 전달만 한다(더블탭 판정은 SkillManageWindow).
// 목록은 재사용 스크롤이라 셀은 여러 줄에 다시 쓰인다: Bind가 그 줄의 표시값(배움, 배울 수 있음, 선택 포함)을 전부 쓰고, 셀은 상태를 갖지 않는다.
// 탭은 같은 오브젝트의 UIButton으로 받는다(모든 UI 클릭이 한 프레임 하나 규칙을 지나게, docs/UI_DESIGN.md 10-6).
[RequireComponent(typeof(UIButton))]
public class SkillListItem : MonoBehaviour
{
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI requiredLevelText;
    [SerializeField] private Image selectedHighlight; // 선택 시 테두리 등 강조
    [SerializeField] private GameObject learnableBadge; // 레드닷: 지금 배울 수 있다

    private static readonly Color LearnedColor = Color.white;
    private static readonly Color UnlearnedColor = Color.gray;

    // 지금 보이는 줄의 스킬. 탭하면 이 id를 넘긴다(셀이 다른 줄에 다시 묶이면 바뀐다).
    public int SkillId { get; private set; }

    private Action<int> onTapped;

    private void Awake()
    {
        GetComponent<UIButton>().onClick.AddListener(() => onTapped?.Invoke(SkillId));
    }

    public void Bind(in SkillRowModel row, bool learned, bool learnable, bool selected, Action<int> tapped)
    {
        SkillId = row.Id;
        onTapped = tapped;

        if (iconImage != null)
        {
            iconImage.sprite = row.Icon;
            iconImage.color = learned ? LearnedColor : UnlearnedColor;
        }
        if (nameText != null) nameText.text = row.Name;
        if (requiredLevelText != null) requiredLevelText.text = row.Requirement;
        if (learnableBadge != null) learnableBadge.SetActive(learnable);
        if (selectedHighlight != null) selectedHighlight.enabled = selected;
    }
}
