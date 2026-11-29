using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class SkillManageArgs : IWindowArgs<SkillManageWindow> { }

// 스킬 관리 창의 View. 표시와 입력 전달만 하고, 무엇을 할지는 SkillManagePresenter가 정한다.
// 더블탭 "판정"은 제스처라 View가 갖는다(계산은 DoubleTapGesture, 간격은 화면 설정).
// 아래 목록은 재사용 스크롤(RecyclingList, docs/UI_DESIGN.md 10-10)이다. 줄의 값(표시값, 배움, 배울 수 있음, 선택)은 이 창이 줄마다 들고
// 셀은 묶을 때 그것을 전부 쓴다. 줄 하나의 상태가 바뀌면 그 줄만 다시 묶는다(화면에 걸려 있을 때만). 더블탭은 스킬 id로 판정해 셀 재사용과 무관하다.
public class SkillManageWindow : UIWindow<SkillManageArgs>, ISkillManageView
{
    // 어느 줄의 스킬도 아닌 id(선택 없음). 스킬 id는 스킬 표의 키(1부터)다.
    private const int NoSkill = -1;

    [SerializeField] private Transform slotContainer;
    [SerializeField] private SkillSlotWidget slotWidgetPrefab;
    [SerializeField] private RecyclingList list;
    [SerializeField] private SkillListItem listItemPrefab;
    [SerializeField] private UIButton closeButton;

    private readonly List<SkillSlotWidget> slotWidgets = new List<SkillSlotWidget>();

    // 줄마다의 값. 같은 번호가 같은 줄이다(목록의 줄 번호). 스킬 id는 스킬 표의 키라 겹치지 않는다(데이터 검사).
    private readonly List<SkillRowModel> rows = new List<SkillRowModel>();
    private readonly List<bool> learned = new List<bool>();
    private readonly List<bool> learnable = new List<bool>();
    private readonly Dictionary<int, int> rowOfSkill = new Dictionary<int, int>();
    private int selectedSkillId = NoSkill;

    // 직전에 누른 "항목"까지 봐야 해서(A→B→A는 더블탭이 아님) 항목이 아니라 창이 기억한다.
    private DoubleTapGesture skillTaps;
    // 셀을 묶을 때마다 넘기는 탭 콜백. 한 번만 만든다(묶을 때 할당하지 않게).
    private Action<int> itemTapped;

    public override WindowOptions Options => WindowOptions.ModalPopup;

    public event Action<int> SkillTapped;
    public event Action<int> SkillDoubleTapped;
    public event Action<int> SlotTapped;
    public event Action CloseTapped;

    protected override void OnInitialize()
    {
        skillTaps = new DoubleTapGesture(Settings.Timings.DoubleTapIntervalSeconds);
        itemTapped = HandleItemTapped;
        list.Initialize(listItemPrefab, BindRow);
        if (closeButton != null) closeButton.onClick.AddListener(() => CloseTapped?.Invoke());
    }

    protected override void OnOpening()
    {
        skillTaps.Reset();
    }

    // 줄 전부를 새로 받는다. 상태(배움, 배울 수 있음, 선택)는 Presenter가 이어서 준다.
    public void SetSkills(IReadOnlyList<SkillRowModel> newRows)
    {
        rows.Clear();
        learned.Clear();
        learnable.Clear();
        rowOfSkill.Clear();
        for (int i = 0; i < newRows.Count; i++)
        {
            rows.Add(newRows[i]);
            learned.Add(false);
            learnable.Add(false);
            rowOfSkill[newRows[i].Id] = i;
        }
        selectedSkillId = NoSkill;
        list.SetCount(rows.Count);
    }

    public void SetSkillLearned(int skillId, bool value)
    {
        if (!rowOfSkill.TryGetValue(skillId, out int row) || learned[row] == value) return;
        learned[row] = value;
        list.Rebind(row);
    }

    public void SetSkillLearnable(int skillId, bool value)
    {
        if (!rowOfSkill.TryGetValue(skillId, out int row) || learnable[row] == value) return;
        learnable[row] = value;
        list.Rebind(row);
    }

    public void SetSelectedSkill(int skillId)
    {
        int previous = selectedSkillId;
        if (previous == skillId) return;
        selectedSkillId = skillId;
        if (rowOfSkill.TryGetValue(previous, out int previousRow)) list.Rebind(previousRow);
        if (rowOfSkill.TryGetValue(skillId, out int row)) list.Rebind(row);
    }

    public void SetSlotCount(int count)
    {
        while (slotWidgets.Count < count)
        {
            SkillSlotWidget widget = Instantiate(slotWidgetPrefab, slotContainer);
            widget.Initialize(slotWidgets.Count, slot => SlotTapped?.Invoke(slot));
            slotWidgets.Add(widget);
        }

        for (int i = 0; i < slotWidgets.Count; i++) slotWidgets[i].gameObject.SetActive(i < count);
    }

    public void ShowSlotSkill(int slot, Sprite icon) => slotWidgets[slot].SetIcon(icon);

    public void ClearSlot(int slot) => slotWidgets[slot].SetEmpty();

    public void SetSlotCooldown(int slot, float ratio) => slotWidgets[slot].SetCooldown(ratio);

    private void BindRow(SkillListItem item, int index)
    {
        SkillRowModel row = rows[index];
        item.Bind(row, learned[index], learnable[index], row.Id == selectedSkillId, itemTapped);
    }

    private void HandleItemTapped(int skillId)
    {
        if (skillTaps.Tap(skillId, Time.unscaledTime)) SkillDoubleTapped?.Invoke(skillId);
        else SkillTapped?.Invoke(skillId);
    }
}
