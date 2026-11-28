using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

// 밸런스 설정 표(엑셀 BalanceDatabase, 설정 행 하나, 구조 점검 A6). 예전 설정 에셋(BalanceConfig)을 대신한다.
// 예전에는 흐름 대기 시간만 검사했고 성장 배율은 검사도 튜닝도 받지 않았다. 공격 간격 하한은 코드(0.1)에 박혀 있었다.
[TestFixture]
public class BalanceDatabaseTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    private T Track<T>(T o) where T : Object
    {
        created.Add(o);
        return o;
    }

    // ── 데이터 검사 ──

    [Test]
    public void Validate_PassesForOneUsableSettingsRow_IncludingZeroWaits()
    {
        CollectionAssert.IsEmpty(BalanceDatabase.Validate(Track(TestTables.Balance())));
        CollectionAssert.IsEmpty(BalanceDatabase.Validate(Track(TestTables.Balance(
            minAttackInterval: float.Epsilon, hpGrowth: float.Epsilon, damageGrowth: 1f, goldGrowth: float.MaxValue,
            encounterClearDelay: 0, bossIntroDelay: 0, transitionDuration: double.MaxValue))), "경계값");
    }

    [Test]
    public void Validate_RequiresExactlyTheOneSettingsRow()
    {
        var table = Track(ScriptableObject.CreateInstance<BalanceDatabase>());
        Assert.IsNotEmpty(BalanceDatabase.Validate(table), "행 없음");

        table.ReplaceRows(new[] { TestTables.BalanceRow(id: 2) });
        Assert.IsNull(table.Settings);
        Assert.IsNotEmpty(BalanceDatabase.Validate(table), "id가 1이 아닌 행");

        table.ReplaceRows(new[] { TestTables.BalanceRow(), TestTables.BalanceRow(id: 2) });
        List<string> errors = BalanceDatabase.Validate(table);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("설정 행 하나", errors[0]);

        Assert.IsNotEmpty(BalanceDatabase.Validate(null));
    }

    [TestCase("hpGrowthBase", 0f)]
    [TestCase("hpGrowthBase", -1.15f)]
    [TestCase("damageGrowthBase", float.NaN)]
    [TestCase("goldGrowthBase", float.PositiveInfinity)]
    [TestCase("minAttackInterval", 0f)]
    [TestCase("minAttackInterval", -0.1f)]
    [TestCase("minAttackInterval", float.NaN)]
    [TestCase("minAttackInterval", float.PositiveInfinity)]
    public void Validate_RejectsUnusableFloat(string field, float value) => AssertRejected(field, value);

    [TestCase("encounterClearDelay", -0.02)]
    [TestCase("bossIntroDelay", double.NaN)]
    [TestCase("transitionDuration", double.PositiveInfinity)]
    public void Validate_RejectsUnusableWait(string field, double value) => AssertRejected(field, value);

    private void AssertRejected(string field, object value)
    {
        BalanceDatabase table = Track(TestTables.Balance());
        SetField(table.Settings, field, value);

        List<string> errors = BalanceDatabase.Validate(table);

        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains(field, errors[0]);
    }

    // ── 공격 간격 하한(예전에는 코드의 0.1) ──

    private PlayerStats NewStats(BalanceDatabase balance, float attackSpeedPerLevel)
    {
        var levels = Track(ScriptableObject.CreateInstance<PlayerStatDatabase>());
        levels.ReplaceRows(new[] { JsonConvert.DeserializeObject<PlayerStatData>(
            "{\"level\":1,\"requiredExp\":100,\"baseMaxHp\":100,\"baseAttackDamage\":10,\"baseAttackInterval\":1.0}") });
        var stats = new PlayerStats();
        stats.Initialize(levels, Track(TestTables.Upgrades(attackSpeed: (attackSpeedPerLevel, 1, 1f))), balance);
        return stats;
    }

    [Test]
    public void AttackIntervalFloor_IsData_AndTuningItApplies()
    {
        BalanceDatabase balance = Track(TestTables.Balance(minAttackInterval: 0.3f));
        PlayerStats stats = NewStats(balance, 0.25f);
        for (int i = 0; i < 10; i++) stats.Upgrade(UpgradeStatType.AttackSpeed); // 1.0 − 10 × 0.25 = −1.5

        Assert.AreEqual(0.3f, stats.CombatStats.Value.AttackInterval, "하한에서 멈춘다");
        Assert.AreEqual(0.3f, stats.PreviewUpgrade(UpgradeStatType.AttackSpeed).AttackInterval, "미리보기도 같은 하한");

        // 튜닝 덮어쓰기와 같은 길: 행 값을 그 자리에서 바꾸고 다시 계산한다.
        SetField(balance.Settings, "minAttackInterval", 0.05f);
        stats.RecomputeFromData();
        Assert.AreEqual(0.05f, stats.CombatStats.Value.AttackInterval);
    }

    [Test]
    public void AttackIntervalFloor_IsTheOldConstant_ForTheDefaultValue()
    {
        // 예전 코드: Mathf.Max(0.1f, 간격 − 단계 × 감소량). 같은 값이면 비트 단위로 같아야 전투 기준선이 그대로다.
        PlayerStats stats = NewStats(Track(TestTables.Balance(minAttackInterval: 0.1f)), 0.02f);
        for (int level = 0; level <= 60; level++)
        {
            float old = Mathf.Max(0.1f, 1.0f - level * 0.02f);
            Assert.AreEqual(old, stats.CombatStats.Value.AttackInterval, $"{level}단계");
            stats.Upgrade(UpgradeStatType.AttackSpeed);
        }
    }

    private static void SetField(object row, string field, object value) =>
        row.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(row, value);
}
