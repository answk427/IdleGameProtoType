using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

// 프로토콜(docs/SERVER_DESIGN.md 8-5, 8-22): 봉투 + 명령별 내용.
// - 명령 정의(ServerApi)는 종류마다 하나다. 클라이언트와 서버가 같은 정의로 내용을 쓰고 읽는다.
// - 같은 요청 ID의 "같은 내용인가"는 종류와 내용 전체를 본다(명령의 칸을 더해도 비교를 고칠 것이 없다).
// - 내용이 없는 명령은 빈 글이고, 내용이 없는 응답을 읽으면 기본값이다(내용을 싣지 않는 거절).
[TestFixture]
public class ServerProtocolTests
{
    [Test]
    public void EveryRequestKind_HasExactlyOneDefinition()
    {
        var kinds = new List<ServerRequestKind>();
        foreach (FieldInfo field in typeof(ServerApi).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            object definition = field.GetValue(null);
            Assert.IsNotNull(definition, field.Name);
            Assert.IsTrue(field.IsInitOnly, $"{field.Name}: 정의는 바뀌지 않는다(readonly)");
            PropertyInfo kind = definition.GetType().GetProperty("Kind");
            Assert.IsNotNull(kind, $"{field.Name}은(는) 명령 정의가 아니다");
            kinds.Add((ServerRequestKind)kind.GetValue(definition));
            Assert.AreEqual(kinds.Last().ToString(), field.Name, "정의의 이름 = 종류의 이름");
        }

        var all = (ServerRequestKind[])Enum.GetValues(typeof(ServerRequestKind));
        CollectionAssert.AreEquivalent(all, kinds, "종류마다 정의가 하나씩 있다(명령을 더하면 정의도 더한다)");
    }

    [Test]
    public void Bodies_RoundTrip_ThroughTheEnvelope()
    {
        ServerRequest gacha = ServerApi.Gacha.NewRequest("g", new GachaRequestBody { productId = 7 });
        Assert.AreEqual(ServerRequestKind.Gacha, gacha.kind);
        Assert.AreEqual(7, ServerApi.Gacha.RequestOf(ServerMessage.Copy(gacha)).productId, "경계(JSON)를 지나도 같다");

        ServerRequest upload = ServerApi.UploadSave.NewRequest("u", new UploadSaveRequestBody { saveJson = "{\"a\":1}", baseSaveNumber = 5 });
        UploadSaveRequestBody uploaded = ServerApi.UploadSave.RequestOf(ServerMessage.Copy(upload));
        Assert.AreEqual("{\"a\":1}", uploaded.saveJson, "세이브 JSON은 글 그대로 실린다");
        Assert.AreEqual(5, uploaded.baseSaveNumber);

        var response = new ServerResponse { requestId = "g", accepted = true };
        ServerApi.Gacha.SetResponse(response, new GachaResponseBody { pulls = new[] { new GachaPullData(3, true), new GachaPullData(3, false) } });
        GachaPullData[] pulls = ServerApi.Gacha.ResponseOf(ServerMessage.Copy(response)).pulls;
        Assert.AreEqual(2, pulls.Length);
        Assert.IsTrue(pulls[0].isNew && !pulls[1].isNew);
        Assert.AreEqual(3, pulls[1].equipmentId);

        ServerApi.UploadSave.SetResponse(response, new AccountSaveBody { saveNumber = 9, serverSaveJson = "{}", serverSavedAt = 123 });
        AccountSaveBody save = ServerApi.UploadSave.ResponseOf(ServerMessage.Copy(response));
        Assert.AreEqual(9, save.saveNumber);
        Assert.AreEqual("{}", save.serverSaveJson);
        Assert.AreEqual(123, save.serverSavedAt);
    }

    [Test]
    public void CommandsWithoutContent_SendAnEmptyBody_AndAnEmptyBodyReadsAsDefaults()
    {
        Assert.AreEqual("", ServerApi.StateQuery.NewRequest("q").body);
        Assert.AreEqual("", ServerApi.ClaimFreeGems.NewRequest("f").body);
        Assert.AreEqual("", ServerApi.LoadAccount.NewRequest("l").body);
        Assert.AreEqual("", ServerApi.Gacha.NewRequest("g").body, "내용을 주지 않으면 빈 글");
        Assert.AreEqual(0, ServerApi.Gacha.RequestOf(ServerApi.Gacha.NewRequest("g")).productId);

        // 내용을 싣지 않은 응답(판정으로 거절 등)을 읽으면 기본값이다.
        var rejected = new ServerResponse { requestId = "u", accepted = false, reason = ServerRejectReason.InvalidSave };
        AccountSaveBody save = ServerApi.UploadSave.ResponseOf(rejected);
        Assert.AreEqual(0, save.saveNumber);
        Assert.AreEqual("", save.serverSaveJson);
        Assert.AreEqual(0, ServerApi.Gacha.ResponseOf(rejected).pulls.Length);
        Assert.AreEqual(0, ServerApi.ClaimFreeGems.ResponseOf(rejected).gemsReceived);
    }

    [Test]
    public void ReadingARequestWithAnotherCommandsDefinition_IsACodeError()
    {
        ServerRequest gacha = ServerApi.Gacha.NewRequest("g", new GachaRequestBody { productId = 1 });
        Assert.Throws<ArgumentException>(() => ServerApi.UploadSave.RequestOf(gacha));
        Assert.Throws<ArgumentNullException>(() => ServerApi.Gacha.RequestOf(null));
        Assert.Throws<ArgumentNullException>(() => ServerApi.Gacha.ResponseOf(null));
    }

    // 같은 요청 ID에 다른 내용이면 RequestMismatch다. 비교는 종류와 내용 전체다: 어느 칸이 달라도 잡힌다.
    [Test]
    public void SameContent_ComparesKindAndTheWholeBody()
    {
        ServerRequest a = TestRequests.Upload("x", "{\"gold\":1}", 3);
        Assert.IsTrue(a.SameContentAs(TestRequests.Upload("다른 ID", "{\"gold\":1}", 3)), "요청 ID는 내용이 아니다");
        Assert.IsTrue(a.SameContentAs(ServerMessage.Copy(a)));
        Assert.IsFalse(a.SameContentAs(TestRequests.Upload("x", "{\"gold\":2}", 3)), "세이브가 다르다");
        Assert.IsFalse(a.SameContentAs(TestRequests.Upload("x", "{\"gold\":1}", 4)), "기준 번호가 다르다");
        Assert.IsFalse(a.SameContentAs(null));

        Assert.IsFalse(TestRequests.Query("x").SameContentAs(TestRequests.FreeGems("x")), "종류가 다르다(내용은 둘 다 없다)");
        Assert.IsFalse(TestRequests.Gacha("x", 1).SameContentAs(TestRequests.Gacha("x", 2)));

        // 서버가 실제로 그렇게 판정한다(세이브 올리기의 기준 번호만 다른 재전송).
        using (var kit = new TestServer())
        {
            FakeGameServer server = kit.NewServer();
            string json = Json(new PlayerSaveData());
            ServerResponse first = kit.Call(server, TestRequests.Upload("same", json, 0)).response;
            Assert.IsTrue(first.accepted);
            ServerResponse other = kit.Call(server, TestRequests.Upload("same", json, 1)).response;
            Assert.IsFalse(other.accepted);
            Assert.AreEqual(ServerRejectReason.RequestMismatch, other.reason);
            Assert.AreEqual(1, server.SavedNumber, "다시 처리하지 않았다");
        }
    }

    private static string Json(PlayerSaveData save)
    {
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(save, prettyPrint: false, out string json, out string error), error);
        return json;
    }
}
