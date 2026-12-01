using NUnit.Framework;

// 서버 소유 상태 형식(docs/SERVER_DESIGN.md 8-4, 8-8): 가짜 서버 DB와 응답의 상태가 같은 모양이고 입구는 ServerStateFormat 하나다.
// 버전은 필수이고 더 새 버전은 손상이 아니라 "더 새 형식"이다(모양보다 먼저 본다). 값은 정수로 정확히 오간다(long 끝까지).
[TestFixture]
public class ServerStateFormatTests
{
    private static ServerStateData Sample() => new ServerStateData
    {
        revision = 7,
        gems = long.MaxValue,
        equipment = new[] { new OwnedEquipmentData(1, 3), new OwnedEquipmentData(-5, long.MaxValue) },
        freeGemAmount = 300,
        freeGemReadyAt = 1_800_000_000_123L,
    };

    [Test]
    public void RoundTrip_IsExact_ToTheLastLong_AndDoesNotTouchTheInput()
    {
        ServerStateData original = Sample();
        original.version = 99; // 넘긴 객체의 버전은 바꾸지 않고, 쓰는 사본에 현재 버전을 적는다

        Assert.IsTrue(ServerStateFormat.TrySerialize(original, prettyPrint: false, out string json, out string error), error);
        Assert.AreEqual(99, original.version);
        Assert.AreEqual(SaveReadStatus.Ok, ServerStateFormat.TryRead(json, out ServerStateData read, out error), error);

        Assert.AreEqual(ServerStateFormat.CurrentVersion, read.version);
        Assert.AreEqual(7, read.revision);
        Assert.AreEqual(long.MaxValue, read.gems);
        Assert.AreEqual(2, read.equipment.Length);
        Assert.AreEqual(-5, read.equipment[1].id);
        Assert.AreEqual(long.MaxValue, read.equipment[1].count);
        Assert.AreEqual(1_800_000_000_123L, read.freeGemReadyAt);
    }

    [TestCase("{\"revision\":0,\"gems\":0,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "버전 없음")]
    [TestCase("{\"version\":\"1\",\"revision\":0,\"gems\":0,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "버전이 문자열")]
    [TestCase("{\"version\":0,\"revision\":0,\"gems\":0,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "버전 0")]
    [TestCase("{\"version\":1,\"gems\":0,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "리비전 없음")]
    [TestCase("{\"version\":1,\"revision\":0,\"gems\":1.5,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "보석이 소수")]
    [TestCase("{\"version\":1,\"revision\":0,\"gems\":-1,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "보석 음수")]
    [TestCase("{\"version\":1,\"revision\":0,\"gems\":9223372036854775808,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "보석이 long을 넘음")]
    [TestCase("{\"version\":1,\"revision\":0,\"gems\":0,\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "장비 없음")]
    [TestCase("{\"version\":1,\"revision\":0,\"gems\":0,\"equipment\":[{\"id\":1,\"count\":0}],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "개수 0")]
    [TestCase("{\"version\":1,\"revision\":0,\"gems\":0,\"equipment\":[{\"id\":1}],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "개수 없음")]
    [TestCase("{\"version\":1,\"revision\":0,\"gems\":0,\"equipment\":[{\"id\":1,\"count\":1},{\"id\":1,\"count\":2}],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "같은 장비 두 번")]
    [TestCase("{\"version\":1,\"version\":1,\"revision\":0,\"gems\":0,\"equipment\":[],\"freeGemAmount\":0,\"freeGemReadyAt\":0}", TestName = "같은 키 두 번")]
    [TestCase("not json", TestName = "JSON 아님")]
    [TestCase("", TestName = "빈 내용")]
    public void Corrupt(string json)
    {
        Assert.AreEqual(SaveReadStatus.Corrupt, ServerStateFormat.TryRead(json, out ServerStateData data, out string error));
        Assert.IsNull(data);
        Assert.IsNotNull(error);
    }

    // 더 새 형식은 키가 달라도(모양 검사 전에) "더 새 형식"이다.
    [Test]
    public void NewerVersion_IsTooNew_EvenWithAnUnknownShape()
    {
        Assert.AreEqual(SaveReadStatus.TooNew, ServerStateFormat.TryRead("{\"version\":2,\"wallet\":{\"gems\":5}}", out ServerStateData data, out string error));
        Assert.IsNull(data);
        StringAssert.Contains("더 새로운 형식", error);
    }

    [Test]
    public void Serialize_RefusesInvalidValues()
    {
        ServerStateData bad = Sample();
        bad.equipment = new[] { new OwnedEquipmentData(1, 1), new OwnedEquipmentData(1, 1) };
        Assert.IsFalse(ServerStateFormat.TrySerialize(bad, false, out string json, out string error));
        Assert.IsNull(json);
        StringAssert.Contains("두 번", error);

        Assert.IsFalse(ServerStateFormat.TrySerialize(null, false, out _, out _));
    }

    [Test]
    public void Clone_IsDeep()
    {
        ServerStateData original = Sample();
        ServerStateData copy = original.Clone();
        copy.equipment[0].count = 999;
        copy.gems = 1;
        Assert.AreEqual(3, original.equipment[0].count);
        Assert.AreEqual(long.MaxValue, original.gems);
    }
}
