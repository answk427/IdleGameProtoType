using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

// 스테이지 표의 데이터 검사 가운데 "보스전은 반드시 끝난다"(D25, 2026-11-28): 제한 시간은 0보다 큰 유한한 값이어야 한다.
// 흐름(StageSpec)은 0을 "제한 없음"으로 받지만(EncounterDirectorTests), 데이터는 0을 거부한다.
[TestFixture]
public class StageDatabaseTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    private MonsterDatabase Monsters()
    {
        var table = ScriptableObject.CreateInstance<MonsterDatabase>();
        created.Add(table);
        table.ReplaceRows(new[]
        {
            new MonsterEntry { data = JsonConvert.DeserializeObject<MonsterData>("{\"id\":1001,\"monsterName\":\"m\",\"maxHp\":10,\"halfWidth\":0.4}") },
            new MonsterEntry { data = JsonConvert.DeserializeObject<MonsterData>("{\"id\":2001,\"monsterName\":\"b\",\"maxHp\":10,\"halfWidth\":0.4}") },
        });
        return table;
    }

    private StageDatabase Stage(double bossTimeLimit)
    {
        string limit = double.IsNaN(bossTimeLimit) || double.IsInfinity(bossTimeLimit)
            ? $"\"{bossTimeLimit.ToString(CultureInfo.InvariantCulture)}\""
            : bossTimeLimit.ToString("R", CultureInfo.InvariantCulture);
        var row = JsonConvert.DeserializeObject<StageData>(
            "{\"stageNumber\":1,\"normalMonsterId\":1001,\"bossMonsterId\":2001,\"monstersPerEncounter\":2,\"encountersToComplete\":1," +
            $"\"monsterSpacing\":1.5,\"spawnDistance\":6,\"bossTimeLimit\":{limit}}}");
        var table = ScriptableObject.CreateInstance<StageDatabase>();
        created.Add(table);
        table.ReplaceRows(new[] { new StageEntry { data = row } });
        return table;
    }

    [TestCase(30.0)]
    [TestCase(0.02)]
    [TestCase(1e9)]
    public void UsableBossTimeLimit_Passes(double seconds)
    {
        CollectionAssert.IsEmpty(StageDatabase.Validate(Stage(seconds), Monsters()));
    }

    [TestCase(0.0)]
    [TestCase(-1.0)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void NoBossTimeLimit_IsRefused_SoEveryBossFightEnds(double seconds)
    {
        List<string> errors = StageDatabase.Validate(Stage(seconds), Monsters());
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("bossTimeLimit", errors[0]);
    }
}
