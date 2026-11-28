using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// 업그레이드 종류. 업그레이드 표(PlayerUpgradeDatabase)의 키라 .asset에 정수로 저장된다. 번호를 바꾸지 않는다(CLAUDE.md "직렬화 함정").
// 엑셀에는 이름으로 쓴다. 종류를 더하면 엑셀에 행도 더한다(없으면 데이터 검사가 막는다).
public enum UpgradeStatType
{
    Hp = 0,
    Attack = 1,
    AttackSpeed = 2,
}

public enum LevelUpResult
{
    Success,
    NotEnoughExp,
    MaxLevel,
}

public enum LearnSkillResult
{
    Success,
    AlreadyLearned,
    UnknownSkill,
    LevelTooLow,
}

public enum SkillSlotResult
{
    Success,
    Unchanged,
    NotLearned,
    InvalidSlot,
}

// 진행도에서 나오는 플레이어의 전투 능력치. PlayerCombat이 캐릭터 표의 값과 합쳐 플레이어 전투원에 넣는다(GameData.PlayerStatsOf).
public readonly struct PlayerCombatStats : IEquatable<PlayerCombatStats>
{
    public readonly GameNumber MaxHp;
    public readonly GameNumber AttackDamage;
    public readonly float AttackInterval;

    public PlayerCombatStats(GameNumber maxHp, GameNumber attackDamage, float attackInterval)
    {
        MaxHp = maxHp;
        AttackDamage = attackDamage;
        AttackInterval = attackInterval;
    }

    public bool Equals(PlayerCombatStats other) =>
        MaxHp == other.MaxHp && AttackDamage == other.AttackDamage && AttackInterval.Equals(other.AttackInterval);
    public override bool Equals(object obj) => obj is PlayerCombatStats other && Equals(other);
    public override int GetHashCode() => MaxHp.GetHashCode() ^ (AttackDamage.GetHashCode() * 31) ^ AttackInterval.GetHashCode();
    public override string ToString() => $"HP {MaxHp} 공격력 {AttackDamage} 간격 {AttackInterval:R}";
}

// 플레이어 진행도(레벨, 경험치, 업그레이드, 스킬)의 주인. 최종 스탯 = 레벨 기본 스탯(PlayerStatDatabase) + 업그레이드 보너스
// + 장비 보유 효과(서버 소유 상태의 파생 상태, docs/SERVER_DESIGN.md 8-7. 진행도가 아니라 원천으로만 받는다).
// (docs/COMBAT_ARCHITECTURE.md 10-10, docs/UI_DESIGN.md 5-3)
//
// - 상태(레벨, 경험치, 업그레이드 단계, 배운 스킬, 장착 슬롯)와 파생 상태(필요 경험치, 레벨업 가능, 최대 레벨, 전투 능력치)는 반응형이다.
//   구독하는 순간 지금 값을 받고, 바뀌면 따라온다. 진행도를 통째로 바꿔도(LoadSave) 값만 덮어쓰면 화면과 캐릭터가 따라온다.
// - 사건(레벨업, 업그레이드, 스킬 학습·장착)은 저장 계기다. 명령이 상태를 다 바꾼 뒤 마지막에 낸다. LoadSave는 내지 않는다.
// - 규칙: 저장 데이터(DTO)를 먼저 바꾸고 상태를 알린다. 파생 상태는 DTO에서 계산하므로 중간 조합이 바깥에 보이지 않고,
//   알림을 받은 쪽이 바로 저장해도 새 값이 나간다.
// - 경계(구조 점검 C2): 바깥에 공개된 것은 읽기(상태, 파생 상태, 사건, 조회)뿐이다. 바꾸는 함수는 모두 internal이고,
//   바깥은 진행도의 주인(GameSession)의 검사된 명령을 부른다. 서버 상태(ServerOwnedState)와 같은 모양이다.
public sealed class PlayerStats
{
    // 만드는 쪽은 GameSession이다.
    internal PlayerStats() { }

    // ── 참조 ────────────────────────────────────────────────
    // 레벨 표. 필수이고 행이 하나 이상이다(Initialize가 확인한다: 만드는 길은 Game.TryCreate이고 데이터 한 벌이 표를 보장한다).
    // 행이 없는 레벨의 규칙(범위 밖 = 마지막 행, 빠진 레벨 = 가장 가까운 행 + 한 번 알림)은 표(GetByLevel) 한 곳에 있다.
    private PlayerStatDatabase statData;
    // 업그레이드 표와 밸런스 설정(공격 간격 하한). 행은 쓸 때마다 표에서 찾는다(튜닝 덮어쓰기가 행 값을 바꾸면 RecomputeFromData로 따라온다).
    private PlayerUpgradeDatabase upgrades;
    private BalanceDatabase balance;
    // 장비 보유 효과(ServerOwnedState.EquipmentBonus). 없으면(시험, 씬 없는 실행) 0.
    private IReadOnlyReactiveProperty<EquipmentBonus> equipmentBonus;
    private PlayerStatsSaveData saveData = new PlayerStatsSaveData();

    // 배울 수 있는 스킬 전부(스킬 표). 학습 조건과 "배울 스킬 있음"이 이것을 본다.
    private IReadOnlyList<SkillData> skills = Array.Empty<SkillData>();
    private readonly Dictionary<int, SkillData> skillsById = new Dictionary<int, SkillData>();

    // 스탯 종류별 동작(IUpgradeStat)을 한 곳에 등록. 새 스탯은 IUpgradeStat 구현 클래스 하나를 만들어 여기에 등록한다.
    private Dictionary<UpgradeStatType, IUpgradeStat> upgradeStats;

    // ── 상태 ────────────────────────────────────────────────
    private readonly ReactiveProperty<int> level = new ReactiveProperty<int>(1);
    private readonly ReactiveProperty<int> exp = new ReactiveProperty<int>(0);
    private readonly Dictionary<UpgradeStatType, ReactiveProperty<int>> upgradeLevels = new Dictionary<UpgradeStatType, ReactiveProperty<int>>();

    // 모음은 내용을 고치지 않고 새 목록으로 교체한다. 바꾸는 곳은 SetLearnedSkills/SetEquippedSlots뿐이다.
    private readonly ReactiveProperty<IReadOnlyList<int>> learnedSkills =
        new ReactiveProperty<IReadOnlyList<int>>(Array.Empty<int>());
    private readonly ReactiveProperty<IReadOnlyList<int>> equippedSlots =
        new ReactiveProperty<IReadOnlyList<int>>(Array.AsReadOnly(new PlayerStatsSaveData().equippedSkillSlotIds));

    // ── 파생 상태(Initialize에서 만든다) ─────────────────────
    private DerivedProperty<int> requiredExp;
    private DerivedProperty<bool> isMaxLevel;
    private DerivedProperty<bool> canLevelUp;
    private DerivedProperty<PlayerCombatStats> combatStats;
    private DerivedProperty<bool> hasLearnableSkill;

    // ── 사건(저장 계기) ─────────────────────────────────────
    private readonly Subject<int> levelReached = new Subject<int>();
    private readonly Subject<UpgradeStatType> upgraded = new Subject<UpgradeStatType>();
    private readonly Subject<int> skillLearned = new Subject<int>();
    private readonly Subject<int> skillEquipChanged = new Subject<int>();

    public IReadOnlyReactiveProperty<int> Level => level;
    public IReadOnlyReactiveProperty<int> Exp => exp;
    public IReadOnlyReactiveProperty<int> UpgradeLevel(UpgradeStatType type) => upgradeLevels[type];
    public IReadOnlyReactiveProperty<IReadOnlyList<int>> LearnedSkills => learnedSkills;
    public IReadOnlyReactiveProperty<IReadOnlyList<int>> EquippedSlots => equippedSlots;

    public IReadOnlyReactiveProperty<int> RequiredExp => requiredExp;
    public IReadOnlyReactiveProperty<bool> IsMaxLevel => isMaxLevel;
    // 레벨업은 자동이 아니다. 경험치는 쌓이고, 캐릭터 탭의 LEVEL UP 버튼이 TryLevelUp을 부른다.
    public IReadOnlyReactiveProperty<bool> CanLevelUp => canLevelUp;
    public IReadOnlyReactiveProperty<PlayerCombatStats> CombatStats => combatStats;
    // 지금 레벨로 배울 수 있는데 아직 배우지 않은 스킬이 있다(레드닷 조건, docs/UI_DESIGN.md 5-8).
    public IReadOnlyReactiveProperty<bool> HasLearnableSkill => hasLearnableSkill;

    // 레벨업한 뒤의 레벨(여러 레벨을 한 번에 올리면 끝 레벨로 한 번).
    public Observable<int> LevelReached => levelReached;
    public Observable<UpgradeStatType> Upgraded => upgraded;
    public Observable<int> SkillLearned => skillLearned;       // 스킬 id
    public Observable<int> SkillEquipChanged => skillEquipChanged; // 명령이 바꾼 슬롯 번호

    public int MaxLevel => statData.MaxLevel;

    // ── 초기화 ──────────────────────────────────────────────

    // 이동속도처럼 저장되지 않는 캐릭터 속성은 여기(진행도)가 아니라 캐릭터가 갖는다.
    // statData: 레벨 표(필수, 행이 하나 이상. 없으면 예외: 개발 오류다).
    // skills: 스킬 표의 데이터 행(GameData가 넘긴다, 그림 자산은 모른다). 없으면 배울 스킬이 없다.
    // upgrades: 업그레이드 표. 종류의 행이 없으면 그 업그레이드는 살 수 없고 효과가 0이다(데이터 검사가 먼저 막는다, 여기서는 에러만 남긴다).
    // balance: 밸런스 설정(공격 간격 하한). 설정 행이 없으면 게임이 시작하지 않는다(GameDataAssets.Prepare). 시험에서 없으면 하한 0.
    // equipmentBonus: 장비 보유 효과(서버 소유 상태가 계산한다). 전투 능력치의 원천이다. 없으면 0.
    internal void Initialize(PlayerStatDatabase statData, PlayerUpgradeDatabase upgrades, BalanceDatabase balance, IReadOnlyList<SkillData> skills = null,
        IReadOnlyReactiveProperty<EquipmentBonus> equipmentBonus = null)
    {
        if (upgradeStats != null) throw new InvalidOperationException("PlayerStats는 한 번만 초기화한다.");
        this.statData = statData ?? throw new ArgumentNullException(nameof(statData), "레벨 표(PlayerStatDatabase)가 없다.");
        if (statData.MaxLevel < 1) throw new ArgumentException("레벨 표(PlayerStatDatabase)에 행이 없다.", nameof(statData));
        this.upgrades = upgrades;
        this.balance = balance;
        this.equipmentBonus = equipmentBonus;

        this.skills = skills ?? Array.Empty<SkillData>();
        foreach (SkillData skill in this.skills)
        {
            if (skill != null) skillsById[skill.Id] = skill;
        }

        IUpgradeStat[] stats =
        {
            new HpUpgradeStat(this),
            new AttackUpgradeStat(this),
            new AttackSpeedUpgradeStat(this),
        };

        upgradeStats = new Dictionary<UpgradeStatType, IUpgradeStat>();
        foreach (IUpgradeStat stat in stats)
        {
            upgradeStats[stat.Type] = stat;
            upgradeLevels[stat.Type] = new ReactiveProperty<int>(0);
            if (upgrades != null && upgrades.Get(stat.Type) == null)
                Debug.LogError($"[PlayerStats] PlayerUpgradeDatabase에 {stat.Type}의 행이 없어 그 업그레이드를 살 수 없습니다.");
        }

        requiredExp = new DerivedProperty<int>(() => statData.GetRequiredExp(saveData.level), level);
        isMaxLevel = new DerivedProperty<bool>(() => saveData.level >= MaxLevel, level);
        canLevelUp = new DerivedProperty<bool>(
            () => saveData.level < MaxLevel && saveData.currentExp >= RequiredExpOf(saveData.level), level, exp);

        // 전투 능력치의 원천은 손으로 적는다: 레벨, 업그레이드 단계 전부, 장비 보유 효과(있으면).
        var sources = new List<IChangeSignal> { level };
        sources.AddRange(upgradeLevels.Values);
        if (equipmentBonus != null) sources.Add(equipmentBonus);
        combatStats = new DerivedProperty<PlayerCombatStats>(ComputeCombatStats, sources.ToArray());
        hasLearnableSkill = new DerivedProperty<bool>(ComputeHasLearnableSkill, level, learnedSkills);

        LoadSave(null); // 기본값
    }

    // 에디터의 튜닝 덮어쓰기처럼 데이터(레벨 표, 업그레이드 설정, 스킬 표)가 바뀌면 파생 상태를 다시 계산한다.
    internal void RecomputeFromData()
    {
        requiredExp.Recompute();
        isMaxLevel.Recompute();
        canLevelUp.Recompute();
        combatStats.Recompute();
        hasLearnableSkill.Recompute();
    }

    // GameSession.Apply()가 호출한다. 객체를 새로 만들지 않고 값만 덮어쓴다(참조하는 쪽이 다시 연결할 필요가 없다).
    // 실행 중에도 불릴 수 있다(진행도 교체, 서버 롤백). 상태가 바뀌므로 구독하는 쪽이 따라온다. 저장 계기 사건은 내지 않는다.
    internal void LoadSave(PlayerStatsSaveData data)
    {
        saveData = data ?? new PlayerStatsSaveData();
        saveData.learnedSkillIds ??= new List<int>();
        saveData.equippedSkillSlotIds ??= new PlayerStatsSaveData().equippedSkillSlotIds;

        // DTO가 다 정해진 뒤에 알린다. 파생 상태는 첫 알림에서 이미 최종 값이 된다.
        level.Value = saveData.level;
        exp.Value = saveData.currentExp;
        foreach (KeyValuePair<UpgradeStatType, IUpgradeStat> pair in upgradeStats)
            upgradeLevels[pair.Key].Value = pair.Value.GetLevel();
        SetLearnedSkills(saveData.learnedSkillIds);
        SetEquippedSlots(saveData.equippedSkillSlotIds);
    }

    // ── 경험치 / 레벨업 ─────────────────────────────────────
    // 경험치는 쌓이기만 하고, 레벨업은 TryLevelUp()을 명시적으로 불러야 일어난다(캐릭터 탭의 LEVEL UP 버튼).
    // 경험치 획득은 저장 계기가 아니다(처치마다 저장하면 잦다). 앱을 내리거나 끌 때, 다른 계기에서 같이 저장된다.

    // 보상 경로(GameSession.GrantReward)만 부른다. 레벨업이 수동이라 경험치가 계속 쌓일 수 있어서 int 끝에서 멈춘다(넘쳐서 음수가 되지 않게).
    internal void AddExp(int amount)
    {
        if (amount <= 0 || saveData.level >= MaxLevel) return;

        saveData.currentExp = (int)Math.Min(int.MaxValue, (long)saveData.currentExp + amount);
        exp.Value = saveData.currentExp;
    }

    // 밀린 경험치가 여러 레벨 분량이면 한 번에 다 올린다. 상태와 사건은 끝에서 한 번씩 알린다.
    // 실패하면 이유를 돌려준다(UI가 이유별로 안내한다, docs/UI_DESIGN.md 10-1). 바깥은 GameSession.TryLevelUp으로 부른다.
    internal LevelUpResult TryLevelUp()
    {
        if (saveData.level >= MaxLevel) return LevelUpResult.MaxLevel;
        if (!canLevelUp.Value) return LevelUpResult.NotEnoughExp;

        while (saveData.level < MaxLevel && saveData.currentExp >= RequiredExpOf(saveData.level))
        {
            saveData.currentExp -= RequiredExpOf(saveData.level);
            saveData.level++;
        }

        level.Value = saveData.level;
        exp.Value = saveData.currentExp;
        GameLog.Trace($"[PlayerStats] 레벨업 → Lv.{saveData.level} | {combatStats.Value}");
        levelReached.OnNext(saveData.level);
        return LevelUpResult.Success;
    }

    // ── 업그레이드 (돈은 GameSession.TryUpgrade가 검사) ─────

    // 지금 단계에서 한 단계 올리는 비용(업그레이드 표의 공식). 행이 없으면 0(살 수 없다: IsUpgradeMaxed).
    public GameNumber GetNextUpgradeCost(UpgradeStatType type)
    {
        PlayerUpgradeData row = UpgradeRow(type);
        return row != null ? row.CostAt(upgradeStats[type].GetLevel()) : GameNumber.Zero;
    }

    // 더 올릴 수 없다: 최대 단계(0 = 제한 없음)에 닿았거나 표에 그 종류의 행이 없다.
    public bool IsUpgradeMaxed(UpgradeStatType type)
    {
        PlayerUpgradeData row = UpgradeRow(type);
        return row == null || row.IsMaxedAt(upgradeStats[type].GetLevel());
    }

    // 이 업그레이드를 한 단계 더 했을 때의 전투 능력치(캐릭터 탭의 "현재 → 다음" 표시용).
    // 실제 능력치(CombatStats)와 같은 계산을 쓰므로 공식이 바뀌어도 미리보기가 따로 틀리지 않는다.
    // 최대 단계여도 한 단계 위를 계산한다(살 수 있는지는 IsUpgradeMaxed가 정한다).
    public PlayerCombatStats PreviewUpgrade(UpgradeStatType type) => ComputeCombatStats(type);

    // 골드 검사 없이 한 단계 올린다. 골드 차감과 함께 GameSession.TryUpgrade만 부른다.
    internal void Upgrade(UpgradeStatType type)
    {
        if (IsUpgradeMaxed(type))
        {
            Debug.LogWarning($"[PlayerStats] {type} 최대 업그레이드 도달");
            return;
        }

        IUpgradeStat stat = upgradeStats[type];
        stat.IncrementLevel();
        upgradeLevels[type].Value = stat.GetLevel();

        GameLog.Trace($"[PlayerStats] {type} 업그레이드 → Lv.{stat.GetLevel()} | {combatStats.Value}");
        upgraded.OnNext(type);
    }

    // ── 스킬 학습 / 장착 ────────────────────────────────────
    // 학습 조건은 플레이어 레벨만 체크. 명령은 동기 + 실패 이유 반환. 상태를 다 바꾼 뒤에 사건을 낸다.
    // 명령의 바깥 입구는 GameSession(LearnSkill, EquipSkill, UnequipSkill)이다.

    public bool IsSkillLearned(int skillId) => learnedSkills.Value.Contains(skillId);

    public bool CanLearnSkill(int skillId) => CheckLearnSkill(skillId) == LearnSkillResult.Success;

    internal LearnSkillResult LearnSkill(int skillId)
    {
        LearnSkillResult result = CheckLearnSkill(skillId);
        if (result != LearnSkillResult.Success) return result;

        SetLearnedSkills(learnedSkills.Value.Append(skillId));
        GameLog.Trace($"[PlayerStats] 스킬 학습: {skillId}");
        skillLearned.OnNext(skillId);
        return LearnSkillResult.Success;
    }

    public int GetEquippedSkillId(int slotIndex)
    {
        IReadOnlyList<int> slots = equippedSlots.Value;
        if (slotIndex < 0 || slotIndex >= slots.Count) return PlayerStatsSaveData.EmptySlot;
        return slots[slotIndex];
    }

    internal SkillSlotResult EquipSkill(int skillId, int slotIndex)
    {
        if (!IsValidSlot(slotIndex)) return SkillSlotResult.InvalidSlot;
        if (!IsSkillLearned(skillId)) return SkillSlotResult.NotLearned;

        // 새 목록은 내용이 같아도 "다른 값"으로 알려지므로, 바뀌지 않는 명령은 여기서 거른다.
        if (equippedSlots.Value[slotIndex] == skillId) return SkillSlotResult.Unchanged;

        int[] slots = equippedSlots.Value.ToArray();

        // 다른 슬롯에 이미 배치되어 있던 스킬이면 그 슬롯은 비운다 (중복 배치 방지)
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] == skillId) slots[i] = PlayerStatsSaveData.EmptySlot;
        }

        slots[slotIndex] = skillId;
        SetEquippedSlots(slots);
        skillEquipChanged.OnNext(slotIndex);
        return SkillSlotResult.Success;
    }

    internal SkillSlotResult UnequipSkill(int slotIndex)
    {
        if (!IsValidSlot(slotIndex)) return SkillSlotResult.InvalidSlot;
        if (equippedSlots.Value[slotIndex] == PlayerStatsSaveData.EmptySlot) return SkillSlotResult.Unchanged;

        int[] slots = equippedSlots.Value.ToArray();
        slots[slotIndex] = PlayerStatsSaveData.EmptySlot;
        SetEquippedSlots(slots);
        skillEquipChanged.OnNext(slotIndex);
        return SkillSlotResult.Success;
    }

    private LearnSkillResult CheckLearnSkill(int skillId)
    {
        if (IsSkillLearned(skillId)) return LearnSkillResult.AlreadyLearned;
        if (!skillsById.TryGetValue(skillId, out SkillData skill)) return LearnSkillResult.UnknownSkill;

        return saveData.level >= skill.RequiredLevel ? LearnSkillResult.Success : LearnSkillResult.LevelTooLow;
    }

    // 학습 조건(CheckLearnSkill)과 같은 규칙을 저장 데이터에서 계산한다(진행도 교체 도중의 조합이 보이지 않게).
    private bool ComputeHasLearnableSkill()
    {
        // 저장 데이터의 목록은 null이 아니다(기본값도, LoadSave가 채운 것도).
        List<int> learned = saveData.learnedSkillIds;
        foreach (SkillData skill in skills)
        {
            if (skill == null) continue;
            if (saveData.level >= skill.RequiredLevel && !learned.Contains(skill.Id)) return true;
        }
        return false;
    }

    private bool IsValidSlot(int slotIndex) => slotIndex >= 0 && slotIndex < equippedSlots.Value.Count;

    // DTO를 먼저 맞추고 상태를 알린다. 알림을 받은 쪽이 바로 저장해도 새 값이 나간다.
    private void SetLearnedSkills(IEnumerable<int> skillIds)
    {
        int[] next = skillIds.ToArray();
        saveData.learnedSkillIds = new List<int>(next);
        learnedSkills.Value = Array.AsReadOnly(next);
    }

    private void SetEquippedSlots(IEnumerable<int> skillIds)
    {
        int[] next = skillIds.ToArray();
        saveData.equippedSkillSlotIds = (int[])next.Clone();
        equippedSlots.Value = Array.AsReadOnly(next);
    }

    // ── 계산(파생 상태와 업그레이드 표시가 쓴다) ─────────────

    private int RequiredExpOf(int atLevel) => statData.GetRequiredExp(atLevel);

    private PlayerUpgradeData UpgradeRow(UpgradeStatType type) => upgrades != null ? upgrades.Get(type) : null;

    // 한 단계의 효과(표의 amountPerLevel). 행이 없으면 0.
    private float AmountPerLevel(UpgradeStatType type) => UpgradeRow(type)?.AmountPerLevel ?? 0f;

    // 공격 간격의 하한(밸런스 설정). 설정이 없으면(시험) 0.
    private float MinAttackInterval => balance != null && balance.Settings != null ? balance.Settings.MinAttackInterval : 0f;

    // HP·공격력은 전투 수치라 GameNumber다(D14, 계산은 double이라 int처럼 넘치지 않는다).
    private PlayerCombatStats ComputeCombatStats() => ComputeCombatStats(null);

    // plusOne: 그 업그레이드만 한 단계 더 한 것으로 계산한다(미리보기). 실제 능력치와 미리보기가 이 한 함수를 쓴다.
    // 단계는 long으로 센다(int 최대 단계에서 +1이 넘치지 않게). 공격 간격은 예전과 같은 float 계산(정수 × float)이라
    // 전투 시각이 비트 단위로 그대로다. 증가량과 하한은 데이터(업그레이드 표, 밸런스 설정, 구조 점검 A6)이고 형식도 예전과 같다
    // (HP·공격력 증가량은 예전 int였지만 float로 정확히 같은 정수라 계산 결과가 같다).
    // 장비 보유 효과는 맨 끝에 더한다(레벨 기본 + 업그레이드 + 보유 효과, docs/SERVER_DESIGN.md 8-7). 효과가 0(+0.0)이면
    // x + 0.0 = x라 보유 효과가 생기기 전과 비트 단위로 같다(전투 기준선이 그대로).
    private PlayerCombatStats ComputeCombatStats(UpgradeStatType? plusOne)
    {
        long LevelOf(UpgradeStatType type) => (long)upgradeStats[type].GetLevel() + (plusOne == type ? 1 : 0);

        PlayerStatData baseStat = statData.GetByLevel(saveData.level);
        EquipmentBonus bonus = equipmentBonus != null ? equipmentBonus.Value : EquipmentBonus.None;
        return new PlayerCombatStats(
            GameNumber.FromDouble((double)baseStat.BaseMaxHp + (double)LevelOf(UpgradeStatType.Hp) * AmountPerLevel(UpgradeStatType.Hp) + bonus.MaxHp.ToDouble()),
            GameNumber.FromDouble((double)baseStat.BaseAttackDamage + (double)LevelOf(UpgradeStatType.Attack) * AmountPerLevel(UpgradeStatType.Attack) + bonus.Attack.ToDouble()),
            Mathf.Max(MinAttackInterval, baseStat.BaseAttackInterval - LevelOf(UpgradeStatType.AttackSpeed) * AmountPerLevel(UpgradeStatType.AttackSpeed)));
    }

    // 지금 저장 데이터 그 자체(사본이 아님). 업그레이드 단계 칸(IUpgradeStat)과 세이브 조립(GameSession.ToSaveData, 사본을 만든다)만 쓴다.
    // 이것으로 값을 고치면 상태에 알려지지 않는다. 바꿀 때는 위 명령을 쓴다.
    internal PlayerStatsSaveData GetSaveData() => saveData;
}
