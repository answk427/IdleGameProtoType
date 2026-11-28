using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// 업그레이드 표(엑셀 PlayerUpgradeDatabase, 구조 점검 A6). 예전 설정 에셋(PlayerUpgradeConfig)을 대신한다.
// - 비용은 옛 공식과 같다(같은 값이면 비트 단위로 같다): 기본 비용 × 배율^단계 반올림.
// - 최대 단계는 종류마다(0 = 제한 없음). 행이 없는 종류는 살 수 없고 효과가 0이다(데이터 검사가 먼저 막는다).
// - 튜닝 덮어쓰기는 행 값을 그 자리에서 바꾼다(DataTuning). 진행도는 행을 쓸 때마다 표에서 읽으므로 다시 계산하면 따라온다.
[TestFixture]
public class PlayerUpgradeDatabaseTests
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

    // ── 비용과 최대 단계 ──

    [Test]
    public void CostAt_IsTheOldConfigFormula_BitForBit()
    {
        int[] baseCosts = { 0, 1, 50, 80, int.MaxValue };
        float[] multipliers = { 0.5f, 1f, 1.15f, 1.18f, 2f, 10f };
        int[] levels = { 0, 1, 3, 29, 100, 1000, int.MaxValue };
        foreach (int baseCost in baseCosts)
        foreach (float multiplier in multipliers)
        foreach (int level in levels)
        {
            PlayerUpgradeData row = TestTables.UpgradeRow(UpgradeStatType.Hp, 1f, baseCost, multiplier);
            GameNumber old = GameNumber.Round(baseCost * Math.Pow(multiplier, level)); // 옛 PlayerUpgradeConfig.CalculateCost
            Assert.AreEqual(old, row.CostAt(level), $"{baseCost} × {multiplier}^{level}");
        }

        Assert.AreEqual((GameNumber)50, TestTables.UpgradeRow(UpgradeStatType.Hp, 20f, 50, 1.15f).CostAt(0), "0단계는 기본 비용");
    }

    [Test]
    public void CostAt_NeverDecreases_WhenMultiplierIsAtLeastOne()
    {
        foreach (float multiplier in new[] { 1f, 1.0001f, 1.15f, 3f })
        {
            PlayerUpgradeData row = TestTables.UpgradeRow(UpgradeStatType.Attack, 3f, 80, multiplier);
            GameNumber previous = row.CostAt(0);
            for (int level = 1; level <= 200; level++)
            {
                GameNumber cost = row.CostAt(level);
                Assert.GreaterOrEqual(cost, previous, $"배율 {multiplier}, {level}단계");
                previous = cost;
            }
        }
    }

    [Test]
    public void IsMaxedAt_ZeroMeansNoLimit()
    {
        Assert.IsFalse(TestTables.UpgradeRow(UpgradeStatType.Hp, 1f, 1, 1f, maxLevel: 0).IsMaxedAt(int.MaxValue));

        PlayerUpgradeData capped = TestTables.UpgradeRow(UpgradeStatType.Hp, 1f, 1, 1f, maxLevel: 3);
        Assert.IsFalse(capped.IsMaxedAt(2));
        Assert.IsTrue(capped.IsMaxedAt(3));
        Assert.IsTrue(capped.IsMaxedAt(int.MaxValue));
    }

    // ── 데이터 검사 ──

    [Test]
    public void Validate_PassesForEveryTypeWithUsableValues()
    {
        CollectionAssert.IsEmpty(PlayerUpgradeDatabase.Validate(Track(TestTables.Upgrades(maxLevel: 29))));
        CollectionAssert.IsEmpty(PlayerUpgradeDatabase.Validate(Track(TestTables.Upgrades(
            hp: (0f, 0, float.Epsilon), attack: (float.MaxValue, int.MaxValue, float.MaxValue), maxLevel: 0))), "경계값");
    }

    [Test]
    public void Validate_RequiresARowForEveryUpgradeType()
    {
        var table = Track(ScriptableObject.CreateInstance<PlayerUpgradeDatabase>());
        table.ReplaceRows(new[] { TestTables.UpgradeRow(UpgradeStatType.Hp, 20f, 50, 1.15f) });

        List<string> errors = PlayerUpgradeDatabase.Validate(table);

        Assert.AreEqual(2, errors.Count, string.Join("\n", errors));
        Assert.IsTrue(errors.Exists(e => e.Contains("Attack:")));
        Assert.IsTrue(errors.Exists(e => e.Contains("AttackSpeed:")));
        Assert.IsNotEmpty(PlayerUpgradeDatabase.Validate(null));
    }

    [TestCase(-1f, 50, 1.15f, 0, "amountPerLevel")]
    [TestCase(float.NaN, 50, 1.15f, 0, "amountPerLevel")]
    [TestCase(float.PositiveInfinity, 50, 1.15f, 0, "amountPerLevel")]
    [TestCase(20f, -1, 1.15f, 0, "baseCost")]
    [TestCase(20f, 50, 0f, 0, "costMultiplier")]
    [TestCase(20f, 50, -1.15f, 0, "costMultiplier")]
    [TestCase(20f, 50, float.NaN, 0, "costMultiplier")]
    [TestCase(20f, 50, float.PositiveInfinity, 0, "costMultiplier")]
    [TestCase(20f, 50, 1.15f, -1, "maxLevel")]
    public void Validate_RejectsUnusableValues(float amount, int baseCost, float multiplier, int maxLevel, string column)
    {
        PlayerUpgradeDatabase table = Track(TestTables.Upgrades());
        var rows = new List<PlayerUpgradeData>(table.Entries);
        rows[0] = TestTables.UpgradeRow(UpgradeStatType.Hp, amount, baseCost, multiplier, maxLevel);
        table.ReplaceRows(rows);

        List<string> errors = PlayerUpgradeDatabase.Validate(table);

        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains(column, errors[0]);
        StringAssert.Contains("Hp", errors[0]);
    }

    [Test]
    public void Validate_ReportsTheSameTypeTwice()
    {
        PlayerUpgradeDatabase table = Track(TestTables.Upgrades());
        var rows = new List<PlayerUpgradeData>(table.Entries) { TestTables.UpgradeRow(UpgradeStatType.Hp, 1f, 1, 1f) };
        table.ReplaceRows(rows);

        Assert.IsTrue(PlayerUpgradeDatabase.Validate(table).Exists(e => e.Contains("두 번")));
    }

    // ── 진행도가 표를 쓰는 길 ──

    private PlayerStats NewStats(PlayerUpgradeDatabase upgrades, BalanceDatabase balance)
    {
        var levels = Track(ScriptableObject.CreateInstance<PlayerStatDatabase>());
        levels.ReplaceRows(new[] { JsonConvert.DeserializeObject<PlayerStatData>(
            "{\"level\":1,\"requiredExp\":100,\"baseMaxHp\":100,\"baseAttackDamage\":10,\"baseAttackInterval\":1.0}") });
        var stats = new PlayerStats();
        stats.Initialize(levels, upgrades, balance);
        return stats;
    }

    [Test]
    public void MaxLevel_IsPerType()
    {
        PlayerUpgradeDatabase table = Track(TestTables.Upgrades(maxLevel: 0));
        var rows = new List<PlayerUpgradeData>(table.Entries);
        rows[(int)UpgradeStatType.Attack] = TestTables.UpgradeRow(UpgradeStatType.Attack, 3f, 80, 1.18f, maxLevel: 1);
        table.ReplaceRows(rows);
        PlayerStats stats = NewStats(table, Track(TestTables.Balance()));

        stats.Upgrade(UpgradeStatType.Attack);
        stats.Upgrade(UpgradeStatType.Attack);
        stats.Upgrade(UpgradeStatType.Hp);
        stats.Upgrade(UpgradeStatType.Hp);

        Assert.IsTrue(stats.IsUpgradeMaxed(UpgradeStatType.Attack));
        Assert.AreEqual(1, stats.UpgradeLevel(UpgradeStatType.Attack).Value);
        Assert.IsFalse(stats.IsUpgradeMaxed(UpgradeStatType.Hp), "다른 종류의 최대 단계와 무관하다");
        Assert.AreEqual(2, stats.UpgradeLevel(UpgradeStatType.Hp).Value);
    }

    [Test]
    public void MissingRow_CannotBeBought_HasNoEffect_AndIsReported()
    {
        var table = Track(ScriptableObject.CreateInstance<PlayerUpgradeDatabase>());
        table.ReplaceRows(new[]
        {
            TestTables.UpgradeRow(UpgradeStatType.Hp, 20f, 50, 1.15f),
            TestTables.UpgradeRow(UpgradeStatType.AttackSpeed, 0.02f, 80, 1.18f),
        });

        LogAssert.Expect(LogType.Error, new Regex("Attack의 행이 없어"));
        PlayerStats stats = NewStats(table, Track(TestTables.Balance()));
        GameNumber attack = stats.CombatStats.Value.AttackDamage;

        Assert.IsTrue(stats.IsUpgradeMaxed(UpgradeStatType.Attack), "살 수 없다");
        Assert.AreEqual(GameNumber.Zero, stats.GetNextUpgradeCost(UpgradeStatType.Attack));
        Assert.AreEqual(attack, stats.PreviewUpgrade(UpgradeStatType.Attack).AttackDamage, "효과가 없다");
        Assert.IsFalse(stats.IsUpgradeMaxed(UpgradeStatType.Hp), "다른 종류는 그대로");
    }

    // 튜닝 덮어쓰기(DataTuning)는 행의 필드를 그 자리에서 바꾸고 Game.RecomputeFromData를 부른다. 같은 길을 흉내 낸다.
    [Test]
    public void TuningARowInPlace_ChangesStatsCostAndCap_AfterRecompute()
    {
        PlayerUpgradeDatabase table = Track(TestTables.Upgrades(maxLevel: 0));
        PlayerStats stats = NewStats(table, Track(TestTables.Balance()));
        stats.Upgrade(UpgradeStatType.Hp);
        stats.Upgrade(UpgradeStatType.Hp);
        Assert.AreEqual((GameNumber)140, stats.CombatStats.Value.MaxHp, "100 + 2 × 20");

        PlayerUpgradeData hp = table.Get(UpgradeStatType.Hp);
        SetField(hp, "amountPerLevel", 50f);
        SetField(hp, "baseCost", 7);
        SetField(hp, "costMultiplier", 1f);
        SetField(hp, "maxLevel", 2);
        stats.RecomputeFromData();

        Assert.AreEqual((GameNumber)200, stats.CombatStats.Value.MaxHp, "100 + 2 × 50");
        Assert.AreEqual((GameNumber)7, stats.GetNextUpgradeCost(UpgradeStatType.Hp));
        Assert.IsTrue(stats.IsUpgradeMaxed(UpgradeStatType.Hp));
    }

    private static void SetField(object row, string field, object value) =>
        row.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(row, value);
}
