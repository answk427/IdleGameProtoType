using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 서버 쪽 세이브 사본(docs/SERVER_DESIGN.md 8-17, S1a): 가짜 서버의 계정 세이브, 명령 서비스의 올리기 줄, 저장소 끝에서 끝까지.
// - 가짜 서버: 받으면 번호 +1과 파일, 앞의 세이브는 기록(최대 5개, 최근이 앞), 같은 ID는 한 번, 같은 ID에 다른 세이브는 RequestMismatch,
//   읽을 수 없는 세이브는 InvalidSave(판정이라 기록), 서버 소유 상태는 그대로, 계정 세이브 파일을 읽지 못하면 서버 전체가 고장(파일 그대로),
//   초기화는 두 파일을 백업하고 번호를 이어 센다, 쓰지 못하면 ServerError(기록하지 않음).
// - 명령 서비스: 올리기는 명령과 따로 하나까지, 결과를 모르고 끝나도 다시 시도할 명령으로 남지 않는다, 연결 상태를 바꾼다.
[TestFixture]
public class ServerSaveUploadTests
{
    private TestServer kit;

    [SetUp]
    public void SetUp() => kit = new TestServer();

    [TearDown]
    public void TearDown() => kit.Dispose();

    private static string Json(double gold, int level = 1)
    {
        var data = new PlayerSaveData { gold = gold };
        data.stats.level = level;
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(data, prettyPrint: false, out string json, out string error), error);
        return json;
    }

    // baseNumber: 그 세이브가 이어진 서버 세이브의 번호(8-19). 서버가 이미 보관한 세이브 위에 올릴 때는 그 번호여야 받는다.
    private static ServerRequest Upload(string id, string json, long baseNumber = 0) =>
        new ServerRequest(id, ServerRequestKind.UploadSave, saveJson: json, baseSaveNumber: baseNumber);

    private string SaveFilePath => Path.Combine(kit.Folder, FakeServerDatabase.SaveFileName);

    private ServerResponse Call(FakeGameServer server, ServerRequest request)
    {
        (ServerResponse response, bool failed) = kit.Call(server, request);
        Assert.IsFalse(failed);
        Assert.IsNotNull(response, $"{request}의 응답이 없다");
        return response;
    }

    // ── 가짜 서버 ──

    [Test]
    public void Upload_IsKept_NumberedFromOne_AndSurvivesARestart()
    {
        FakeGameServer server = kit.NewServer();
        Assert.IsFalse(server.CreateSaveSnapshot().hasSave, "처음에는 없다");
        Assert.IsFalse(File.Exists(SaveFilePath), "받기 전에는 파일을 만들지 않는다");

        ServerResponse response = Call(server, Upload("a", Json(10)));

        Assert.IsTrue(response.accepted);
        Assert.AreEqual(1, response.saveNumber);
        Assert.IsTrue(response.hasState, "다른 응답처럼 서버 소유 상태가 실린다");
        FakeServerSaveRecord record = server.CreateSaveSnapshot();
        Assert.AreEqual(Json(10), record.saveJson, "받은 JSON 그대로");
        Assert.AreEqual(TestServer.StartUtc, record.savedAt, "받은 서버 시각");

        FakeServerSaveRecord reloaded = kit.NewServer().CreateSaveSnapshot();
        Assert.AreEqual(1, reloaded.saveNumber, "다시 켜도 그대로(파일)");
        Assert.AreEqual(Json(10), reloaded.saveJson);
    }

    [Test]
    public void EachUpload_KeepsThePreviousInTheHistory_UpToFive_NewestFirst()
    {
        FakeGameServer server = kit.NewServer();
        for (int i = 1; i <= 8; i++)
        {
            kit.Advance(1);
            Assert.AreEqual(i, Call(server, Upload("u" + i, Json(i), baseNumber: i - 1)).saveNumber);
        }

        FakeServerSaveRecord record = server.CreateSaveSnapshot();
        Assert.AreEqual(8, record.saveNumber);
        Assert.AreEqual(Json(8), record.saveJson);
        CollectionAssert.AreEqual(new long[] { 7, 6, 5, 4, 3 }, record.history.Select(h => h.saveNumber), "최근 다섯, 최근이 앞");
        Assert.AreEqual(Json(7), record.history[0].saveJson);
        Assert.Less(record.history[4].savedAt, record.history[0].savedAt);
    }

    [Test]
    public void SameRequestId_IsKeptOnce()
    {
        FakeGameServer server = kit.NewServer();
        ServerResponse first = Call(server, Upload("a", Json(10)));
        ServerResponse again = Call(server, Upload("a", Json(10)));

        Assert.AreEqual(JsonUtility.ToJson(first), JsonUtility.ToJson(again), "처음 응답 그대로");
        Assert.AreEqual(1, server.CreateSaveSnapshot().saveNumber, "두 번 보관하지 않는다");
        Assert.AreEqual(0, server.CreateSaveSnapshot().history.Length);
    }

    [Test]
    public void SameRequestId_WithADifferentSave_IsRequestMismatch()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Upload("a", Json(10)));
        ServerResponse other = Call(server, Upload("a", Json(99)));

        Assert.IsFalse(other.accepted);
        Assert.AreEqual(ServerRejectReason.RequestMismatch, other.reason);
        Assert.AreEqual(Json(10), server.CreateSaveSnapshot().saveJson);
    }

    [TestCase("")]
    [TestCase("{")]
    [TestCase("{\"saveVersion\":99}")]
    [TestCase("{\"saveVersion\":1,\"stats\":{\"level\":0}}")]
    public void UnreadableSave_IsInvalidSave_Remembered_AndNotKept(string json)
    {
        FakeGameServer server = kit.NewServer();
        ServerResponse response = Call(server, Upload("bad", json));

        Assert.IsFalse(response.accepted);
        Assert.AreEqual(ServerRejectReason.InvalidSave, response.reason);
        Assert.IsTrue(response.hasState, "판정이라 상태가 실린다");
        Assert.IsFalse(server.CreateSaveSnapshot().hasSave);

        // 판정이라 기록한다: 같은 ID에 고친 세이브를 보내면 처음 답(내용이 다르면 RequestMismatch)이다.
        Assert.AreEqual(ServerRejectReason.RequestMismatch, Call(server, Upload("bad", Json(1))).reason);
    }

    [Test]
    public void Upload_DoesNotTouchTheServerOwnedState()
    {
        FakeGameServer server = kit.NewServer();
        int commits = 0;
        server.Committed.Subscribe(_ => commits++);
        string before = JsonUtility.ToJson(server.CreateSnapshot());

        Call(server, Upload("a", Json(10)));

        Assert.AreEqual(before, JsonUtility.ToJson(server.CreateSnapshot()), "리비전·보석·장비 그대로");
        Assert.AreEqual(0, commits, "서버 소유 상태의 확정이 아니다");
    }

    [TestCase("{")]
    [TestCase("")]
    [TestCase("{\"version\":3,\"saveNumber\":1,\"hasSave\":false,\"savedAt\":0,\"saveJson\":\"\",\"history\":[]}")]
    [TestCase("{\"version\":2,\"saveNumber\":1,\"hasSave\":false,\"savedAt\":0,\"saveJson\":\"\",\"history\":[]}")]
    [TestCase("{\"version\":1,\"saveNumber\":1}")]
    [TestCase("{\"version\":1,\"saveNumber\":1,\"hasSave\":true,\"savedAt\":0,\"saveJson\":\"not a save\",\"history\":[]}")]
    public void UnreadableSaveFile_BreaksTheWholeServer_AndLeavesTheFile(string contents)
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(SaveFilePath, contents);
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));

        FakeGameServer server = kit.NewServer();

        Assert.IsTrue(server.IsBroken);
        Assert.IsNull(server.CreateSaveSnapshot());
        Assert.AreEqual(ServerRejectReason.Unavailable, Call(server, new ServerRequest("q", ServerRequestKind.StateQuery)).reason);
        Assert.AreEqual(ServerRejectReason.Unavailable, Call(server, Upload("a", Json(1))).reason);
        Assert.AreEqual(contents, File.ReadAllText(SaveFilePath), "파일은 그대로");
    }

    [Test]
    public void OnlyTheSaveBackupLeft_IsBroken_NotAnEmptyRecord()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Upload("a", Json(1)));
        Call(server, Upload("b", Json(2), baseNumber: 1)); // .bak이 생긴다
        File.Delete(SaveFilePath);
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));

        Assert.IsTrue(kit.NewServer().IsBroken, "원본 없이 .bak만 있으면 새 기록으로 대신하지 않는다");
    }

    [Test]
    public void Reset_BacksUpBothFiles_ClearsTheSave_AndKeepsTheNumberGoing()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Upload("a", Json(1)));
        Call(server, Upload("b", Json(2), baseNumber: 1));
        string backup = Path.Combine(kit.Folder, "backups", "reset.json");

        Assert.IsTrue(server.TryResetAccount(backup, out string error), error);

        Assert.IsTrue(File.Exists(backup), "서버 소유 상태의 백업");
        string saveBackup = FakeServerDatabase.SaveBackupPathFor(backup);
        Assert.AreEqual(Path.Combine(kit.Folder, "backups", "reset.save.json"), saveBackup);
        Assert.AreEqual(FakeServerSaveFormat.TryRead(File.ReadAllText(saveBackup), out FakeServerSaveRecord backedUp, out _), SaveReadStatus.Ok);
        Assert.AreEqual(2, backedUp.saveNumber, "초기화 전의 계정 세이브");

        FakeServerSaveRecord cleared = server.CreateSaveSnapshot();
        Assert.IsFalse(cleared.hasSave);
        Assert.AreEqual(2, cleared.saveNumber, "번호는 이어 센다");
        Assert.AreEqual(0, cleared.history.Length);
        Assert.AreEqual(3, Call(server, Upload("c", Json(3))).saveNumber);
    }

    [Test]
    public void SavedNumber_FollowsTheKeptSave_WithoutACopy()
    {
        FakeGameServer server = kit.NewServer();
        Assert.AreEqual(0, server.SavedNumber, "없으면 0");
        Call(server, Upload("a", Json(1)));
        Call(server, Upload("b", Json(2), baseNumber: 1));
        Assert.AreEqual(2, server.SavedNumber);
        Assert.IsTrue(server.TryResetAccount(Path.Combine(kit.Folder, "backups", "r.json"), out string error), error);
        Assert.AreEqual(0, server.SavedNumber, "초기화하면 보관한 세이브가 없다(번호는 다음 세이브에 이어진다)");
    }

    // 초기화가 계정 세이브는 비웠는데 상태 파일을 쓰지 못하면: 초기화는 실패하고 서버 소유 상태는 그대로, 계정 세이브는 파일처럼 비어 있다.
    // (메모리가 옛 세이브를 쥔 채 남으면 다음 올리기가 그 옛 세이브를 기록에 넣어 파일에 다시 쓴다.)
    [Test]
    public void Reset_WhenTheStateCannotBeWritten_FailsButMemoryFollowsTheClearedSaveFile()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Upload("a", Json(1)));
        string gemsBefore = JsonUtility.ToJson(server.CreateSnapshot());
        File.Delete(kit.DatabasePath);
        Directory.CreateDirectory(kit.DatabasePath); // 상태 파일 자리에 폴더가 있어 쓰지 못한다

        Assert.IsFalse(server.TryResetAccount(Path.Combine(kit.Folder, "backups", "r.json"), out string error));
        StringAssert.Contains("서버 DB", error);

        Assert.AreEqual(gemsBefore, JsonUtility.ToJson(server.CreateSnapshot()), "서버 소유 상태는 바뀌지 않았다");
        Assert.AreEqual(SaveReadStatus.Ok, FakeServerSaveFormat.TryRead(File.ReadAllText(SaveFilePath), out FakeServerSaveRecord onDisk, out _));
        Assert.IsFalse(onDisk.hasSave, "계정 세이브 파일은 비었다");
        Assert.IsFalse(server.CreateSaveSnapshot().hasSave, "메모리도 파일과 같다");

        Directory.Delete(kit.DatabasePath);
        Assert.AreEqual(2, Call(server, Upload("b", Json(2))).saveNumber);
        Assert.AreEqual(0, server.CreateSaveSnapshot().history.Length, "비운 세이브가 기록으로 되살아나지 않는다");
    }

    [Test]
    public void Reset_RecoversABrokenSaveFile()
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(SaveFilePath, "{");
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));
        FakeGameServer server = kit.NewServer();

        Assert.IsTrue(server.TryResetAccount(Path.Combine(kit.Folder, "backups", "broken.json"), out string error), error);

        Assert.IsFalse(server.IsBroken);
        Assert.AreEqual("{", File.ReadAllText(Path.Combine(kit.Folder, "backups", "broken.save.json")), "고장 난 파일은 백업에 남는다");
        Assert.IsTrue(Call(server, Upload("a", Json(1))).accepted);
    }

    [Test]
    public void SaveWriteFailure_IsServerError_NotRemembered()
    {
        FakeGameServer server = kit.NewServer();
        Directory.CreateDirectory(SaveFilePath); // 그 이름에 폴더가 있어 파일을 쓰지 못한다
        LogAssert.Expect(LogType.Error, new Regex("계정 세이브를 저장하지 못해"));

        ServerResponse failed = Call(server, Upload("a", Json(1)));

        Assert.IsFalse(failed.accepted);
        Assert.AreEqual(ServerRejectReason.ServerError, failed.reason);
        Assert.IsFalse(server.CreateSaveSnapshot().hasSave, "확정하지 않았다");

        Directory.Delete(SaveFilePath);
        Assert.IsTrue(Call(server, Upload("a", Json(1))).accepted, "판정이 아니라 기록하지 않았다: 같은 ID가 다시 처리된다");
    }

    // ── 형식 ──

    [Test]
    public void Format_RoundTrips()
    {
        var record = new FakeServerSaveRecord().Accept(Json(1), 10).Accept(Json(2), 20);
        Assert.IsTrue(FakeServerSaveFormat.TrySerialize(record, prettyPrint: true, out string json, out string error), error);
        Assert.AreEqual(SaveReadStatus.Ok, FakeServerSaveFormat.TryRead(json, out FakeServerSaveRecord read, out error), error);
        Assert.AreEqual(JsonUtility.ToJson(record), JsonUtility.ToJson(read));
    }

    [Test]
    public void Format_RejectsBadValues()
    {
        FakeServerSaveRecord good = new FakeServerSaveRecord().Accept(Json(1), 10).Accept(Json(2), 20);
        Assert.IsNull(FakeServerSaveFormat.FindValueError(good));

        FakeServerSaveRecord Changed(System.Action<FakeServerSaveRecord> change)
        {
            FakeServerSaveRecord copy = good.Clone();
            change(copy);
            return copy;
        }

        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(null));
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.saveNumber = -1)));
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.savedAt = -1)));
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.saveNumber = 0)), "세이브가 있는데 번호 0");
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.saveJson = "{")), "보관한 세이브가 세이브 형식이 아님");
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.history = null)));
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.history[0].saveNumber = 2)), "기록의 번호가 지금보다 작지 않음");
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.history[0].saveJson = "")));
        Assert.IsNotNull(FakeServerSaveFormat.FindValueError(Changed(r => r.history = new FakeServerSaveEntry[FakeServerSaveRecord.HistoryCapacity + 1]
            .Select((_, i) => new FakeServerSaveEntry(i + 1, 0, "x")).Reverse().ToArray())), "기록이 정해진 개수보다 많음");
    }

    // ── 명령 서비스 ──

    [Test]
    public void Upload_RunsAlongsideACommand_OneAtATime()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(1));
        var sent = new CountingServer(server);
        ServerCommandService service = kit.NewService(sent, kit.NewState());

        ServerCall<GachaReward> gacha = service.Gacha(1);
        ServerCall<SaveUploadResult> upload = service.UploadSave(Json(5), 0);
        ServerCall<SaveUploadResult> second = service.UploadSave(Json(6), 0);

        Assert.IsTrue(second.IsCompleted);
        Assert.AreEqual(CommandStatus.Busy, second.Result.Status, "올리기는 하나까지");
        Assert.IsTrue(service.IsBusy, "뽑기는 진행 중");
        Assert.IsFalse(upload.IsCompleted, "뽑기가 진행 중이어도 올리기는 Busy가 아니다");
        Assert.AreEqual(2, sent.Sent.Count, "뽑기와 올리기가 같이 나간다");

        kit.RunUntil(service, 1.0);
        Assert.IsTrue(gacha.Result.IsSuccess);
        Assert.IsTrue(upload.Result.IsSuccess);
        Assert.AreEqual(1, upload.Result.Value.SaveNumber, "값 = 서버가 보관한 번호");
        Assert.IsNull(upload.Result.Value.ServerSaveJson, "받았으면 서버의 세이브를 싣지 않는다");
        Assert.AreEqual(ServerConnection.Online, service.Connection.Value);
        service.Dispose();
    }

    [Test]
    public void UnknownUpload_IsNotLeftAsACommandToRetry()
    {
        FakeGameServer server = kit.NewServer(new NetworkSimulation(0d, 0d, 0d, offline: true));
        var sent = new CountingServer(server);
        ServerCommandService service = kit.NewService(sent, kit.NewState());

        ServerCall<SaveUploadResult> upload = service.UploadSave(Json(5), 0);
        kit.RunUntil(service, 10.0);

        Assert.AreEqual(CommandStatus.NetworkError, upload.Result.Status);
        Assert.AreEqual(ServerConnection.Offline, service.Connection.Value);
        Assert.IsFalse(service.HasUnresolved, "부르는 쪽(세이브 저장소)이 다음 간격에 새로 보낸다");

        int before = sent.Sent.Count;
        service.Gacha(1);
        Assert.AreEqual(before + 1, sent.Sent.Count, "다음 명령 앞에 포기의 상태 조회가 끼지 않는다");
        Assert.IsTrue(sent.Sent.Skip(before).All(r => r.kind == ServerRequestKind.Gacha));
        service.Dispose();
    }

    [Test]
    public void EmptySave_IsACodeError()
    {
        ServerCommandService service = kit.NewService(kit.NewServer(), kit.NewState());
        Assert.Throws<System.ArgumentException>(() => service.UploadSave("", 0));
        Assert.Throws<System.ArgumentException>(() => service.UploadSave(null, 0));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => service.UploadSave(Json(1), -1), "기준 번호는 0 이상");
        service.Dispose();
    }

    // ── 끝에서 끝까지: 로컬 파일 + 서버 사본 ──

    [Test]
    public void Storage_WritesTheFile_AndTheServerKeepsTheSameSave()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.2));
        ServerCommandService service = kit.NewService(server, kit.NewState());
        var local = new LocalFileSaveStorage(() => kit.Folder, kit.Clock);
        var storage = new ServerSaveStorage(local, service, new FakeProgressRestorer(), () => kit.Now, 30d, new PlayerSaveData());

        var data = new PlayerSaveData { gold = 1234, currentStageNumber = 2 };
        data.stats.level = 3;
        IEnumerator routine = storage.Save(data);
        while (routine.MoveNext()) { }
        Assert.IsTrue(File.Exists(Path.Combine(kit.Folder, LocalFileSaveStorage.FileName)), "로컬은 그 자리에서");

        for (int i = 0; i < 50; i++)
        {
            kit.Advance(0.02);
            service.Tick();
            storage.Tick();
        }

        Assert.AreEqual(1, storage.LastSavedNumber);
        FakeServerSaveRecord record = server.CreateSaveSnapshot();
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(record.saveJson, out PlayerSaveData kept, out string error), error);
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(File.ReadAllText(Path.Combine(kit.Folder, LocalFileSaveStorage.FileName)), out PlayerSaveData file, out error), error);
        Assert.AreEqual(JsonUtility.ToJson(file), JsonUtility.ToJson(kept), "서버 사본 = 로컬 파일의 진행도");
        Assert.AreEqual(1234, kept.gold);
        service.Dispose();
    }
}
