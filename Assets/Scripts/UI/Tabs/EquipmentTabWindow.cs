using System.Collections.Generic;
using TMPro;
using UnityEngine;

public sealed class EquipmentTabArgs : IWindowArgs<EquipmentTabWindow> { }

// 장비 탭의 View(docs/SERVER_DESIGN.md 8-9): 효과 합, 장비 목록(이름·등급 색, 개수, 효과, 0개는 흐리게).
// 무엇을 보일지는 EquipmentTabPresenter가 정한다. 줄은 itemPrefab으로 만들고 다시 그릴 때 재사용한다.
// 프리팹 루트는 HUD의 탭 내용 영역(화면 아래 10.5~35%)에 맞춘다.
public sealed class EquipmentTabWindow : UIWindow<EquipmentTabArgs>, IEquipmentTabView
{
    [SerializeField] private TextMeshProUGUI totalText;
    [SerializeField] private Transform listContent;
    [SerializeField] private EquipmentListItem itemPrefab;

    private readonly List<EquipmentListItem> items = new List<EquipmentListItem>();

    public override WindowOptions Options => WindowOptions.Tab;

    public void SetTotal(string text)
    {
        if (totalText != null) totalText.text = text;
    }

    public void SetRows(IReadOnlyList<EquipmentRow> rows)
    {
        while (items.Count < rows.Count) items.Add(Instantiate(itemPrefab, listContent));
        for (int i = 0; i < items.Count; i++)
        {
            bool used = i < rows.Count;
            items[i].gameObject.SetActive(used);
            if (used) items[i].Show(rows[i], Settings.Style.GradeColor(rows[i].Grade));
        }
    }
}
