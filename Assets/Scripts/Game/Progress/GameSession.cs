using System;
using System.Collections.Generic;

public enum UpgradeResult
{
    Success,
    MaxLevel,
    NotEnoughGold,
}

// 저장되는 진행도(레벨/경험치/업그레이드/스킬, 골드, 스테이지 번호)의 단일 소유자. 게임(Game)이 하나 만들어 갖는다.
// 저장되지 않는 전투 상태(현재 HP, 쿨다운, 전투 단계)는 여기 두지 않고 전투원(플레이어는 PlayerCombat)이 갖는다.
// 기준은 "저장되는가"이다.
//
// 경계(docs/COMBAT_ARCHITECTURE.md 13-6 옆 "진행도", 구조 점검 C2): 바깥(뷰, UI, 앱, 개발자 도구)에 공개된 것은
// 읽기 전용 상태와 검사된 명령(실패 이유를 돌려준다)뿐이다. 진행도를 바꾸는 공개 길은 아래 명령과 Game.LoadSnapshot뿐이다.
// 검사 없는 쓰기(세이브 적용, 스테이지 번호, 보상, 업그레이드 단계 올리기 …)는 internal이라 게임 층(Game 어셈블리)과
// 테스트만 부른다. 주인이 같은 어셈블리에 있어서 친구 선언 없이 컴파일러가 막는다(서버 상태 ServerOwnedState와 같은 모양,
// docs/SERVER_DESIGN.md 8-4). 예외는 개발자 도구 하나다(AssemblyInfo, 보상 GrantReward만 쓴다: 구조 테스트가 본다).
public sealed class GameSession
{
    private static readonly UpgradeStatType[] UpgradeTypes = (UpgradeStatType[])Enum.GetValues(typeof(UpgradeStatType));

    private readonly ReactiveProperty<int> currentStageNumber = new ReactiveProperty<int>(1);
    private readonly DerivedProperty<bool> canBuyUpgrade;

    // 레벨·경험치·업그레이드·스킬(바깥에는 읽기 전용 상태와 조회만 공개된다)
    public PlayerStats Stats { get; } = new PlayerStats();
    internal GoldWallet Wallet { get; } = new GoldWallet();

    public IReadOnlyReactiveProperty<GameNumber> Gold => Wallet.Gold;

    // 저장된 스테이지 번호. 스테이지 안의 인카운터 진행도는 의도적으로 저장하지 않는다.
    // 상태라서 해금(StageReached)이 구독한다. 흐름의 지금 스테이지(EncounterDirector.CurrentStageNumber)와 같은 이름이지만,
    // 이것은 진행도(저장되는 값)이고 저것은 흐름의 상태(시작 전 0)다.
    public IReadOnlyReactiveProperty<int> CurrentStageNumber => currentStageNumber;

    // 콘텐츠 해금(파생 상태, 저장하지 않는다).
    public ContentUnlocks Unlocks { get; }

    // 지금 골드로 살 수 있는 업그레이드가 있다(레드닷 조건). 판정은 TryUpgrade와 같은 CheckUpgrade다.
    public IReadOnlyReactiveProperty<bool> CanBuyUpgrade => canBuyUpgrade;

    // upgrades: 업그레이드 표, balance: 밸런스 설정(공격 간격 하한). skills: 스킬 표, unlockRules: 콘텐츠 해금 조건 표.
    // equipmentBonus: 장비 보유 효과(서버 소유 상태 ServerOwnedState의 파생 상태). 진행도가 아니라 전투 능력치의 원천으로만 받는다(저장하지 않는다).
    // 시험에서 쓰지 않으면 balance부터는 비워도 된다(하한이 0이 되고, 스킬이 없으면 배울 스킬도 없고, 해금 표가 없으면 묻는 콘텐츠가
    // 잠기며 에러를 남기고, 보유 효과가 없으면 0). 만드는 쪽은 Game.TryCreate 하나다.
    internal GameSession(PlayerStatDatabase statData, PlayerUpgradeDatabase upgrades, BalanceDatabase balance = null,
        IReadOnlyList<SkillData> skills = null, ContentUnlockDatabase unlockRules = null,
        IReadOnlyReactiveProperty<EquipmentBonus> equipmentBonus = null)
    {
        Stats.Initialize(statData, upgrades, balance, skills, equipmentBonus);
        Unlocks = new ContentUnlocks(unlockRules, Stats.Level, currentStageNumber);

        var sources = new List<IChangeSignal> { Wallet.Gold };
        foreach (UpgradeStatType type in UpgradeTypes) sources.Add(Stats.UpgradeLevel(type));
        canBuyUpgrade = new DerivedProperty<bool>(ComputeCanBuyUpgrade, sources.ToArray());
    }

    // ── 명령(검사하고 결과를 돌려준다. UI가 결과의 이유로 안내한다, docs/UI_DESIGN.md 10-1) ──

    // 업그레이드 규칙(골드 차감 + 스탯 증가)은 게임 규칙이라 진행도의 주인이 판정한다.
    // 결과에 실패 이유를 담아 UI가 "최대 단계"와 "골드 부족"을 구분해서 안내할 수 있게 한다.
    public UpgradeResult TryUpgrade(UpgradeStatType type)
    {
        UpgradeResult check = CheckUpgrade(type);
        if (check != UpgradeResult.Success) return check;
        if (!Wallet.TrySpendGold(Stats.GetNextUpgradeCost(type))) return UpgradeResult.NotEnoughGold;

        Stats.Upgrade(type);
        return UpgradeResult.Success;
    }

    // 지금 이 업그레이드를 살 수 있는가(바꾸지 않고 판정만). TryUpgrade와 레드닷(CanBuyUpgrade)이 같은 규칙을 쓴다.
    public UpgradeResult CheckUpgrade(UpgradeStatType type)
    {
        if (Stats.IsUpgradeMaxed(type)) return UpgradeResult.MaxLevel;
        if (Wallet.Gold.Value < Stats.GetNextUpgradeCost(type)) return UpgradeResult.NotEnoughGold;
        return UpgradeResult.Success;
    }

    // 레벨업은 자동이 아니다. 쌓인 경험치로 올릴 수 있는 만큼 올린다(캐릭터 탭의 LEVEL UP 버튼).
    public LevelUpResult TryLevelUp() => Stats.TryLevelUp();

    // 학습 조건은 플레이어 레벨.
    public LearnSkillResult LearnSkill(int skillId) => Stats.LearnSkill(skillId);

    // 배운 스킬만 장착한다. 다른 슬롯에 있던 같은 스킬은 그 슬롯에서 빠진다.
    public SkillSlotResult EquipSkill(int skillId, int slotIndex) => Stats.EquipSkill(skillId, slotIndex);

    public SkillSlotResult UnequipSkill(int slotIndex) => Stats.UnequipSkill(slotIndex);

    // ── 게임 층 안에서만(검사 없는 쓰기) ──

    // 보상(골드·경험치)을 진행도에 더하는 한 길. 처치 보상(Game)과 개발자 도구의 "더하기"가 이것을 지난다(이후 오프라인 보상도).
    // 0 이상의 유한한 값만 받는다: 음수는 보상이 아니고, NaN·무한대가 골드에 들어가면 저장 검사가 매번 거부해서
    // 그 뒤의 진행도가 저장되지 않는다. 잘못된 보상은 통째로 주지 않는다.
    internal bool GrantReward(GameNumber gold, int exp)
    {
        double amount = gold.ToDouble();
        if (double.IsNaN(amount) || double.IsInfinity(amount) || amount < 0d || exp < 0)
        {
            GameLog.Error($"[GameSession] 보상 값이 잘못돼 주지 않습니다(골드 {amount}, 경험치 {exp}).");
            return false;
        }

        double after = Wallet.Gold.Value.ToDouble() + amount;
        if (double.IsInfinity(after))
        {
            GameLog.Error($"[GameSession] 골드가 표현할 수 있는 범위를 넘어 보상을 주지 않습니다(골드 {amount}).");
            return false;
        }

        if (amount > 0d) Wallet.AddGold(gold);
        if (exp > 0) Stats.AddExp(exp);
        return true;
    }

    // 에디터의 튜닝 덮어쓰기로 데이터가 바뀌면 파생 상태를 다시 계산한다.
    internal void RecomputeFromData()
    {
        Stats.RecomputeFromData();
        canBuyUpgrade.Recompute();
        Unlocks.Recompute();
    }

    // 저장 데이터(또는 이후 서버가 돌려준 스냅샷)를 현재 세션에 적용한다. 바깥은 Game.LoadSnapshot(검사 + 재시작)으로만 부른다.
    // 객체를 새로 만들지 않고 값만 덮어쓴다 — 이 세션과 그 안의 상태를 구독하는 쪽이 옛 객체를 붙잡고 있는 일이 없게 하기 위해서다.
    // 세이브 로드와 롤백이 같은 경로를 쓴다. 받은 데이터는 복사해서 쥔다(D49): 넘긴 쪽이 나중에 고쳐도 진행도가 바뀌지 않는다.
    internal void Apply(PlayerSaveData data)
    {
        data = data != null ? data.Clone() : new PlayerSaveData();

        Stats.LoadSave(data.stats);
        Wallet.LoadGold(GameNumber.FromDouble(data.gold));
        currentStageNumber.Value = Math.Max(1, data.currentStageNumber);
    }

    // 저장 데이터 조립은 이 한 곳에서만 한다. 사본을 준다(D49): 저장(비동기일 수 있다)이 쓰는 동안 진행도가 바뀌어도 섞이지 않는다.
    // 바깥은 Game.CreateSaveData로 받는다.
    internal PlayerSaveData ToSaveData()
    {
        return new PlayerSaveData
        {
            stats = Stats.GetSaveData().Clone(),
            gold = Wallet.Gold.Value.ToDouble(),
            currentStageNumber = currentStageNumber.Value,
        };
    }

    // 흐름이 스테이지에 들어갔을 때(Game이 StageEntered를 받아서).
    internal void SetCurrentStageNumber(int stageNumber)
    {
        currentStageNumber.Value = Math.Max(1, stageNumber);
    }

    private bool ComputeCanBuyUpgrade()
    {
        foreach (UpgradeStatType type in UpgradeTypes)
        {
            if (CheckUpgrade(type) == UpgradeResult.Success) return true;
        }
        return false;
    }
}
