using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 가짜 서버(docs/SERVER_DESIGN.md 8-5, 8-11): 같은 요청 ID는 한 번만 처리, 경계값(보석 = 비용), 뽑기(가중치 0, 장비 하나, 10회 = 1회 열 번),
// 리비전은 바뀔 때만 +1, 요청 ID 기록의 상한, 무료 보석 시각의 경계, 지연·유실·오프라인의 시각, DB 저장·고장(파일 그대로), 초기화.
[TestFixture]
public class FakeGameServerTests
{
    private TestServer kit;

    [SetUp]
    public void SetUp() => kit = new TestServer();

    [TearDown]
    public void TearDown() => kit.Dispose();

    private static ServerRequest Gacha(string id, int product = 1) => TestRequests.Gacha(id, product);
    private static ServerRequest Query(string id) => TestRequests.Query(id);
    private static ServerRequest Free(string id) => TestRequests.FreeGems(id);

    private ServerResponse Call(FakeGameServer server, ServerRequest request)
    {
        (ServerResponse response, bool failed) = kit.Call(server, request);
        Assert.IsFalse(failed);
        Assert.IsNotNull(response, $"{request}의 응답이 없다");
        return response;
    }

    private FakeGameServer ServerWithGems(long gems, int seed = 1)
    {
        kit.Rules = new FakeServerRules(gems, kit.Rules.FreeGemAmount, kit.Rules.FreeGemIntervalMilliseconds);
        return kit.NewServer(seed: seed);
    }

    [Test]
    public void NewAccount_HasInitialGems_AndIsWrittenToTheDatabase()
    {
        FakeGameServer server = kit.NewServer();
        ServerStateData state = server.CreateSnapshot();
        Assert.AreEqual(3000, state.gems);
        Assert.AreEqual(0, state.revision);
        Assert.AreEqual(0, state.equipment.Length);
        Assert.AreEqual(TestServer.StartUtc, state.freeGemReadyAt, "무료 보석은 바로 받을 수 있다");
        Assert.IsTrue(File.Exists(kit.DatabasePath));
    }

    [Test]
    public void SameRequestId_Twice_IsProcessedOnce_AndGivesTheSameResponse()
    {
        FakeGameServer server = kit.NewServer();
        int commits = 0;
        server.Committed.Subscribe(_ => commits++);

        ServerResponse first = Call(server, Gacha("a"));
        ServerResponse again = Call(server, Gacha("a"));

        Assert.IsTrue(first.accepted);
        Assert.AreEqual(1, commits);
        Assert.AreEqual(2700, server.CreateSnapshot().gems, "차감 한 번");
        Assert.AreEqual(JsonUtility.ToJson(first), JsonUtility.ToJson(again), "처음 응답 그대로");
    }

    // 재전송에는 처음 응답을 주되 서버 시각은 보낼 때 새로 찍는다(docs/SERVER_DESIGN.md 8-22). 처음 시각을 그대로 주면
    // 클라이언트의 서버 시각 추정이 그만큼 뒤로 간다.
    [Test]
    public void SameRequestId_Later_GivesTheSameAnswer_StampedWhenItIsSent()
    {
        FakeGameServer server = kit.NewServer();
        ServerResponse first = Call(server, Gacha("a"));
        Assert.AreEqual(TestServer.StartUtc, first.serverTime);

        kit.Advance(300d);
        ServerResponse again = Call(server, Gacha("a"));
        Assert.AreEqual(TestServer.StartUtc + 300_000, again.serverTime, "보낸 시각");
        Assert.AreEqual(2700, server.CreateSnapshot().gems, "차감 한 번");

        again.serverTime = first.serverTime;
        Assert.AreEqual(JsonUtility.ToJson(first), JsonUtility.ToJson(again), "시각 말고는 처음 응답 그대로");

        // 받지 않은 요청(고장 아님, 판정으로 거절)의 응답도 보낸 시각이다.
        kit.Advance(10d);
        ServerResponse mismatch = Call(server, Gacha("a", product: 2));
        Assert.IsFalse(mismatch.accepted);
        Assert.AreEqual(TestServer.StartUtc + 310_000, mismatch.serverTime);
    }

    [Test]
    public void SameRequestId_WithDifferentContent_IsRequestMismatch()
    {
        FakeGameServer server = kit.NewServer();
        Call(server, Gacha("a", product: 1));
        ServerResponse other = Call(server, Gacha("a", product: 2));

        Assert.IsFalse(other.accepted);
        Assert.AreEqual(ServerRejectReason.RequestMismatch, other.reason);
        Assert.IsTrue(other.hasState);
        Assert.AreEqual(2700, server.CreateSnapshot().gems);
    }

    [Test]
    public void GemsEqualToCost_Succeeds_ToZero_OneLess_IsRejectedWithoutChange()
    {
        FakeGameServer exact = ServerWithGems(300);
        ServerResponse ok = Call(exact, Gacha("a"));
        Assert.IsTrue(ok.accepted);
        Assert.AreEqual(0, exact.CreateSnapshot().gems);

        kit.Dispose();
        kit = new TestServer();
        FakeGameServer short1 = ServerWithGems(299);
        ServerResponse rejected = Call(short1, Gacha("b"));
        Assert.IsFalse(rejected.accepted);
        Assert.AreEqual(ServerRejectReason.NotEnoughGems, rejected.reason);
        Assert.IsTrue(rejected.hasState, "거절에도 상태가 실린다");
        Assert.AreEqual(299, rejected.state.gems);
        Assert.AreEqual(0, short1.CreateSnapshot().revision, "바뀌지 않으면 리비전도 그대로");
    }

    [Test]
    public void UnknownProduct_IsRejected()
    {
        FakeGameServer server = kit.NewServer();
        ServerResponse response = Call(server, Gacha("a", product: 404));
        Assert.AreEqual(ServerRejectReason.UnknownProduct, response.reason);
        Assert.AreEqual(3000, server.CreateSnapshot().gems);
    }

    [Test]
    public void ZeroWeight_NeverComesOut()
    {
        FakeGameServer server = ServerWithGems(long.MaxValue / 2);
        for (int i = 0; i < 200; i++) Call(server, Gacha("g" + i, product: 2));
        ServerStateData state = server.CreateSnapshot();
        Assert.IsFalse(state.equipment.Any(e => e.id == 4), "가중치 0인 장비 4");
        Assert.AreEqual(2000, state.equipment.Sum(e => e.count));
        Assert.That(state.equipment.Select(e => e.id), Is.EquivalentTo(new[] { 1, 2, 3 }), "가중치가 있는 장비는 다 나온다(2000번)");
    }

    [Test]
    public void SingleEquipmentTable_AlwaysGivesIt_FirstPullIsNew()
    {
        kit.Dispose();
        kit = new TestServer(new[] { TestServer.Equip(9, 1, 1, EquipmentStat.Attack) });
        FakeGameServer server = kit.NewServer();
        ServerResponse response = Call(server, Gacha("a", product: 2));

        GachaPullData[] pulls = response.Pulls();
        Assert.AreEqual(10, pulls.Length);
        Assert.IsTrue(pulls.All(p => p.equipmentId == 9));
        Assert.IsTrue(pulls[0].isNew);
        Assert.IsTrue(pulls.Skip(1).All(p => !p.isNew), "10회 안에서 두 번째부터는 새것이 아니다");
        Assert.AreEqual(10, server.CreateSnapshot().equipment.Single().count);
    }

    // 10회는 요청 하나 = 차감 한 번이고, 같은 시드면 1회 열 번과 같은 장비가 같은 순서로 나온다.
    [Test]
    public void TenPull_IsTenSinglePulls_WithTheSameSeed()
    {
        FakeGameServer ten = ServerWithGems(100000, seed: 42);
        ServerResponse tenResponse = Call(ten, Gacha("t", product: 2));
        Assert.AreEqual(1, ten.CreateSnapshot().revision, "요청 하나에 리비전 +1");
        Assert.AreEqual(100000 - 2700, ten.CreateSnapshot().gems, "차감 한 번");

        var other = new TestServer();
        try
        {
            other.Rules = new FakeServerRules(100000, 300, 3_600_000);
            FakeGameServer single = other.NewServer(seed: 42);
            var singles = new List<int>();
            for (int i = 0; i < 10; i++)
            {
                (ServerResponse r, _) = other.Call(single, Gacha("s" + i, product: 1));
                singles.Add(r.Pulls().Single().equipmentId);
            }
            CollectionAssert.AreEqual(singles, tenResponse.Pulls().Select(p => p.equipmentId).ToList());
        }
        finally
        {
            other.Dispose();
        }
    }

    [Test]
    public void Revision_GoesUpOnlyWhenStateChanges()
    {
        FakeGameServer server = ServerWithGems(300);
        Call(server, Query("q1"));
        Assert.AreEqual(0, server.CreateSnapshot().revision);
        Call(server, Gacha("g1"));
        Assert.AreEqual(1, server.CreateSnapshot().revision);
        Call(server, Gacha("g2")); // 보석 부족
        Call(server, Free("f0"));  // 받는다
        Assert.AreEqual(2, server.CreateSnapshot().revision);
        Call(server, Free("f1"));  // 아직
        Assert.AreEqual(2, server.CreateSnapshot().revision);
    }

    // 최근 기록 상한(128)을 넘겨도 최근 ID는 기억한다. 128개가 더 지나면 잊는다(상한이 실제로 있다).
    [Test]
    public void RequestLog_RemembersTheMostRecent_UpToItsCapacity()
    {
        FakeGameServer server = ServerWithGems(100000);
        Call(server, Gacha("keep"));
        for (int i = 0; i < FakeGameServer.RequestLogCapacity - 1; i++) Call(server, Query("q" + i));
        Call(server, Gacha("keep"));
        Assert.AreEqual(100000 - 300, server.CreateSnapshot().gems, "아직 기억한다(최근 128개 안)");

        for (int i = 0; i < FakeGameServer.RequestLogCapacity; i++) Call(server, Query("later" + i));
        Call(server, Gacha("keep"));
        Assert.AreEqual(100000 - 600, server.CreateSnapshot().gems, "잊은 ID는 새 요청이다");
    }

    [Test]
    public void FreeGems_ExactlyAtReadyTime_Accepted_OneMillisecondBefore_NotReady()
    {
        FakeGameServer server = kit.NewServer();
        ServerResponse first = Call(server, Free("f0"));
        Assert.IsTrue(first.accepted);
        Assert.AreEqual(300, first.GemsReceived());
        long readyAt = server.CreateSnapshot().freeGemReadyAt;
        Assert.AreEqual(kit.Clock.UtcNowMilliseconds + 3_600_000, readyAt, "받은 시각 + 간격(서버 시각)");

        kit.Clock.UtcNowMilliseconds = readyAt - 1;
        ServerResponse early = Call(server, Free("f1"));
        Assert.AreEqual(ServerRejectReason.NotReady, early.reason);

        kit.Clock.UtcNowMilliseconds = readyAt;
        ServerResponse onTime = Call(server, Free("f2"));
        Assert.IsTrue(onTime.accepted);
        Assert.AreEqual(3600, server.CreateSnapshot().gems);
    }

    // 요청은 보낸 시각 + 지연/2에 처리되고 응답은 보낸 시각 + 지연에 도착한다. Send 안에서는 콜백이 없다.
    [Test]
    public void Timing_ProcessAtHalfLatency_DeliverAtFullLatency()
    {
        FakeGameServer server = kit.NewServer(TestServer.Latency(1.0));
        ServerResponse received = null;
        server.Send(Gacha("a"), r => received = r, () => Assert.Fail("실패가 오면 안 된다"));
        Assert.IsNull(received, "Send 안에서는 부르지 않는다");

        kit.Now = 0.49; server.Pump();
        Assert.AreEqual(3000, server.CreateSnapshot().gems, "아직 서버에 닿지 않았다");
        kit.Now = 0.5; server.Pump();
        Assert.AreEqual(2700, server.CreateSnapshot().gems, "닿았다(처리)");
        Assert.IsNull(received, "응답은 아직 오는 중");
        kit.Now = 0.999; server.Pump();
        Assert.IsNull(received);
        kit.Now = 1.0; server.Pump();
        Assert.IsNotNull(received);
    }

    [Test]
    public void RequestLoss_IsNotProcessed_ResponseLoss_IsProcessedWithoutAnswer()
    {
        FakeGameServer server = kit.NewServer(new NetworkSimulation(0d, 1d, 0d, false));
        (ServerResponse lostRequest, bool failed1) = kit.Call(server, Gacha("a"));
        Assert.IsNull(lostRequest);
        Assert.IsFalse(failed1, "유실은 실패가 아니라 무응답이다");
        Assert.AreEqual(3000, server.CreateSnapshot().gems);

        server.Network = new NetworkSimulation(0d, 0d, 1d, false);
        (ServerResponse lostResponse, bool failed2) = kit.Call(server, Gacha("b"));
        Assert.IsNull(lostResponse);
        Assert.IsFalse(failed2);
        Assert.AreEqual(2700, server.CreateSnapshot().gems, "처리는 했다");
    }

    [Test]
    public void Offline_FailsOnTheNextPump_NotInsideSend()
    {
        FakeGameServer server = kit.NewServer(new NetworkSimulation(5d, 0d, 0d, true));
        bool failed = false;
        server.Send(Gacha("a"), _ => Assert.Fail("응답이 오면 안 된다"), () => failed = true);
        Assert.IsFalse(failed);
        server.Pump();
        Assert.IsTrue(failed);
        Assert.AreEqual(3000, server.CreateSnapshot().gems);
    }

    // 유실 난수는 뽑기 난수와 따로다: 같은 시드면 유실률이 달라도 처리된 뽑기의 결과가 같다.
    [Test]
    public void LossRandom_DoesNotChangeGachaResults()
    {
        FakeGameServer clean = ServerWithGems(100000, seed: 7);
        for (int i = 0; i < 5; i++) Call(clean, Gacha("g" + i, product: 2));

        var other = new TestServer();
        try
        {
            other.Rules = new FakeServerRules(100000, 300, 3_600_000);
            FakeGameServer lossy = other.NewServer(new NetworkSimulation(0d, 0d, 1d, false), seed: 7);
            for (int i = 0; i < 5; i++) other.Call(lossy, Gacha("g" + i, product: 2));
            Assert.AreEqual(JsonUtility.ToJson(clean.CreateSnapshot()), JsonUtility.ToJson(lossy.CreateSnapshot()));
        }
        finally
        {
            other.Dispose();
        }
    }

    [Test]
    public void Database_SaveThenReload_IsTheSame()
    {
        FakeGameServer server = ServerWithGems(100000);
        Call(server, Gacha("a", product: 2));
        Call(server, Free("f"));
        string before = JsonUtility.ToJson(server.CreateSnapshot());

        FakeGameServer reloaded = kit.NewServer();
        Assert.IsFalse(reloaded.IsBroken);
        Assert.AreEqual(before, JsonUtility.ToJson(reloaded.CreateSnapshot()));
    }

    [TestCase("{ broken", TestName = "손상")]
    [TestCase("{\"version\":2,\"revision\":0}", TestName = "더 새 버전")]
    public void UnreadableDatabase_IsBroken_RejectsEverything_AndLeavesTheFile(string contents)
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(kit.DatabasePath, contents);
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));

        FakeGameServer server = kit.NewServer();
        Assert.IsTrue(server.IsBroken);
        Assert.IsNull(server.CreateSnapshot());

        ServerResponse response = Call(server, Gacha("a"));
        Assert.AreEqual(ServerRejectReason.Unavailable, response.reason, "요청을 받지 않는다(이 요청 하나의 오류인 ServerError와 구분)");
        Assert.IsFalse(response.hasState, "고장 난 서버는 상태를 주지 않는다");
        Assert.AreEqual(contents, File.ReadAllText(kit.DatabasePath), "파일은 그대로");
        Assert.IsFalse(server.TryGrantGems(10, out _));
    }

    [Test]
    public void OnlyBackupLeft_IsBroken_NotANewAccount()
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(kit.DatabasePath + AtomicFile.BackupSuffix, "{}");
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));

        FakeGameServer server = kit.NewServer();
        Assert.IsTrue(server.IsBroken);
        Assert.IsFalse(File.Exists(kit.DatabasePath), "새 계정을 쓰지 않는다");
    }

    // 초기화: 백업 뒤 처음 계정으로, 리비전은 이어서 +1(줄면 클라이언트가 이번 실행의 응답을 버린다).
    [Test]
    public void Reset_BacksUpFirst_KeepsRevisionGoingUp()
    {
        FakeGameServer server = ServerWithGems(100000);
        Call(server, Gacha("a", product: 2));
        string before = File.ReadAllText(kit.DatabasePath);
        string backup = Path.Combine(kit.Folder, "backups", "before.json");

        Assert.IsTrue(server.TryResetAccount(backup, out string error), error);
        Assert.AreEqual(before, File.ReadAllText(backup));
        ServerStateData state = server.CreateSnapshot();
        Assert.AreEqual(2, state.revision);
        Assert.AreEqual(100000, state.gems);
        Assert.AreEqual(0, state.equipment.Length);

        Assert.IsFalse(server.TryResetAccount(backup, out error), "백업 파일을 덮어쓰지 않는다 → 초기화하지 않는다");
        Assert.AreEqual(2, server.CreateSnapshot().revision);
    }

    [Test]
    public void Reset_RecoversABrokenServer()
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(kit.DatabasePath, "{ broken");
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));
        FakeGameServer server = kit.NewServer();

        string backup = Path.Combine(kit.Folder, "backups", "broken.json");
        Assert.IsTrue(server.TryResetAccount(backup, out string error), error);
        Assert.AreEqual("{ broken", File.ReadAllText(backup), "고장 난 파일을 남긴다");
        Assert.IsFalse(server.IsBroken);
        Assert.IsTrue(Call(server, Gacha("a")).accepted);
    }

    // Unavailable은 판정이 아니라 기록하지 않는다: 서버가 돌아온 뒤 같은 요청 ID가 오면 처리한다(처음 거절을 돌려주지 않는다).
    [Test]
    public void Unavailable_IsNotRemembered_SoTheSameRequestIsProcessedAfterReset()
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(kit.DatabasePath, "{ broken");
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));
        FakeGameServer server = kit.NewServer();
        Assert.AreEqual(ServerRejectReason.Unavailable, Call(server, Gacha("same")).reason);
        Assert.AreEqual(ServerRejectReason.Unavailable, Call(server, TestRequests.Query("same")).reason,
            "기록이 없으니 같은 ID에 다른 내용도 RequestMismatch가 아니다");

        Assert.IsTrue(server.TryResetAccount(Path.Combine(kit.Folder, "backups", "broken.json"), out string error), error);
        ServerResponse after = Call(server, Gacha("same"));

        Assert.IsTrue(after.accepted, "같은 ID가 이번에는 처리된다");
        Assert.AreEqual(kit.Rules.InitialGems - 300, after.state.gems);
    }

    [Test]
    public void GrantGems_ChangesStateAndRevision_RejectsNonPositive()
    {
        FakeGameServer server = kit.NewServer();
        Assert.IsTrue(server.TryGrantGems(500, out _));
        Assert.AreEqual(3500, server.CreateSnapshot().gems);
        Assert.AreEqual(1, server.CreateSnapshot().revision);
        Assert.IsFalse(server.TryGrantGems(0, out _));
        Assert.IsFalse(server.TryGrantGems(long.MaxValue, out _), "넘치는 지급");
        Assert.AreEqual(3500, server.CreateSnapshot().gems);
    }

    [Test]
    public void InvalidNetworkSimulation_IsRefused()
    {
        FakeGameServer server = kit.NewServer();
        Assert.Throws<System.ArgumentException>(() => server.Network = new NetworkSimulation(-1d, 0d, 0d, false));
        Assert.Throws<System.ArgumentException>(() => server.Network = new NetworkSimulation(0d, 1.5d, 0d, false));
        Assert.Throws<System.ArgumentException>(() => server.Network = new NetworkSimulation(double.NaN, 0d, 0d, false));
    }
}
