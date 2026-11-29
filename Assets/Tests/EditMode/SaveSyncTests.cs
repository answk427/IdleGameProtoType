using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;

// 서버 세이브와 맞추기(docs/SERVER_DESIGN.md 8-19, 받아오기 B1). 가짜 서버의 기준 번호 비교와, 로컬 파일 + 서버 사본 + 가짜 서버를 끝에서 끝까지.
// - 서버: 기준 번호가 지금 번호면 받고, 아니면 SaveConflict와 서버의 세이브(번호, 받은 시각). 보관한 세이브가 없으면 기준과 상관없이 받는다.
//   기준 번호 비교가 진행도 검사보다 먼저다. 같은 ID는 같은 답, 같은 ID에 다른 기준은 RequestMismatch.
// - 끝에서 끝까지: 로컬에서 새로 시작해도 서버의 최신을 덮지 않고 서버의 진행도를 받는다(옛 구조의 결함), 두 기기가 둘 다 진행하면 서로 덮지 않는다,
//   응답을 잃은 올리기와 비정상 종료 뒤의 세이브는 자기 것으로 알아보고 이어 간다, 보통의 다시 켜기는 충돌 없이 이어 간다,
//   개발자 도구의 "다른 기기 흉내"가 충돌을 만든다.
[TestFixture]
public class SaveSyncTests
{
    private TestServer kit;

    [SetUp]
    public void SetUp() => kit = new TestServer();

    [TearDown]
    public void TearDown() => kit.Dispose();

    private static PlayerSaveData Save(double gold, int level = 1)
    {
        var save = new PlayerSaveData { gold = gold };
        save.stats.level = level;
        return save;
    }

    private static string Json(PlayerSaveData save)
    {
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(save, prettyPrint: false, out string json, out string error), error);
        return json;
    }

    private static ServerRequest Upload(string id, PlayerSaveData save, long baseNumber) =>
        new ServerRequest(id, ServerRequestKind.UploadSave, saveJson: Json(save), baseSaveNumber: baseNumber);

    private ServerResponse Call(FakeGameServer server, ServerRequest request)
    {
        (ServerResponse response, bool failed) = kit.Call(server, request);
        Assert.IsFalse(failed);
        Assert.IsNotNull(response, $"{request}의 응답이 없다");
        return response;
    }

    // ── 가짜 서버 ──

    [Test]
    public void Server_TakesTheSaveOnTheCurrentNumber_AndAnswersAnyOtherBaseWithItsSave()
    {
        FakeGameServer server = kit.NewServer();
        Assert.AreEqual(1, Call(server, Upload("a", Save(1), 0)).saveNumber);
        Assert.AreEqual(2, Call(server, Upload("b", Save(2), 1)).saveNumber, "기준 = 지금 번호면 받는다");
        string before = JsonUtility.ToJson(server.CreateSaveSnapshot());

        foreach (long stale in new long[] { 0, 1, 3 })
        {
            ServerResponse conflict = Call(server, Upload("c" + stale, Save(3), stale));
            Assert.IsFalse(conflict.accepted, $"기준 #{stale}");
            Assert.AreEqual(ServerRejectReason.SaveConflict, conflict.reason);
            Assert.AreEqual(2, conflict.saveNumber, "서버의 지금 번호");
            Assert.AreEqual(Json(Save(2)), conflict.serverSaveJson, "서버의 지금 세이브 그대로");
            Assert.AreEqual(server.CreateSaveSnapshot().savedAt, conflict.serverSavedAt);
            Assert.IsTrue(conflict.hasState);
        }
        Assert.AreEqual(before, JsonUtility.ToJson(server.CreateSaveSnapshot()), "덮지 않았다(세이브·기록·기준 그대로)");

        Assert.AreEqual(ServerRejectReason.SaveConflict, Call(server, Upload("c0", Save(3), 0)).reason, "같은 ID는 같은 답(판정)");
        Assert.AreEqual(ServerRejectReason.RequestMismatch, Call(server, Upload("c0", Save(3), 2)).reason, "같은 ID에 다른 기준");
    }

    [Test]
    public void Server_WithNothingKept_TakesAnyBase()
    {
        FakeGameServer server = kit.NewServer();
        Assert.IsTrue(Call(server, Upload("a", Save(1), 7)).accepted, "처음 계정: 비교할 세이브가 없다");

        Assert.IsTrue(server.TryResetAccount(Path.Combine(kit.Folder, "backups", "r.json"), out string error), error);
        ServerResponse afterReset = Call(server, Upload("b", Save(2), 0));
        Assert.IsTrue(afterReset.accepted, "초기화 뒤(번호는 이어 세지만 보관한 세이브가 없다)");
        Assert.AreEqual(2, afterReset.saveNumber);
    }

    // 다른 기기의 세이브를 덮을 위험(기준 번호)이 진행도의 이상치보다 먼저다: 충돌이면 진행도를 검사하지 않고 기준도 올리지 않는다.
    [Test]
    public void Server_ComparesTheBaseBeforeCheckingTheProgress()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Upload("a", Save(10), 0));
        string checkBase = JsonUtility.ToJson(server.CreateSaveSnapshot().checkBase);

        Assert.AreEqual(ServerRejectReason.SaveConflict, Call(server, Upload("b", Save(1e30), 0)).reason);
        Assert.AreEqual(ServerRejectReason.ProgressRejected, Call(server, Upload("c", Save(1e30), 1)).reason, "기준이 맞으면 그다음 검사");
        Assert.AreEqual(checkBase, JsonUtility.ToJson(server.CreateSaveSnapshot().checkBase));
    }

    // ── 끝에서 끝까지 ──

    private sealed class Device
    {
        public readonly LocalFileSaveStorage Local;
        public readonly FakeProgressRestorer Restorer = new FakeProgressRestorer();
        public readonly ServerSaveStorage Storage;
        public readonly string Folder;

        public Device(TestServer kit, ServerCommandService service, string folder, PlayerSaveData loaded)
        {
            Folder = folder;
            Local = new LocalFileSaveStorage(() => folder, kit.Clock);
            Restorer.Current = loaded.Clone();
            Storage = new ServerSaveStorage(Local, service, Restorer, () => kit.Now, 30d, loaded);
        }

        public void Write(PlayerSaveData save)
        {
            Restorer.Current = save.Clone();
            IEnumerator routine = Storage.Save(save);
            while (routine.MoveNext()) { }
        }
    }

    private void RunUntil(double until, params (ServerCommandService service, Device device)[] devices)
    {
        while (kit.Now < until)
        {
            kit.Advance(0.02);
            foreach ((ServerCommandService service, Device device) in devices)
            {
                service.Tick();
                device.Storage.Tick();
            }
        }
    }

    // 옛 구조(S1a·S1b)의 결함: 로컬 세이브를 잃고 새로 시작하면 시작 올리기가 처음 진행도를 서버의 최신으로 올렸다(앞의 것은 기록 5개 안에만).
    // 이제는 기준 번호(0)가 맞지 않아 서버가 덮지 않고, 처음 상태라 묻지 않고 서버의 진행도를 받는다.
    [Test]
    public void StartingOverLocally_DoesNotOverwriteTheServer_AndReceivesItsProgress()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService service = kit.NewService(server, kit.NewState());
        try
        {
            var before = new Device(kit, service, Path.Combine(kit.Folder, "device"), new PlayerSaveData());
            before.Write(Save(500, level: 4));
            RunUntil(1d, (service, before));
            Assert.AreEqual(1, server.SavedNumber);

            // 같은 기기, 로컬 세이브를 잃었다(세이브 오류 창의 새로 시작, 재설치): 새 데이터로 시작해 시작 올리기를 보낸다.
            var fresh = new Device(kit, service, Path.Combine(kit.Folder, "device"), new PlayerSaveData());
            fresh.Storage.RequestUpload(new PlayerSaveData());
            RunUntil(2d, (service, fresh));

            FakeServerSaveRecord record = server.CreateSaveSnapshot();
            Assert.AreEqual(1, record.saveNumber, "서버의 최신을 덮지 않았다");
            Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(record.saveJson, out PlayerSaveData kept, out string error), error);
            Assert.AreEqual(500d, kept.gold);

            Assert.AreEqual(1, fresh.Restorer.Restored.Count, "서버의 진행도를 받았다");
            Assert.AreEqual(500d, fresh.Restorer.Restored[0].gold);
            Assert.AreEqual(4, fresh.Restorer.Restored[0].stats.level);
            CollectionAssert.AreEqual(new[] { SaveReplaceReason.Received }, fresh.Restorer.Reasons);
            Assert.AreEqual(1, fresh.Storage.ConfirmedNumber, "이제 #1 위에서 이어 간다");
            Assert.IsTrue(Directory.Exists(Path.Combine(fresh.Folder, LocalFileSaveStorage.ReplacedFolderName)), "받기 전의 진행도를 보관했다");

            fresh.Write(Save(510, level: 4)); // 받은 진행도에서 이어 간 세이브
            RunUntil(40d, (service, fresh));
            Assert.AreEqual(2, server.SavedNumber, "그 위의 세이브는 평소처럼 받는다");
        }
        finally
        {
            service.Dispose();
        }
    }

    private PlayerSaveData ReadLocal(Device device)
    {
        string text = File.ReadAllText(Path.Combine(device.Folder, LocalFileSaveStorage.FileName));
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(text, out PlayerSaveData data, out string error), error);
        return data;
    }

    // 가장 흔한 길: 종료 저장에 받아진 번호가 찍혀 있어, 다시 켜면 그 번호 위에 올린다(충돌 없음).
    [Test]
    public void ANormalRestart_ContinuesOnTheSameNumber_WithoutAConflict()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService service = kit.NewService(server, kit.NewState());
        try
        {
            var first = new Device(kit, service, Path.Combine(kit.Folder, "device"), new PlayerSaveData());
            first.Write(Save(10));
            RunUntil(1d, (service, first));
            first.Write(Save(20)); // 종료 저장(종료 때 보낸 올리기는 처리되지 않는다)
            Assert.AreEqual(1, ReadLocal(first).serverSaveNumber, "종료 저장에 받아진 번호");

            var again = new Device(kit, service, first.Folder, ReadLocal(first));
            again.Storage.RequestUpload(ReadLocal(first));
            RunUntil(2d, (service, again));

            Assert.IsFalse(again.Storage.HasUnresolvedConflict);
            CollectionAssert.IsEmpty(again.Restorer.Restored);
            Assert.AreEqual(2, server.SavedNumber, "#1 위에 받았다");
            Assert.AreEqual(2, again.Storage.ConfirmedNumber);
        }
        finally
        {
            service.Dispose();
        }
    }

    // 비정상 종료: 올린 세이브가 받아졌지만 로컬 파일에는 그 번호를 적기 전에 꺼졌다. 다시 켜면 충돌을 받지만 서버의 세이브가 시작한 세이브와
    // 같아 자기 것으로 알아보고 그 번호로 이어 간다(같은 진행도라 다시 보내지 않는다).
    [Test]
    public void ACrashBeforeTheNumberWasWritten_IsRecognisedAtTheNextStart()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService service = kit.NewService(server, kit.NewState());
        try
        {
            var first = new Device(kit, service, Path.Combine(kit.Folder, "device"), new PlayerSaveData());
            first.Write(Save(10));
            RunUntil(1d, (service, first));
            Assert.AreEqual(1, server.SavedNumber);
            Assert.AreEqual(0, ReadLocal(first).serverSaveNumber, "파일에는 아직 옛 번호(그 뒤 저장 없이 꺼짐)");

            var again = new Device(kit, service, first.Folder, ReadLocal(first));
            again.Storage.RequestUpload(ReadLocal(first));
            RunUntil(40d, (service, again));

            Assert.IsFalse(again.Storage.HasUnresolvedConflict);
            CollectionAssert.IsEmpty(again.Restorer.Restored, "바꾸지 않았다");
            Assert.AreEqual(1, again.Storage.ConfirmedNumber, "자기 #1로 이어 간다");
            Assert.AreEqual(1, server.SavedNumber, "같은 진행도라 다시 보내지 않았다");
        }
        finally
        {
            service.Dispose();
        }
    }

    // 두 기기가 같은 서버 세이브에서 각자 진행했다: 먼저 올린 쪽이 받아지고, 나중 쪽은 충돌로 멈춘다(어느 쪽도 덮지 않는다. 고르는 창은 B2).
    [Test]
    public void TwoDevicesThatBothProgressed_DoNotOverwriteEachOther()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService serviceA = kit.NewService(server, kit.NewState());
        ServerCommandService serviceB = kit.NewService(server, kit.NewState());
        try
        {
            var a = new Device(kit, serviceA, Path.Combine(kit.Folder, "a"), new PlayerSaveData());
            a.Write(Save(100));
            RunUntil(1d, (serviceA, a));
            Assert.AreEqual(1, a.Storage.ConfirmedNumber);

            // B는 #1에서 시작했다(받아 온 것과 같다). A가 먼저 더 올리고, B도 따로 진행했다.
            var start = Save(100);
            start.serverSaveNumber = 1;
            var b = new Device(kit, serviceB, Path.Combine(kit.Folder, "b"), start);
            a.Write(Save(200));
            RunUntil(32d, (serviceA, a));
            Assert.AreEqual(2, server.SavedNumber);

            b.Write(Save(150));
            RunUntil(33d, (serviceB, b));

            Assert.IsTrue(b.Storage.HasUnresolvedConflict, "B는 멈췄다");
            CollectionAssert.IsEmpty(b.Restorer.Restored, "B의 진행도를 바꾸지 않았다");
            Assert.AreEqual(2, server.SavedNumber, "A의 세이브를 덮지 않았다");
            Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(File.ReadAllText(Path.Combine(b.Folder, LocalFileSaveStorage.FileName)),
                out PlayerSaveData bFile, out string error), error);
            Assert.AreEqual(150d, bFile.gold, "B의 로컬 세이브도 그대로");

            a.Write(Save(300));
            RunUntil(70d, (serviceA, a));
            Assert.AreEqual(3, server.SavedNumber, "A는 계속 올린다");
        }
        finally
        {
            serviceA.Dispose();
            serviceB.Dispose();
        }
    }

    // 응답이 계속 사라져 결과를 모르는 올리기가 사실 받아졌다: 다음 올리기가 충돌을 받고, 서버의 세이브가 그 올리기라 이 기기의 것으로 알아본다.
    [Test]
    public void AnUploadWhoseAnswerWasLost_IsRecognisedAsItsOwn()
    {
        FakeGameServer server = kit.NewServer(new NetworkSimulation(0.1, 0d, 1d, false)); // 응답을 모두 잃는다
        ServerCommandService service = kit.NewService(server, kit.NewState());
        try
        {
            var device = new Device(kit, service, Path.Combine(kit.Folder, "device"), new PlayerSaveData());
            device.Write(Save(10));
            RunUntil(1d, (service, device));
            device.Write(Save(20));
            RunUntil(20d, (service, device));
            Assert.AreEqual(1, server.SavedNumber, "받아졌다");
            Assert.AreEqual(0, device.Storage.ConfirmedNumber, "기기는 모른다");

            server.Network = TestServer.Latency(0.1);
            RunUntil(35d, (service, device));

            Assert.IsFalse(device.Storage.HasUnresolvedConflict);
            CollectionAssert.IsEmpty(device.Restorer.Restored, "바꾸지 않았다");
            Assert.AreEqual(2, server.SavedNumber, "자기 #1 위에 새 세이브(20)를 올렸다");
            Assert.AreEqual(2, device.Storage.ConfirmedNumber);
            Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(server.CreateSaveSnapshot().saveJson, out PlayerSaveData kept, out string error), error);
            Assert.AreEqual(20d, kept.gold);
        }
        finally
        {
            service.Dispose();
        }
    }

    // 개발자 도구 "다른 기기 흉내": 서버에 지금 진행도 + 골드를 다른 기기의 세이브로 둔다. 이 기기가 진행했으면 충돌로 멈추고, 처음 상태면 받는다.
    [TestCase(true)]
    [TestCase(false)]
    public void DevTools_SimulatingAnotherDevice_MakesTheNextUploadConflict(bool progressedHere)
    {
        FakeGameServer server = kit.NewServer();
        ServerCommandService service = kit.NewService(server, kit.NewState());
        Game game = new HeadlessGame(new PlayerSaveData(), challengeBosses: false, record: false).Game;
        var restorer = new FakeProgressRestorer();
        var storage = new ServerSaveStorage(new LocalFileSaveStorage(() => kit.Folder, kit.Clock), service, restorer, () => kit.Now, 30d, new PlayerSaveData());
        var commands = new DevCommands(game, new DevBackupStore(Path.Combine(kit.Folder, "dev")), service, server, storage);
        try
        {
            if (progressedHere)
            {
                storage.RequestUpload(game.CreateSaveData());
                RunStorage(service, storage, 0.1);
                Assert.IsTrue(game.Session.GrantReward(GameNumber.FromDouble(50), 0));
            }

            Assert.IsTrue(commands.SimulateOtherDevice(), commands.LastMessage);
            long otherNumber = server.SavedNumber;
            RunStorage(service, storage, kit.Now + 0.1);

            if (progressedHere)
            {
                Assert.IsTrue(storage.HasUnresolvedConflict, "둘 다 진행했다");
                Assert.AreEqual(otherNumber, server.SavedNumber, "다른 기기의 세이브를 덮지 않았다");
                StringAssert.Contains("충돌", commands.ServerStatus());
            }
            else
            {
                Assert.AreEqual(1, restorer.Restored.Count, "처음 상태라 다른 기기의 진행도를 받았다");
                Assert.AreEqual(DevCommands.OtherDeviceExtraGold, restorer.Restored[0].gold);
                Assert.AreEqual(otherNumber, storage.ConfirmedNumber);
            }
        }
        finally
        {
            game.Dispose();
            service.Dispose();
        }
    }

    private void RunStorage(ServerCommandService service, ServerSaveStorage storage, double until)
    {
        while (kit.Now < until)
        {
            kit.Advance(0.02);
            service.Tick();
            storage.Tick();
        }
    }
}
