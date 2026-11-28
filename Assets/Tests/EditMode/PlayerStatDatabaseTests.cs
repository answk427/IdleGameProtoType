using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 레벨 표(docs/TODO.md "데이터"): 최대 레벨 = 행 수라서 레벨은 1부터 빠짐없이 차례로 있어야 한다. 데이터 검사가 막고,
// 그래도 빠진 레벨을 조회하면 가까운 행을 쓰되 숨기지 않고 알린다. 최대 레벨보다 높은 레벨(데이터가 줄었는데 세이브는 그대로)은 마지막 행이다.
[TestFixture]
public class PlayerStatDatabaseTests
{
    private readonly List<PlayerStatDatabase> tables = new List<PlayerStatDatabase>();

    [TearDown]
    public void TearDown()
    {
        foreach (PlayerStatDatabase t in tables) Object.DestroyImmediate(t);
        tables.Clear();
    }

    private static PlayerStatData Level(int level, int requiredExp = 100, int hp = 50, int attack = 10, float interval = 1f) =>
        JsonConvert.DeserializeObject<PlayerStatData>(string.Format(CultureInfo.InvariantCulture,
            "{{\"level\":{0},\"requiredExp\":{1},\"baseMaxHp\":{2},\"baseAttackDamage\":{3},\"baseAttackInterval\":{4}}}",
            level, requiredExp, hp, attack, interval));

    private PlayerStatDatabase Table(params PlayerStatData[] rows)
    {
        var table = ScriptableObject.CreateInstance<PlayerStatDatabase>();
        table.ReplaceRows(rows);
        tables.Add(table);
        return table;
    }

    [Test]
    public void ContiguousLevels_AreValid_AndMaxLevelIsTheRowCount()
    {
        PlayerStatDatabase table = Table(Level(1), Level(2, requiredExp: 0, attack: 0), Level(3));

        CollectionAssert.IsEmpty(PlayerStatDatabase.Validate(table), "요구 경험치 0, 공격력 0은 경계값이라 정상");
        Assert.AreEqual(3, table.MaxLevel);
    }

    [Test]
    public void GapStartAtZeroOrDuplicate_IsError()
    {
        StringAssert.Contains("빠짐없이", string.Join("\n", PlayerStatDatabase.Validate(Table(Level(1), Level(2), Level(4)))));
        StringAssert.Contains("빠짐없이", string.Join("\n", PlayerStatDatabase.Validate(Table(Level(0), Level(1)))));
        StringAssert.Contains("두 번", string.Join("\n", PlayerStatDatabase.Validate(Table(Level(1), Level(1)))));
        StringAssert.Contains("하나도 없습니다", string.Join("\n", PlayerStatDatabase.Validate(Table())));
    }

    [TestCase(-1, 50, 10, 1f, "requiredExp")]
    [TestCase(100, 0, 10, 1f, "baseMaxHp")]
    [TestCase(100, 50, -1, 1f, "baseAttackDamage")]
    [TestCase(100, 50, 10, 0f, "baseAttackInterval")]
    [TestCase(100, 50, 10, float.PositiveInfinity, "baseAttackInterval")]
    public void ValueOutOfRange_IsError(int requiredExp, int hp, int attack, float interval, string column)
    {
        List<string> errors = PlayerStatDatabase.Validate(Table(Level(1, requiredExp, hp, attack, interval)));

        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains(column, errors[0]);
    }

    [Test]
    public void MissingLevelInsideTheRange_UsesNearestRow_AndReportsOnce()
    {
        PlayerStatDatabase table = Table(Level(1, hp: 10), Level(2, hp: 20), Level(4, hp: 40));

        LogAssert.Expect(LogType.Error, new Regex("레벨 3의 행이 없어"));
        Assert.AreEqual(40, table.GetByLevel(3).BaseMaxHp, "행 순서의 세 번째(가까운 행)");
        Assert.AreEqual(40, table.GetByLevel(3).BaseMaxHp, "두 번째 조회는 다시 알리지 않는다");
    }

    [Test]
    public void LevelAboveMax_UsesTheLastRow_Silently()
    {
        PlayerStatDatabase table = Table(Level(1, hp: 10), Level(2, hp: 20));

        Assert.AreEqual(20, table.GetByLevel(99).BaseMaxHp);
        LogAssert.NoUnexpectedReceived();
    }
}
