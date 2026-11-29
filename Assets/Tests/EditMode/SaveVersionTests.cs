using NUnit.Framework;
using UnityEngine;

// 세이브 형식 버전(docs/SERVER_DESIGN.md 8-8, 8-11): 버전이 없는 옛 세이브는 v1로 그대로 읽히고, 더 새 형식은 손상이 아니라 거부,
// 이상한 버전 값은 손상이다. 쓸 때는 항상 현재 버전을 적고, 넘긴 객체는 바꾸지 않는다.
// v2(8-19): 서버 세이브 번호가 필수(0 이상의 정수), v1 → v2는 0. 진행도 비교(SameProgress)는 번호와 형식 번호를 보지 않는다.
[TestFixture]
public class SaveVersionTests
{
    // 버전 필드가 생기기 전의 실제 세이브와 같은 모양(JsonUtility가 쓴 그대로, 골드는 옛 형식의 정수). 값은 임의.
    internal const string PreVersionSave = @"{
    ""stats"": {
        ""level"": 7,
        ""currentExp"": 35,
        ""hpUpgradeLevel"": 3,
        ""attackUpgradeLevel"": 2,
        ""attackSpeedUpgradeLevel"": 1,
        ""learnedSkillIds"": [
            1,
            2
        ],
        ""equippedSkillSlotIds"": [
            1,
            2,
            -1,
            -1,
            -1
        ]
    },
    ""gold"": 12345,
    ""currentStageNumber"": 4
}";

    // 옛 세이브 앞에 버전 키를 넣는다.
    internal static string WithVersion(string versionJson) => "{\"saveVersion\":" + versionJson + "," + PreVersionSave.Substring(1);

    [Test]
    public void PreVersionSave_ReadsAsV1_WithSameValues()
    {
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(PreVersionSave, out PlayerSaveData data, out string error), error);

        Assert.AreEqual(PlayerSaveFormat.CurrentVersion, data.saveVersion, "v1로 읽고 지금 형식으로 바꾼다");
        Assert.AreEqual(0, data.serverSaveNumber, "v1 → v2: 서버와 맞춘 적 없음");
        Assert.AreEqual(7, data.stats.level);
        Assert.AreEqual(35, data.stats.currentExp);
        Assert.AreEqual(3, data.stats.hpUpgradeLevel);
        Assert.AreEqual(2, data.stats.attackUpgradeLevel);
        Assert.AreEqual(1, data.stats.attackSpeedUpgradeLevel);
        CollectionAssert.AreEqual(new[] { 1, 2 }, data.stats.learnedSkillIds);
        CollectionAssert.AreEqual(new[] { 1, 2, -1, -1, -1 }, data.stats.equippedSkillSlotIds);
        Assert.AreEqual(12345d, data.gold);
        Assert.AreEqual(4, data.currentStageNumber);
    }

    [Test]
    public void Version1_ReadsTheSameAsNoVersion()
    {
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(WithVersion("1"), out PlayerSaveData withVersion, out string error), error);
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(PreVersionSave, out PlayerSaveData withoutVersion, out error), error);

        Assert.AreEqual(JsonUtility.ToJson(withoutVersion), JsonUtility.ToJson(withVersion));
    }

    [TestCase("3")]
    [TestCase("2147483647")]
    public void NewerVersion_IsTooNew(string version)
    {
        Assert.AreEqual(SaveReadStatus.TooNew, PlayerSaveFormat.TryRead(WithVersion(version), out PlayerSaveData data, out string error));
        Assert.IsNull(data);
        StringAssert.Contains("더 새로운 버전", error);
    }

    // 버전을 모양보다 먼저 본다: 더 새 형식은 키가 달라도(이름이 바뀌었거나 빠졌어도) 손상이 아니라 "더 새 버전"이다.
    [Test]
    public void NewerVersion_WithUnknownShape_IsStillTooNew()
    {
        Assert.AreEqual(SaveReadStatus.TooNew, PlayerSaveFormat.TryRead("{\"saveVersion\":3,\"player\":{\"lv\":3}}", out _, out _));
    }

    [TestCase("0")]
    [TestCase("-1")]
    [TestCase("\"1\"")]
    [TestCase("1.5")]
    [TestCase("1.0")]
    [TestCase("null")]
    [TestCase("true")]
    [TestCase("{}")]
    [TestCase("2147483648")] // int를 넘는다
    public void BadVersionValue_IsCorrupt(string version)
    {
        Assert.AreEqual(SaveReadStatus.Corrupt, PlayerSaveFormat.TryRead(WithVersion(version), out PlayerSaveData data, out string error));
        Assert.IsNull(data);
        StringAssert.Contains("saveVersion", error);
    }

    // JObject는 마지막 값을, JsonUtility는 첫 값을 읽는다. 검사한 버전과 쓰는 버전이 달라질 수 있다.
    [Test]
    public void DuplicateVersionKey_IsCorrupt()
    {
        string json = "{\"saveVersion\":2," + WithVersion("1").Substring(1);

        Assert.AreEqual(SaveReadStatus.Corrupt, PlayerSaveFormat.TryRead(json, out _, out _));
    }

    [TestCase("")]
    [TestCase("[]")]
    [TestCase("null")]
    [TestCase("{\"stats\":{\"level\":1}")] // 잘린 JSON
    public void NotAJsonObject_IsCorrupt(string json)
    {
        Assert.AreEqual(SaveReadStatus.Corrupt, PlayerSaveFormat.TryRead(json, out PlayerSaveData data, out _));
        Assert.IsNull(data);
    }

    [Test]
    public void V1_WithoutRequiredKey_IsCorrupt()
    {
        string json = PreVersionSave.Replace("\"currentStageNumber\"", "\"stage\"");

        Assert.AreEqual(SaveReadStatus.Corrupt, PlayerSaveFormat.TryRead(json, out _, out string error));
        StringAssert.Contains("currentStageNumber", error);
    }

    [Test]
    public void Serialize_WritesCurrentVersion_AndDoesNotChangeTheInput()
    {
        var data = new PlayerSaveData { saveVersion = 0, gold = 1.5e9, currentStageNumber = 3 };
        data.stats.level = 9;

        Assert.IsTrue(PlayerSaveFormat.TrySerialize(data, prettyPrint: false, out string json, out string error), error);
        StringAssert.StartsWith("{\"saveVersion\":2,", json);
        Assert.AreEqual(0, data.saveVersion, "넘긴 객체는 바꾸지 않는다");

        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(json, out PlayerSaveData read, out error), error);
        data.saveVersion = PlayerSaveFormat.CurrentVersion;
        Assert.AreEqual(JsonUtility.ToJson(data), JsonUtility.ToJson(read));
    }

    // ── v2: 서버 세이브 번호(8-19) ──

    private static string V2(string number) => "{\"saveVersion\":2,\"serverSaveNumber\":" + number + "," + PreVersionSave.Substring(1);

    [Test]
    public void V2_KeepsTheServerSaveNumber_AndV1ReadsTheSameProgress()
    {
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(V2("7"), out PlayerSaveData v2, out string error), error);
        Assert.AreEqual(7, v2.serverSaveNumber);
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(PreVersionSave, out PlayerSaveData v1, out error), error);
        Assert.IsTrue(PlayerSaveFormat.SameProgress(v1, v2), "번호만 다르고 진행도는 같다");

        Assert.IsTrue(PlayerSaveFormat.TrySerialize(v2, prettyPrint: false, out string json, out error), error);
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(json, out PlayerSaveData again, out error), error);
        Assert.AreEqual(7, again.serverSaveNumber, "왕복해도 남는다");
    }

    [TestCase(null)]       // 키 없음: v2부터 필수
    [TestCase("-1")]
    [TestCase("1.5")]
    [TestCase("\"3\"")]
    [TestCase("null")]
    public void V2_WithoutAUsableServerSaveNumber_IsCorrupt(string number)
    {
        string json = number == null ? "{\"saveVersion\":2," + PreVersionSave.Substring(1) : V2(number);
        Assert.AreEqual(SaveReadStatus.Corrupt, PlayerSaveFormat.TryRead(json, out _, out string error), json);
        StringAssert.Contains("serverSaveNumber", error);
    }

    [Test]
    public void SameProgress_IgnoresTheNumbers_ButNotTheProgress()
    {
        var a = new PlayerSaveData { gold = 10, serverSaveNumber = 3 };
        var b = new PlayerSaveData { gold = 10, serverSaveNumber = 9, saveVersion = 1 };
        Assert.IsTrue(PlayerSaveFormat.SameProgress(a, b));

        b.gold = 11;
        Assert.IsFalse(PlayerSaveFormat.SameProgress(a, b));
        b.gold = 10;
        b.stats.equippedSkillSlotIds[2] = 1;
        Assert.IsFalse(PlayerSaveFormat.SameProgress(a, b), "스탯도 본다");
        Assert.IsFalse(PlayerSaveFormat.SameProgress(a, null));
    }

    // 처음 상태 = 세이브가 없을 때 시작한 게임의 진행도(저장소가 "잃는 진행도가 없다"를 이것으로 본다).
    [Test]
    public void IsInitial_IsTheProgressOfAGameStartedWithoutASave()
    {
        Assert.IsTrue(PlayerSaveFormat.IsInitial(new PlayerSaveData { serverSaveNumber = 5 }));
        var run = new HeadlessGame(new PlayerSaveData(), challengeBosses: false, record: false);
        try
        {
            Assert.IsTrue(PlayerSaveFormat.IsInitial(run.Game.CreateSaveData()), "새 게임의 진행도는 처음 상태");
            run.RunUntil(60d, _ => 1d / 60d);
            Assert.Greater(run.Kills, 0);
            Assert.IsFalse(PlayerSaveFormat.IsInitial(run.Game.CreateSaveData()), "조금이라도 벌면 처음 상태가 아니다");
        }
        finally
        {
            run.Game.Dispose();
        }
    }

    // 읽기가 거부할 값은 쓰지 않는다(그런 파일은 다음 실행에서 막힌다).
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(-1d)]
    public void Serialize_RefusesWhatTheReaderWouldRefuse(double gold)
    {
        var data = new PlayerSaveData { gold = gold };

        Assert.IsFalse(PlayerSaveFormat.TrySerialize(data, prettyPrint: true, out string json, out string error));
        Assert.IsNull(json);
        Assert.IsFalse(string.IsNullOrEmpty(error));
    }

    [Test]
    public void Serialize_Null_IsRefused()
    {
        Assert.IsFalse(PlayerSaveFormat.TrySerialize(null, prettyPrint: true, out string json, out _));
        Assert.IsNull(json);
    }
}
