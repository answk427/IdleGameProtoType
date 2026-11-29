using System;
using System.Collections.Generic;
using System.Linq;

// 스킬 관리 창의 로직. uGUI를 모른다(데이터는 주입받은 스킬 표만 안다).
// - 배운 스킬을 탭(선택) → 슬롯을 탭하면 배치. 선택 없이 슬롯을 탭하면 비움.
// - 미학습 스킬은 더블탭으로 학습 (조건은 모델이 판정).
// 슬롯은 캐릭터가 아니라 EquippedSlots 상태로 그리고, 쿨다운은 그 슬롯의 스킬 id로 묻는다(구독 순서에 기대지 않는다, 구조 점검 C3).
// 학습·장착은 진행도의 검사된 명령(GameSession)을 부른다.
public sealed class SkillManagePresenter : IWindowPresenter
{
    private const int NoSelection = -1;

    private readonly ISkillManageView view;
    private readonly GameSession session;
    private readonly PlayerStats stats;
    private readonly Func<int, float> skillCooldownRatio;
    private readonly IWindowContext window;
    private readonly IToastService toasts;
    private readonly UIText text;

    private readonly List<SkillRowModel> rows = new List<SkillRowModel>();
    private readonly Dictionary<int, SkillEntry> skillsById = new Dictionary<int, SkillEntry>();

    private readonly ReactiveProperty<int> selectedSkill = new ReactiveProperty<int>(NoSelection);
    private readonly CompositeDisposable disposables = new CompositeDisposable();

    public SkillManagePresenter(
        ISkillManageView view,
        GameSession session,
        IReadOnlyList<SkillEntry> skills,
        Func<int, float> skillCooldownRatio,
        IWindowContext window,
        IToastService toasts,
        UIText text)
    {
        this.view = view;
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        stats = session.Stats;
        this.skillCooldownRatio = skillCooldownRatio;
        this.window = window;
        this.toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        this.text = text ?? throw new ArgumentNullException(nameof(text));

        foreach (SkillEntry entry in skills)
        {
            if (entry?.data == null) continue;

            // 이름은 스킬 행이 아니라 화면 글 표에 있다(skill.<id>.name).
            rows.Add(new SkillRowModel(entry.data.Id, entry.icon, text.Get(DataTextKeys.SkillName(entry.data.Id)),
                text.Format(TextKeys.Common.Level, entry.data.RequiredLevel)));
            skillsById[entry.data.Id] = entry;
        }

        view.SetSkills(rows);
        view.SetSlotCount(stats.EquippedSlots.Value.Count);

        stats.LearnedSkills.Subscribe(RenderLearned).AddTo(disposables);
        // 레드닷: 지금 배울 수 있는 줄. 판정은 진행도의 학습 조건(CanLearnSkill)이고, 레벨이나 배운 목록이 바뀌면 다시 그린다.
        stats.Level.Subscribe(_ => RenderLearnable()).AddTo(disposables);
        stats.LearnedSkills.Subscribe(_ => RenderLearnable()).AddTo(disposables);
        stats.EquippedSlots.Subscribe(RenderSlots).AddTo(disposables);
        selectedSkill.Subscribe(view.SetSelectedSkill).AddTo(disposables);

        view.SkillTapped += HandleSkillTapped;
        view.SkillDoubleTapped += HandleSkillDoubleTapped;
        view.SlotTapped += HandleSlotTapped;
        view.CloseTapped += HandleCloseTapped;
    }

    // skillCooldownRatio: 스킬 id → 쿨다운 비율(PlayerCombat.GetSkillCooldownRatio). 빈 슬롯은 0.
    public void Tick()
    {
        IReadOnlyList<int> slots = stats.EquippedSlots.Value;
        for (int slot = 0; slot < slots.Count; slot++)
            view.SetSlotCooldown(slot, slots[slot] == PlayerStatsSaveData.EmptySlot ? 0f : skillCooldownRatio(slots[slot]));
    }

    public void Dispose()
    {
        view.SkillTapped -= HandleSkillTapped;
        view.SkillDoubleTapped -= HandleSkillDoubleTapped;
        view.SlotTapped -= HandleSlotTapped;
        view.CloseTapped -= HandleCloseTapped;

        disposables.Dispose();
    }

    private void RenderLearned(IReadOnlyList<int> learned)
    {
        foreach (SkillRowModel row in rows) view.SetSkillLearned(row.Id, learned.Contains(row.Id));
    }

    private void RenderLearnable()
    {
        foreach (SkillRowModel row in rows) view.SetSkillLearnable(row.Id, stats.CanLearnSkill(row.Id));
    }

    private void RenderSlots(IReadOnlyList<int> slots)
    {
        for (int slot = 0; slot < slots.Count; slot++)
        {
            if (skillsById.TryGetValue(slots[slot], out SkillEntry entry)) view.ShowSlotSkill(slot, entry.icon);
            else view.ClearSlot(slot);
        }
    }

    private void HandleSkillTapped(int skillId)
    {
        if (!stats.IsSkillLearned(skillId)) return; // 배우지 않은 스킬은 배치 선택 불가

        // 같은 항목을 다시 탭하면 선택 해제
        selectedSkill.Value = selectedSkill.Value == skillId ? NoSelection : skillId;
    }

    // 학습 조건은 진행도가 판정한다. 레벨이 모자라면 몇 레벨부터인지 알린다.
    // 이미 배운 스킬의 더블탭은 선택/해제의 연속이라 알리지 않는다. 없는 스킬은 데이터 오류라 로그만 남긴다.
    private void HandleSkillDoubleTapped(int skillId)
    {
        switch (session.LearnSkill(skillId))
        {
            case LearnSkillResult.LevelTooLow:
                if (skillsById.TryGetValue(skillId, out SkillEntry entry)) toasts.Show(FormatLevelTooLow(text, entry.data.RequiredLevel));
                break;
            case LearnSkillResult.UnknownSkill:
                UnityEngine.Debug.LogError($"[SkillManagePresenter] 게임 데이터에 없는 스킬입니다: {skillId}");
                break;
        }
    }

    // "레벨 2가/3이"처럼 숫자에 따라 조사가 바뀌지 않게 "부터"를 쓴다(글 표의 글).
    public static string FormatLevelTooLow(UIText text, int requiredLevel) => text.Format(TextKeys.Skill.LevelTooLow, requiredLevel);

    private void HandleSlotTapped(int slot)
    {
        int selected = selectedSkill.Value;
        if (selected == NoSelection)
        {
            session.UnequipSkill(slot);
            return;
        }

        session.EquipSkill(selected, slot);
        selectedSkill.Value = NoSelection;
    }

    private void HandleCloseTapped() => window.Close();
}
