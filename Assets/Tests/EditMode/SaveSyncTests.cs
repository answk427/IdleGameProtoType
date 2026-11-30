using System.IO;
using NUnit.Framework;
using UnityEngine;

// 세이브는 서버에만(docs/SERVER_DESIGN.md 8-20)과 서버 세이브와 맞추기(8-19). 가짜 서버의 규칙과, 계정 받기 → 시작 → 올리기를 끝에서 끝까지.
// - 서버: 기준 번호가 지금 번호면 받고, 아니면 SaveConflict와 서버의 세이브(번호, 받은 시각). 보관한 세이브가 없으면 기준과 상관없이 받는다.
//   기준 번호 비교가 진행도 검사보다 먼저다. 같은 ID는 같은 답, 같은 ID에 다른 기준은 RequestMismatch. 계정 받기는 상태 + 지금 세이브.
//   Flush는 쌓인 요청을 그 자리에서 처리하고 응답도 낸다. 받지 않은 세이브는 계정 기록에 남긴다.
// - 끝에서 끝까지: 새 기기는 서버의 진행도로 시작한다, 종료 저장이 서버에 닿아 다시 켜면 그대로 이어 간다, 두 기기를 같이 돌리면 나중 쪽이
//   서버의(먼저 쪽의) 진행도로 바뀐다, 응답을 잃은 올리기는 자기 것으로 알아본다, 옛 세이브 파일은 한 번 서버로 옮긴다,
//   개발자 도구의 "다른 기기 흉내"가 그 길을 만든다.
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

    private static PlayerSaveData Read(string json)
    {
        Assert.AreEqual(SaveReadStatus.Ok, PlayerSaveFormat.TryRead(json, out PlayerSaveData data, out string error), error);
        return data;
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

    [Test]
    public void Server_LoadAccount_GivesTheStateAndTheCurrentSave()
    {
        FakeGameServer server = kit.NewServer();
        ServerResponse empty = Call(server, new ServerRequest("l0", ServerRequestKind.LoadAccount));
        Assert.IsTrue(empty.accepted);
        Assert.IsTrue(empty.hasState, "서버 소유 상태(처음 계정)");
        Assert.AreEqual(kit.Rules.InitialGems, empty.state.gems);
        Assert.AreEqual(0, empty.saveNumber);
        Assert.AreEqual("", empty.serverSaveJson, "세이브 없음");

        Call(server, Upload("a", Save(5, level: 2), 0));
        ServerResponse loaded = Call(server, new ServerRequest("l1", ServerRequestKind.LoadAccount));
        Assert.AreEqual(1, loaded.saveNumber);
        Assert.AreEqual(Json(Save(5, level: 2)), loaded.serverSaveJson);
        Assert.AreEqual(server.CreateSaveSnapshot().savedAt, loaded.serverSavedAt);

        Assert.IsTrue(server.TryResetAccount(Path.Combine(kit.Folder, "backups", "r.json"), out string error), error);
        ServerResponse reset = Call(server, new ServerRequest("l2", ServerRequestKind.LoadAccount));
        Assert.AreEqual(1, reset.saveNumber, "초기화 뒤에도 번호는 이어 센다");
        Assert.AreEqual("", reset.serverSaveJson, "세이브는 없다");
    }

    [Test]
    public void Server_Flush_HandlesWhatWasSentAndAnswersAtOnce()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(5d));
        ServerResponse received = null;
        server.Send(Upload("a", Save(1), 0), r => received = r, () => Assert.Fail("연결 실패가 아니다"));
        server.Pump();
        Assert.IsNull(received, "지연 전에는 처리하지 않는다");

        server.Flush();
        Assert.IsNotNull(received, "Flush는 시각과 상관없이 처리하고 응답도 낸다");
        Assert.IsTrue(received.accepted);
        Assert.AreEqual(1, server.SavedNumber);
    }

    [Test]
    public void Server_KeepsTheSavesItRejected_NewestFirst_UpToTheLimit()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Upload("a", Save(10), 0));
        int count = FakeServerSaveRecord.RejectedCapacity + 1;
        // 받지 않을 진행도들(골드가 상한을 크게 넘는다). 레벨로 서로 구별한다(아주 큰 골드는 JSON 왕복에서 끝자리가 달라질 수 있다).
        PlayerSaveData Impossible(int i) => Save(1e30, level: 1 + i);
        for (int i = 0; i < count; i++)
            Assert.AreEqual(ServerRejectReason.ProgressRejected, Call(server, Upload("x" + i, Impossible(i), 1)).reason);

        FakeServerSaveRecord record = server.CreateSaveSnapshot();
        Assert.AreEqual(FakeServerSaveRecord.RejectedCapacity, record.rejected.Length);
        Assert.AreEqual(Json(Impossible(count - 1)), record.rejected[0].saveJson, "최근이 앞, 받은 글 그대로");
        Assert.AreEqual(Json(Impossible(1)), record.rejected[record.rejected.Length - 1].saveJson, "가장 오래된 것(x0)은 밀려났다");
        Assert.AreEqual(1, record.rejected[0].saveNumber, "그 세이브가 이어졌다고 한 기준 번호");
        Assert.AreEqual(1, record.saveNumber, "지금 세이브는 그대로");
        Assert.AreEqual(10d, Read(record.saveJson).gold);

        Call(server, Upload("x0", Impossible(0), 1)); // 같은 ID: 다시 판정하지 않는다
        Assert.AreEqual(Json(Impossible(count - 1)), server.CreateSaveSnapshot().rejected[0].saveJson, "같은 요청은 다시 남기지 않는다");
    }

    // ── 끝에서 끝까지 ──

    // 기기 하나: 조립 지점처럼 계정을 받아 시작할 진행도를 정하고(StartPlan), 저장소를 만든다. 게임 대신 진행도 접점의 가짜를 쓴다.
    private sealed class Device
    {
        public readonly FakeProgressAccess Progress = new FakeProgressAccess();
        public readonly ServerSaveStorage Storage;
        public readonly StartPlan Plan;

        public Device(ServerSaveStorage storage, StartPlan plan, PlayerSaveData start)
        {
            Storage = storage;
            Plan = plan;
            Progress.Current = start.Clone();
        }

        public void Write(PlayerSaveData save)
        {
            Progress.Current = save.Clone();
            Storage.Save(save);
        }

        // 일시정지·종료(GameRunner.SaveGameImmediate).
        public void Quit()
        {
            Storage.Save(Progress.CurrentProgress());
            Storage.Flush();
        }
    }

    private Device StartDevice(ServerCommandService service, LegacyRead legacy = default)
    {
        ServerCall<AccountSnapshot> call = service.LoadAccount();
        for (int i = 0; i < 1000 && !call.IsCompleted; i++)
        {
            kit.Advance(0.02);
            service.Tick();
        }
        Assert.IsTrue(call.Result.IsSuccess, call.Result.ToString());

        StartPlan plan = StartPlan.Decide(call.Result.Value, legacy); // default = 옛 파일 없음
        Assert.IsNull(plan.Problem, plan.Detail);
        Device device = null;
        var storage = new ServerSaveStorage(service, new ProgressProxy(() => device.Progress), () => kit.Now, 30d, plan.Save, plan.ServerHasStart,
            call.Result.Value.SaveNumber);
        device = new Device(storage, plan, plan.Save);
        if (!plan.ServerHasStart) storage.RequestUpload(plan.Save);
        return device;
    }

    // 저장소를 만든 뒤에 기기가 생겨서 한 번 거쳐 잇는다.
    private sealed class ProgressProxy : IProgressAccess
    {
        private readonly System.Func<FakeProgressAccess> target;
        public ProgressProxy(System.Func<FakeProgressAccess> target) => this.target = target;
        public PlayerSaveData CurrentProgress() => target().CurrentProgress();
        public SnapshotLoad TryRestore(PlayerSaveData save, out string error) => target().TryRestore(save, out error);
        public void NotifyRestored(SaveReplaceReason reason) => target().NotifyRestored(reason);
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

    [Test]
    public void ANewDevice_StartsFromTheServersProgress()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService serviceA = kit.NewService(server, kit.NewState());
        ServerCommandService serviceB = kit.NewService(server, kit.NewState());
        try
        {
            Device a = StartDevice(serviceA);
            Assert.IsFalse(a.Plan.ServerHasStart, "처음 계정: 새 진행도");
            RunUntil(1d, (serviceA, a));
            Assert.AreEqual(1, server.SavedNumber, "처음 계정의 진행도가 곧 올라간다");
            a.Write(Save(30));
            RunUntil(2d, (serviceA, a));
            Assert.AreEqual(2, server.SavedNumber);

            Device b = StartDevice(serviceB); // 새 기기(재설치)
            Assert.IsTrue(b.Plan.ServerHasStart);
            Assert.AreEqual(30d, b.Plan.Save.gold, "서버의 진행도로 시작한다");
            Assert.AreEqual(2, b.Storage.ConfirmedNumber);
            RunUntil(40d, (serviceB, b));
            Assert.AreEqual(2, server.SavedNumber, "받은 그대로라 다시 올리지 않는다");
        }
        finally
        {
            serviceA.Dispose();
            serviceB.Dispose();
        }
    }

    // 계기가 아닌 골드도 종료 저장으로 서버에 닿는다(가짜 서버의 Flush). 다시 켜면 그 진행도로, 그 번호 위에 이어 간다(충돌 없음).
    [Test]
    public void TheQuitSave_ReachesTheServer_AndARestartContinuesFromIt()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService first = kit.NewService(server, kit.NewState());
        ServerCommandService second = kit.NewService(server, kit.NewState());
        try
        {
            Device device = StartDevice(first);
            RunUntil(1d, (first, device));
            device.Write(Save(10));
            RunUntil(2d, (first, device));
            device.Progress.Current = Save(25); // 처치 보상(저장 계기가 아니다)
            device.Quit();
            Assert.AreEqual(25d, Read(server.CreateSaveSnapshot().saveJson).gold, "종료 저장이 서버에 닿았다");
            long quitNumber = server.SavedNumber;

            Device again = StartDevice(second);
            Assert.AreEqual(25d, again.Plan.Save.gold);
            again.Write(Save(30));
            RunUntil(4d, (second, again));
            CollectionAssert.IsEmpty(again.Progress.Restored, "충돌 없이");
            Assert.AreEqual(quitNumber + 1, server.SavedNumber, "그 번호 위에 받았다");
        }
        finally
        {
            first.Dispose();
            second.Dispose();
        }
    }

    // 같은 계정을 두 기기에서 같이 돌린다: 먼저 올린 쪽이 받아지고, 나중 쪽은 충돌을 받아 서버의(먼저 쪽의) 진행도로 이어 간다(8-20).
    [Test]
    public void TwoDevicesAtOnce_TheLaterOneContinuesFromTheServer()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService serviceA = kit.NewService(server, kit.NewState());
        ServerCommandService serviceB = kit.NewService(server, kit.NewState());
        try
        {
            Device a = StartDevice(serviceA);
            a.Write(Save(100));
            RunUntil(1d, (serviceA, a));
            Device b = StartDevice(serviceB);
            Assert.AreEqual(100d, b.Plan.Save.gold);

            a.Write(Save(200));
            RunUntil(2d, (serviceA, a));
            long aNumber = server.SavedNumber;

            b.Write(Save(150)); // B도 따로 진행했다
            RunUntil(3d, (serviceB, b));

            CollectionAssert.AreEqual(new[] { SaveReplaceReason.OtherDevice }, b.Progress.Reasons, "다른 기기 안내");
            Assert.AreEqual(200d, b.Progress.Restored[0].gold, "B는 A의 진행도로 바뀌었다");
            Assert.AreEqual(aNumber, server.SavedNumber, "A의 세이브를 덮지 않았다");
            Assert.AreEqual(aNumber, b.Storage.ConfirmedNumber);

            b.Write(Save(210));
            RunUntil(4d, (serviceB, b));
            Assert.AreEqual(aNumber + 1, server.SavedNumber, "B는 그 위에서 이어 간다");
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
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService service = kit.NewService(server, kit.NewState());
        try
        {
            Device device = StartDevice(service);
            RunUntil(1d, (service, device));
            Assert.AreEqual(1, device.Storage.ConfirmedNumber);

            server.Network = new NetworkSimulation(0.1, 0d, 1d, false); // 응답을 모두 잃는다
            device.Write(Save(10));
            RunUntil(20d, (service, device));
            Assert.AreEqual(2, server.SavedNumber, "받아졌다");
            Assert.AreEqual(1, device.Storage.ConfirmedNumber, "기기는 모른다");

            server.Network = TestServer.Latency(0.1);
            device.Write(Save(20));
            RunUntil(35d, (service, device));

            CollectionAssert.IsEmpty(device.Progress.Restored, "바꾸지 않았다");
            Assert.AreEqual(3, server.SavedNumber, "자기 #2 위에 새 세이브(20)를 올렸다");
            Assert.AreEqual(3, device.Storage.ConfirmedNumber);
            Assert.AreEqual(20d, Read(server.CreateSaveSnapshot().saveJson).gold);
        }
        finally
        {
            service.Dispose();
        }
    }

    // 옛 세이브 파일(8-20): 서버에 세이브가 없으면 그 파일로 시작해 올리고, 서버가 받으면 migrated/로 옮긴다. 다음 시작은 서버에서 받는다.
    [Test]
    public void AnOldLocalSave_MovesToTheServerOnce()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
        ServerCommandService first = kit.NewService(server, kit.NewState());
        ServerCommandService second = kit.NewService(server, kit.NewState());
        string deviceFolder = Path.Combine(kit.Folder, "device");
        Directory.CreateDirectory(deviceFolder);
        File.WriteAllText(Path.Combine(deviceFolder, LegacyLocalSave.FileName), Json(Save(777, level: 5)));
        var legacy = new LegacyLocalSave(() => deviceFolder, kit.Clock);
        try
        {
            Device device = StartDevice(first, legacy.Read());
            Assert.AreEqual(LegacyRetire.AfterAccepted, device.Plan.Retire);
            Assert.AreEqual(777d, device.Plan.Save.gold, "옛 파일로 시작한다");
            device.Storage.Accepted += _ => Assert.IsTrue(legacy.TryRetire(out string error), error);
            RunUntil(1d, (first, device));

            Assert.AreEqual(777d, Read(server.CreateSaveSnapshot().saveJson).gold, "서버로 옮겼다");
            Assert.IsFalse(legacy.Exists, "받은 뒤 옮겼다");
            Assert.AreEqual(1, Directory.GetFiles(Path.Combine(deviceFolder, LegacyLocalSave.MigratedFolderName), LegacyLocalSave.FileName,
                SearchOption.AllDirectories).Length, "지우지 않고 migrated/에 둔다");

            Device again = StartDevice(second, legacy.Read());
            Assert.AreEqual(LegacyRetire.None, again.Plan.Retire, "다시 읽지 않는다");
            Assert.AreEqual(777d, again.Plan.Save.gold, "서버에서 받는다");
        }
        finally
        {
            first.Dispose();
            second.Dispose();
        }
    }

    // 개발자 도구 "다른 기기 흉내": 서버에 지금 진행도 + 골드를 다른 기기의 세이브로 둔다. 이 기기의 다음 올리기가 충돌을 받아 그 진행도로 바뀐다.
    [Test]
    public void DevTools_SimulatingAnotherDevice_MakesThisDeviceContinueFromIt()
    {
        FakeGameServer server = kit.NewServer();
        ServerCommandService service = kit.NewService(server, kit.NewState());
        Game game = new HeadlessGame(new PlayerSaveData(), challengeBosses: false, record: false).Game;
        var progress = new FakeProgressAccess();
        var storage = new ServerSaveStorage(service, progress, () => kit.Now, 30d, new PlayerSaveData(), false, 0);
        var commands = new DevCommands(game, new DevBackupStore(Path.Combine(kit.Folder, "dev")), service, server, storage);
        try
        {
            storage.RequestUpload(game.CreateSaveData());
            RunStorage(service, storage, 0.1);
            Assert.AreEqual(1, storage.ConfirmedNumber);
            Assert.IsTrue(game.Session.GrantReward(GameNumber.FromDouble(50), 0));

            Assert.IsTrue(commands.SimulateOtherDevice(), commands.LastMessage);
            long otherNumber = server.SavedNumber;
            RunStorage(service, storage, kit.Now + 0.1);

            CollectionAssert.AreEqual(new[] { SaveReplaceReason.OtherDevice }, progress.Reasons);
            Assert.AreEqual(50d + DevCommands.OtherDeviceExtraGold, progress.Restored[0].gold, "다른 기기의 진행도로");
            Assert.AreEqual(otherNumber, server.SavedNumber, "다른 기기의 세이브를 덮지 않았다");
            Assert.AreEqual(otherNumber, storage.ConfirmedNumber);
            StringAssert.Contains($"기기 기준 #{otherNumber}", commands.ServerStatus());
        }
        finally
        {
            game.Dispose();
            service.Dispose();
        }
    }

    // 개발자 도구 "골드 x10(검사 기준 그대로)": 기준을 올리지 않아 서버가 거절하고 되돌린다(8-18을 기기에서 보는 길).
    [Test]
    public void DevTools_UncheckedGold_IsRejected_AndTheServersSaveComesBack()
    {
        FakeGameServer server = kit.NewServer();
        ServerCommandService service = kit.NewService(server, kit.NewState());
        Game game = new HeadlessGame(new PlayerSaveData(), challengeBosses: false, record: false).Game;
        var progress = new FakeProgressAccess();
        var storage = new ServerSaveStorage(service, progress, () => kit.Now, 30d, new PlayerSaveData(), false, 0);
        var commands = new DevCommands(game, new DevBackupStore(Path.Combine(kit.Folder, "dev")), service, server, storage);
        try
        {
            storage.RequestUpload(game.CreateSaveData());
            RunStorage(service, storage, 0.1);
            Assert.AreEqual(1, server.SavedNumber);

            for (int i = 0; i < 3; i++) commands.MultiplyGoldUnchecked(); // 1만 → 10만 → 100만
            RunStorage(service, storage, kit.Now + 0.1);

            CollectionAssert.AreEqual(new[] { SaveReplaceReason.Rejected }, progress.Reasons, "거절 → 되돌림 안내");
            Assert.AreEqual(1, server.SavedNumber, "서버는 받지 않았다");
            Assert.AreEqual(1, server.CreateSaveSnapshot().rejected.Length, "받지 않은 세이브를 남겼다");
        }
        finally
        {
            game.Dispose();
            service.Dispose();
        }
    }

    // 개발자 도구 "새 버전 기기 흉내": 이 앱에 없는 스테이지의 세이브가 서버의 최신이 된다. 충돌 → 게임이 받지 않음(스테이지 없음) → 올리기 멈춤(8-21).
    [Test]
    public void DevTools_NewerDevice_StopsUploads_BecauseTheGameCannotTakeThatSave()
    {
        FakeGameServer server = kit.NewServer();
        ServerCommandService service = kit.NewService(server, kit.NewState());
        var run = new HeadlessGame(new PlayerSaveData(), challengeBosses: false, record: false);
        run.RunUntil(5d, _ => 1d / 60d); // 시작 전환을 지나 인카운터 중(전환 중이면 교체가 Busy로 미뤄진다)
        Game game = run.Game;
        var storage = new ServerSaveStorage(service, new GameAccess(game), () => kit.Now, 30d, new PlayerSaveData(), false, 0);
        var commands = new DevCommands(game, new DevBackupStore(Path.Combine(kit.Folder, "dev")), service, server, storage);
        try
        {
            storage.RequestUpload(game.CreateSaveData());
            RunStorage(service, storage, 0.1);

            // 이 기기도 그 사이 조금 벌었다(서버가 가진 진행도와 같으면 올리지 않아 충돌도 없다. 실제 플레이에서는 늘 번다).
            Assert.IsTrue(game.Session.GrantReward(GameNumber.FromDouble(5), 0));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ServerSaveStorage\].*게임이 받지 않았습니다.*StageDatabase"));
            Assert.IsTrue(commands.SimulateNewerDevice(), commands.LastMessage);
            RunStorage(service, storage, kit.Now + 0.1);

            Assert.AreEqual(SaveSync.Stopped, storage.Sync.Value);
            StringAssert.Contains("StageDatabase", storage.StopReason);
            Assert.AreEqual(1, game.Session.CurrentStageNumber.Value, "진행도는 바뀌지 않았다");
        }
        finally
        {
            game.Dispose();
            service.Dispose();
        }
    }

    // 진짜 게임의 진행도 교체(Game.LoadSnapshot). 안내는 하지 않는다.
    private sealed class GameAccess : IProgressAccess
    {
        private readonly Game game;
        public GameAccess(Game game) => this.game = game;
        public PlayerSaveData CurrentProgress() => game.CreateSaveData();
        public SnapshotLoad TryRestore(PlayerSaveData save, out string error) => game.LoadSnapshot(save, out error);
        public void NotifyRestored(SaveReplaceReason reason) { }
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
