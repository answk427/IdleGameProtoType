using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

// 서버 규칙 표(엑셀 ServerRuleDatabase, 서버 전용 설정 행 하나, docs/CONFIG_DESIGN.md). 예전에는 가짜 서버 설정 에셋의 값이었다.
// 지금 값이 아니라 경계(0, 간격의 상한, 음수, 넘침)와 "설정 행 하나"를 본다.
[TestFixture]
public class ServerRuleDatabaseTests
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

    [Test]
    public void Validate_PassesForOneUsableSettingsRow_IncludingTheBounds()
    {
        CollectionAssert.IsEmpty(ServerRuleDatabase.Validate(Track(TestTables.ServerRules())));
        CollectionAssert.IsEmpty(ServerRuleDatabase.Validate(Track(TestTables.ServerRules(0, 0, 0))), "0: 처음 지급 없음, 무료 보석 없음, 간격 없음");
        CollectionAssert.IsEmpty(ServerRuleDatabase.Validate(Track(TestTables.ServerRules(
            long.MaxValue, long.MaxValue, ServerRuleDatabase.MaxFreeGemIntervalSeconds))), "상한");

        ServerRuleDatabase check = Track(ScriptableObject.CreateInstance<ServerRuleDatabase>());
        check.ReplaceRows(new[] { TestTables.ServerRuleRow(maxKillsPerSecond: float.Epsilon, uploadSlackSeconds: 0f) });
        CollectionAssert.IsEmpty(ServerRuleDatabase.Validate(check), "진행도 검사: 아주 작은 양의 상한, 여유 0");
        check.ReplaceRows(new[] { TestTables.ServerRuleRow(maxKillsPerSecond: float.MaxValue, uploadSlackSeconds: float.MaxValue) });
        CollectionAssert.IsEmpty(ServerRuleDatabase.Validate(check), "진행도 검사: 유한한 가장 큰 값");
    }

    [Test]
    public void Validate_RequiresExactlyTheOneSettingsRow()
    {
        var table = Track(ScriptableObject.CreateInstance<ServerRuleDatabase>());
        Assert.IsNotEmpty(ServerRuleDatabase.Validate(table), "행 없음");

        table.ReplaceRows(new[] { TestTables.ServerRuleRow(id: 2) });
        Assert.IsNull(table.Settings);
        Assert.IsNotEmpty(ServerRuleDatabase.Validate(table), "id가 1이 아닌 행");

        table.ReplaceRows(new[] { TestTables.ServerRuleRow(), TestTables.ServerRuleRow(id: 2) });
        List<string> errors = ServerRuleDatabase.Validate(table);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("설정 행 하나", errors[0]);

        Assert.IsNotEmpty(ServerRuleDatabase.Validate(null));
    }

    [TestCase("initialGems", -1L)]
    [TestCase("freeGemAmount", -1L)]
    [TestCase("freeGemIntervalSeconds", -1L)]
    [TestCase("freeGemIntervalSeconds", ServerRuleDatabase.MaxFreeGemIntervalSeconds + 1)]
    [TestCase("freeGemIntervalSeconds", long.MaxValue)]
    public void Validate_RejectsUnusableValue(string field, long value)
    {
        ServerRuleDatabase table = Track(TestTables.ServerRules());
        typeof(ServerRuleData).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(table.Settings, value);

        List<string> errors = ServerRuleDatabase.Validate(table);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains(field, errors[0]);
    }

    // 진행도 검사(docs/SERVER_DESIGN.md 8-18)의 값: 초당 처치 상한은 0보다 큰 유한한 수, 올리기 여유는 0 이상의 유한한 수.
    // 0이 틀린 값(상한 0 = 모든 증가를 거절)을 검사가 막는다(직렬화 함정으로 0이 되면 여기서 걸린다).
    [TestCase("maxKillsPerSecond", 0f)]
    [TestCase("maxKillsPerSecond", -1f)]
    [TestCase("maxKillsPerSecond", float.NaN)]
    [TestCase("maxKillsPerSecond", float.PositiveInfinity)]
    [TestCase("uploadSlackSeconds", -1f)]
    [TestCase("uploadSlackSeconds", float.NaN)]
    [TestCase("uploadSlackSeconds", float.PositiveInfinity)]
    public void Validate_RejectsUnusableProgressCheckValue(string field, float value)
    {
        ServerRuleDatabase table = Track(TestTables.ServerRules());
        typeof(ServerRuleData).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(table.Settings, value);

        List<string> errors = ServerRuleDatabase.Validate(table);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains(field, errors[0]);
    }

    [Test]
    public void ProgressCheckRules_FromTheRow_AndRefusesWhatTheCheckRefuses()
    {
        ProgressCheckRules rules = ProgressCheckRules.From(TestTables.ServerRuleRow(maxKillsPerSecond: 12.5f, uploadSlackSeconds: 45f));
        Assert.AreEqual(12.5d, rules.MaxKillsPerSecond);
        Assert.AreEqual(45d, rules.SlackSeconds);

        Assert.Throws<System.ArgumentOutOfRangeException>(() => new ProgressCheckRules(0d, 30d));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new ProgressCheckRules(double.NaN, 30d));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new ProgressCheckRules(double.PositiveInfinity, 30d));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new ProgressCheckRules(10d, -1d));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new ProgressCheckRules(10d, double.NaN));
        Assert.DoesNotThrow(() => new ProgressCheckRules(10d, 0d));
    }

    // 서버는 간격을 밀리초로 센다. 표의 초 → 밀리초가 넘치지 않는다(검사를 지나지 못한 값이 들어와도 long 끝에서 멈춘다).
    [Test]
    public void FakeServerRules_FromTheRow_CountsMilliseconds_WithoutOverflow()
    {
        FakeServerRules rules = FakeServerRules.From(TestTables.ServerRuleRow(3000, 300, 3600));
        Assert.AreEqual(3000, rules.InitialGems);
        Assert.AreEqual(300, rules.FreeGemAmount);
        Assert.AreEqual(3_600_000, rules.FreeGemIntervalMilliseconds);

        Assert.AreEqual(ServerRuleDatabase.MaxFreeGemIntervalSeconds * 1000L,
            FakeServerRules.From(TestTables.ServerRuleRow(freeGemIntervalSeconds: ServerRuleDatabase.MaxFreeGemIntervalSeconds)).FreeGemIntervalMilliseconds);
        Assert.AreEqual(long.MaxValue, FakeServerRules.From(TestTables.ServerRuleRow(freeGemIntervalSeconds: long.MaxValue)).FreeGemIntervalMilliseconds);
    }
}
