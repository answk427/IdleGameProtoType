using System.Collections.Generic;
using NUnit.Framework;
using Newtonsoft.Json;
using UnityEngine;

// 진행도 모델(PlayerStats)의 규칙(docs/COMBAT_ARCHITECTURE.md 10-10).
// - 상태·파생 상태가 명령마다 맞게 바뀌고 한 번만 알린다. 저장 계기 사건은 명령마다 정확히 한 번.
// - 레벨업은 수동이다(D34): 경험치는 쌓이기만 하고, TryLevelUp이 여러 레벨을 한 번에 올리고 나머지를 남기며 최대 레벨에서 멈춘다.
[TestFixture]
public class PlayerStatsTests
{
    private PlayerStatDatabase statDatabase;
    private PlayerUpgradeDatabase upgrades;
    private BalanceDatabase balance;
    private PlayerStats stats;

    private static PlayerStatData MakeLevel(int level, int requiredExp, int baseMaxHp, int baseAttackDamage)
    {
        string json = "{" +
            $"\"level\":{level}," +
            $"\"requiredExp\":{requiredExp}," +
            $"\"baseMaxHp\":{baseMaxHp}," +
            $"\"baseAttackDamage\":{baseAttackDamage}," +
            "\"baseAttackInterval\":1.0" +
            "}";
        return JsonConvert.DeserializeObject<PlayerStatData>(json);
    }

    [SetUp]
    public void SetUp()
    {
        statDatabase = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        statDatabase.ReplaceRows(new[]
        {
            MakeLevel(1, requiredExp: 100, baseMaxHp: 50, baseAttackDamage: 10),
            MakeLevel(2, requiredExp: 200, baseMaxHp: 70, baseAttackDamage: 14),
            MakeLevel(3, requiredExp: 300, baseMaxHp: 90, baseAttackDamage: 18),
        });

        upgrades = TestTables.Upgrades(
            hp: (20f, 50, 1.15f),
            attack: (3f, 80, 1.18f),
            attackSpeed: (0.05f, TestTables.DefaultAttackSpeed.baseCost, TestTables.DefaultAttackSpeed.multiplier),
            maxLevel: 0);
        balance = TestTables.Balance(minAttackInterval: 0.1f);

        stats = new PlayerStats();
        stats.Initialize(statDatabase, upgrades, balance);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(statDatabase);
        Object.DestroyImmediate(upgrades);
        Object.DestroyImmediate(balance);
    }

    // 구독 직후의 현재 값은 빼고, 그 뒤에 온 값만 모은다.
    private static List<T> Record<T>(IReadOnlyReactiveProperty<T> property)
    {
        var seen = new List<T>();
        bool initial = true;
        property.Subscribe(v => { if (!initial) seen.Add(v); });
        initial = false;
        return seen;
    }

    private static List<T> Record<T>(Observable<T> events)
    {
        var seen = new List<T>();
        events.Subscribe(seen.Add);
        return seen;
    }

    // ── 시작 ──

    // 레벨 표는 필수이고 행이 있어야 한다(구조 점검 "코드 품질": 예전에는 어떤 곳은 null을 검사하고 능력치 계산은 검사 없이 썼다).
    // 행이 없는 레벨의 규칙은 표(GetByLevel) 한 곳이다.
    [Test]
    public void Initialize_RequiresALevelTableWithRows()
    {
        Assert.Throws<System.ArgumentNullException>(() => new PlayerStats().Initialize(null, upgrades, balance));

        var empty = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        try
        {
            Assert.Throws<System.ArgumentException>(() => new PlayerStats().Initialize(empty, upgrades, balance));
        }
        finally
        {
            Object.DestroyImmediate(empty);
        }
    }

    // 세이브의 레벨이 표보다 높아도(데이터가 줄었는데 세이브는 그대로) 마지막 행으로 계산한다(표의 규칙).
    [Test]
    public void LevelAboveTheTable_UsesTheLastRow()
    {
        stats.LoadSave(new PlayerStatsSaveData { level = 99 });
        Assert.AreEqual(90, stats.CombatStats.Value.MaxHp.ToDouble());
        Assert.IsTrue(stats.IsMaxLevel.Value);
        Assert.IsFalse(stats.CanLevelUp.Value);
    }

    [Test]
    public void FreshPlayer_StartsAtLevel1_WithBaseStats()
    {
        Assert.AreEqual(1, stats.Level.Value);
        Assert.AreEqual(0, stats.Exp.Value);
        Assert.AreEqual(100, stats.RequiredExp.Value);
        Assert.IsFalse(stats.CanLevelUp.Value);
        Assert.IsFalse(stats.IsMaxLevel.Value);
        Assert.AreEqual((GameNumber)50, stats.CombatStats.Value.MaxHp);
        Assert.AreEqual((GameNumber)10, stats.CombatStats.Value.AttackDamage);
        Assert.AreEqual(1f, stats.CombatStats.Value.AttackInterval);
    }

    // ── 경험치와 레벨업(D34) ──

    [Test]
    public void AddExp_BelowRequiredExp_OnlyAccumulates()
    {
        stats.AddExp(99);

        Assert.AreEqual(1, stats.Level.Value);
        Assert.AreEqual(99, stats.Exp.Value);
        Assert.IsFalse(stats.CanLevelUp.Value);
    }

    [Test]
    public void AddExp_ExactlyRequiredExp_EnablesLevelUp_AndTryLevelUpCarriesZero()
    {
        stats.AddExp(100);
        Assert.AreEqual(1, stats.Level.Value, "레벨업은 자동이 아니다");
        Assert.IsTrue(stats.CanLevelUp.Value);

        Assert.AreEqual(LevelUpResult.Success, stats.TryLevelUp());

        Assert.AreEqual(2, stats.Level.Value);
        Assert.AreEqual(0, stats.Exp.Value);
        Assert.AreEqual(200, stats.RequiredExp.Value);
        Assert.IsFalse(stats.CanLevelUp.Value);
        Assert.AreEqual((GameNumber)70, stats.CombatStats.Value.MaxHp);
    }

    [Test]
    public void TryLevelUp_WithLargeExp_ChainsLevels_KeepsRemainder_AndStopsAtMaxLevel()
    {
        // 100(1→2) + 200(2→3) = 300, 50 남음. 3이 최대 레벨이라 더 오르지 않는다.
        stats.AddExp(350);
        Assert.AreEqual(1, stats.Level.Value);

        Assert.AreEqual(LevelUpResult.Success, stats.TryLevelUp());

        Assert.AreEqual(3, stats.Level.Value);
        Assert.AreEqual(50, stats.Exp.Value);
        Assert.IsTrue(stats.IsMaxLevel.Value);
        Assert.IsFalse(stats.CanLevelUp.Value);
        Assert.AreEqual((GameNumber)18, stats.CombatStats.Value.AttackDamage);
    }

    [Test]
    public void TryLevelUp_NotifiesOnce_WithFinalValues()
    {
        List<int> levels = Record(stats.Level);
        List<int> exps = Record(stats.Exp);
        List<PlayerCombatStats> combat = Record(stats.CombatStats);
        List<int> reached = Record(stats.LevelReached);
        stats.AddExp(350);
        exps.Clear();

        stats.TryLevelUp();

        CollectionAssert.AreEqual(new[] { 3 }, levels, "여러 레벨을 올려도 레벨 알림은 끝 레벨로 한 번");
        CollectionAssert.AreEqual(new[] { 50 }, exps);
        Assert.AreEqual(1, combat.Count, "전투 능력치도 최종 값으로 한 번");
        CollectionAssert.AreEqual(new[] { 3 }, reached, "저장 계기도 한 번");
    }

    [Test]
    public void TryLevelUp_WhenNotEnoughExp_ReturnsReason_AndRaisesNothing()
    {
        List<int> reached = Record(stats.LevelReached);
        stats.AddExp(99);

        Assert.AreEqual(LevelUpResult.NotEnoughExp, stats.TryLevelUp());
        Assert.IsEmpty(reached);
        Assert.AreEqual(1, stats.Level.Value);
    }

    [Test]
    public void AddExp_AtMaxLevel_OrNonPositive_IsIgnored()
    {
        stats.AddExp(-5);
        stats.AddExp(0);
        Assert.AreEqual(0, stats.Exp.Value);

        stats.AddExp(300);
        stats.TryLevelUp();
        Assert.IsTrue(stats.IsMaxLevel.Value);
        Assert.AreEqual(LevelUpResult.MaxLevel, stats.TryLevelUp());
        int atMax = stats.Exp.Value;

        stats.AddExp(1000);
        Assert.AreEqual(atMax, stats.Exp.Value);
    }

    // 극단값: 필요 경험치가 0인 데이터도 TryLevelUp이 끝난다(최대 레벨에서 멈춤).
    [Test]
    public void ZeroRequiredExp_LevelUpStillTerminatesAtMaxLevel()
    {
        var zero = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        try
        {
            zero.ReplaceRows(new[]
            {
                MakeLevel(1, requiredExp: 0, baseMaxHp: 50, baseAttackDamage: 10),
                MakeLevel(2, requiredExp: 0, baseMaxHp: 70, baseAttackDamage: 14),
                MakeLevel(3, requiredExp: 0, baseMaxHp: 90, baseAttackDamage: 18),
            });
            var s = new PlayerStats();
            s.Initialize(zero, upgrades, balance);

            Assert.IsTrue(s.CanLevelUp.Value);
            Assert.AreEqual(LevelUpResult.Success, s.TryLevelUp());
            Assert.AreEqual(3, s.Level.Value);
            Assert.IsFalse(s.CanLevelUp.Value);
        }
        finally
        {
            Object.DestroyImmediate(zero);
        }
    }

    // ── 상태의 모양 ──

    [Test]
    public void State_GivesCurrentValueOnSubscribe_AndIgnoresSameValue()
    {
        var all = new List<int>();
        stats.Level.Subscribe(all.Add);
        CollectionAssert.AreEqual(new[] { 1 }, all, "구독하는 순간 지금 값");

        stats.LoadSave(new PlayerStatsSaveData()); // 같은 레벨(1)
        CollectionAssert.AreEqual(new[] { 1 }, all, "같은 값은 알리지 않는다");
    }

    // ── 업그레이드 ──

    [Test]
    public void Upgrade_IncreasesAttackDamage_UpdatesLevelState_AndRaisesUpgradedOnce()
    {
        GameNumber before = stats.CombatStats.Value.AttackDamage;
        List<UpgradeStatType> upgraded = Record(stats.Upgraded);

        stats.Upgrade(UpgradeStatType.Attack);

        Assert.AreEqual(before + GameNumber.FromDouble(upgrades.Get(UpgradeStatType.Attack).AmountPerLevel), stats.CombatStats.Value.AttackDamage);
        Assert.AreEqual(1, stats.UpgradeLevel(UpgradeStatType.Attack).Value);
        Assert.AreEqual(0, stats.UpgradeLevel(UpgradeStatType.Hp).Value);
        CollectionAssert.AreEqual(new[] { UpgradeStatType.Attack }, upgraded);
    }

    [Test]
    public void GetNextUpgradeCost_MatchesTableFormula_AndRisesAfterPurchase()
    {
        GameNumber firstCost = stats.GetNextUpgradeCost(UpgradeStatType.Hp);
        Assert.AreEqual(upgrades.Get(UpgradeStatType.Hp).CostAt(0), firstCost);

        stats.Upgrade(UpgradeStatType.Hp);

        GameNumber secondCost = stats.GetNextUpgradeCost(UpgradeStatType.Hp);
        Assert.AreEqual(upgrades.Get(UpgradeStatType.Hp).CostAt(1), secondCost);
        Assert.Greater(secondCost, firstCost);
    }

    [Test]
    public void IsUpgradeMaxed_BlocksFurtherUpgrades_WhenCapReached()
    {
        TestTables.SetMaxLevel(upgrades, 2);

        stats.Upgrade(UpgradeStatType.AttackSpeed);
        stats.Upgrade(UpgradeStatType.AttackSpeed);
        Assert.IsTrue(stats.IsUpgradeMaxed(UpgradeStatType.AttackSpeed));

        List<UpgradeStatType> upgraded = Record(stats.Upgraded);
        float before = stats.CombatStats.Value.AttackInterval;
        stats.Upgrade(UpgradeStatType.AttackSpeed); // 캡 도달 후 호출 - 무시되어야 함

        Assert.AreEqual(before, stats.CombatStats.Value.AttackInterval);
        Assert.AreEqual(2, stats.UpgradeLevel(UpgradeStatType.AttackSpeed).Value);
        Assert.IsEmpty(upgraded, "무시된 명령은 저장 계기를 내지 않는다");
    }

    // ── 업그레이드 미리보기(캐릭터 탭의 "현재 → 다음") ──
    // 미리보기와 실제 능력치는 같은 계산이다. 공식을 따로 쓰면(예전 IUpgradeStat.GetNextValue) 화면만 조용히 틀린다.

    [Test]
    public void PreviewUpgrade_EqualsStatsAfterUpgrade_ForEveryType_PastAttackIntervalFloor()
    {
        // 간격 1.0에서 0.05씩 줄면 18단계에서 하한(0.1)에 닿는다. 하한을 넘어서도 미리보기가 맞아야 한다.
        foreach (UpgradeStatType type in System.Enum.GetValues(typeof(UpgradeStatType)))
        {
            for (int i = 0; i < 25; i++)
            {
                PlayerCombatStats preview = stats.PreviewUpgrade(type);
                stats.Upgrade(type);
                Assert.AreEqual(preview, stats.CombatStats.Value, $"{type} {i}단계 → {i + 1}단계");
            }
        }

        Assert.AreEqual(0.1f, stats.CombatStats.Value.AttackInterval, "하한에 닿았다");
    }

    [Test]
    public void PreviewUpgrade_ChangesNothing()
    {
        PlayerCombatStats before = stats.CombatStats.Value;
        List<UpgradeStatType> upgraded = Record(stats.Upgraded);
        List<PlayerCombatStats> combatChanges = Record(stats.CombatStats);

        PlayerCombatStats preview = stats.PreviewUpgrade(UpgradeStatType.Hp);

        Assert.AreEqual(before.MaxHp + GameNumber.FromDouble(upgrades.Get(UpgradeStatType.Hp).AmountPerLevel), preview.MaxHp);
        Assert.AreEqual(before.AttackDamage, preview.AttackDamage, "다른 능력치는 그대로");
        Assert.AreEqual(before, stats.CombatStats.Value);
        Assert.AreEqual(0, stats.UpgradeLevel(UpgradeStatType.Hp).Value);
        Assert.AreEqual(0, stats.GetSaveData().hpUpgradeLevel);
        Assert.IsEmpty(upgraded);
        Assert.IsEmpty(combatChanges);
    }

    [Test]
    public void PreviewUpgrade_AtMaxIntLevel_DoesNotOverflow()
    {
        stats.LoadSave(new PlayerStatsSaveData { level = 1, hpUpgradeLevel = int.MaxValue });

        PlayerCombatStats now = stats.CombatStats.Value;
        PlayerCombatStats preview = stats.PreviewUpgrade(UpgradeStatType.Hp);

        Assert.Greater(preview.MaxHp, now.MaxHp, "한 단계 더하면 커진다(int로 세면 음수 단계가 된다)");
        Assert.AreEqual(GameNumber.FromDouble(50d + ((double)int.MaxValue + 1d) * upgrades.Get(UpgradeStatType.Hp).AmountPerLevel), preview.MaxHp);
    }

    // ── 스킬 장착 ──

    [Test]
    public void EquipSkill_RaisesEquipChangedOnce_UnchangedRaisesNothing()
    {
        stats.LoadSave(new PlayerStatsSaveData { learnedSkillIds = new List<int> { 1, 2 } });
        List<int> changed = Record(stats.SkillEquipChanged);

        Assert.AreEqual(SkillSlotResult.Success, stats.EquipSkill(1, 0));
        Assert.AreEqual(SkillSlotResult.Unchanged, stats.EquipSkill(1, 0));
        Assert.AreEqual(SkillSlotResult.NotLearned, stats.EquipSkill(9, 1));
        Assert.AreEqual(SkillSlotResult.Success, stats.UnequipSkill(0));

        CollectionAssert.AreEqual(new[] { 0, 0 }, changed);
        Assert.AreEqual(PlayerStatsSaveData.EmptySlot, stats.EquippedSlots.Value[0]);
    }
}
