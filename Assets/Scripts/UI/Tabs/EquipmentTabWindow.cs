using System.Collections.Generic;
using TMPro;
using UnityEngine;

public sealed class EquipmentTabArgs : IWindowArgs<EquipmentTabWindow> { }

// 장비 탭의 View(docs/SERVER_DESIGN.md 8-9): 효과 합, 장비 목록(이름·등급 색, 개수, 효과, 0개는 흐리게).
// 무엇을 보일지는 EquipmentTabPresenter가 정한다. 목록은 재사용 스크롤(RecyclingList, docs/UI_DESIGN.md 10-10)이라
// 줄 수와 무관하게 화면에 걸리는 셀만 만든다. 받은 줄은 사본으로 들고 있다가 셀을 묶을 때 읽는다(Presenter와 목록을 공유하지 않는다).
// 프리팹 루트는 HUD의 탭 내용 영역(화면 아래 10.5~35%)에 맞춘다.
public sealed class EquipmentTabWindow : UIWindow<EquipmentTabArgs>, IEquipmentTabView
{
    [SerializeField] private TextMeshProUGUI totalText;
    [SerializeField] private RecyclingList list;
    [SerializeField] private EquipmentListItem itemPrefab;

    private readonly List<EquipmentRow> rows = new List<EquipmentRow>();

    public override WindowOptions Options => WindowOptions.Tab;

    protected override void OnInitialize() => list.Initialize(itemPrefab, BindRow);

    public void SetTotal(string text)
    {
        if (totalText != null) totalText.text = text;
    }

    public void SetRows(IReadOnlyList<EquipmentRow> newRows)
    {
        rows.Clear();
        for (int i = 0; i < newRows.Count; i++) rows.Add(newRows[i]);
        list.SetCount(rows.Count);
    }

    private void BindRow(EquipmentListItem item, int index)
    {
        EquipmentRow row = rows[index];
        item.Show(row, Settings.Style.GradeColor(row.Grade));
    }
}
