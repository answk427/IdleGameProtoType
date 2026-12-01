using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 명령 서비스(docs/SERVER_DESIGN.md 8-6, 8-11): 가짜 시계와 통신 흉내로 시간 제한·자동 재시도·요청 ID·늦은 응답·순서·Busy를 본다.
// 마지막에 무작위 장시간 시험(시드 여러 개): 서버 보석의 장부, 클라이언트 리비전이 줄지 않음, 끝나지 않는 명령이 없음.
[TestFixture]
public class ServerCommandServiceTests
{
    private TestServer kit;

    [SetUp]
    public void SetUp() => kit = new TestServer();

    [TearDown]
    public void TearDown() => kit.Dispose();

    private static readonly ServerCommandSettings Settings = ServerCommandSettings.Default; // 3초, 자동 재시도 1번, 간격 0.5초

    [Test]
    public void ZeroLatency_AnswersOnTheNextTick_StateFirst()
    {
        FakeGameServer server = kit.NewServer(TestServer.Instant);
        ServerOwnedState state = kit.NewState();
        ServerCommandService service = kit.NewService(server, state);

        ServerCall<GachaReward> call = service.Gacha(1);
        Assert.IsFalse(call.IsCompleted, "결과는 Tick에서 온다");
        Assert.IsTrue(service.IsBusy);

        // 응답 하나의 처리 순서: 상태 적용 → 연결 상태 → 결과 완료(기다리던 쪽이 깨어날 때 화면 값은 이미 새 상태다).
        var order = new List<string>();
        state.Gems.Subscribe(g => { if (g == 2700) order.Add(call.IsCompleted ? "보석(완료 뒤)" : "보석"); });
        service.Connection.Subscribe(c => { if (c == ServerConnection.Online) order.Add(call.IsCompleted ? "연결(완료 뒤)" : "연결"); });
        service.Tick();

        Assert.IsTrue(call.IsCompleted);
        CollectionAssert.AreEqual(new[] { "보석", "연결" }, order);
        Assert.AreEqual(CommandStatus.Success, call.Result.Status);
        Assert.AreEqual(1, call.Result.Value.Pulls.Count);
        Assert.AreEqual(ServerConnection.Online, service.Connection.Value);
        Assert.IsFalse(service.IsBusy);

        // 끝난 뒤 기다리면 바로 결과를 받는다(읽을 때마다 새 Awaitable).
        var awaiter = call.Completed.GetAwaiter();
        Assert.IsTrue(awaiter.IsCompleted);
        Assert.AreEqual(CommandStatus.Success, awaiter.GetResult().Status);
        Assert.IsTrue(call.Completed.GetAwaiter().IsCompleted);
    }

    // 제한 시각에 딱 맞춰 온 응답은 받는다(같은 Tick이면 도착이 시간 초과보다 먼저).
    [Test]
    public void ResponseExactlyAtTheDeadline_IsReceived()
    {
        var server = new CountingServer(kit.NewServer(TestServer.Latency(Settings.AttemptTimeoutSeconds)));
        ServerCommandService service = kit.NewService(server, kit.NewState());

        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, Settings.AttemptTimeoutSeconds, step: 0.5);

        Assert.AreEqual(CommandStatus.Success, call.Result.Status);
        Assert.AreEqual(1, server.Sent.Count, "다시 보내지 않았다");
    }

    // 응답이 사라지면 같은 ID로 자동 재시도하고, 서버는 그 ID를 다시 처리하지 않는다(차감 한 번).
    [Test]
    public void LostResponse_AutoRetriesWithTheSameId_AndIsChargedOnce()
    {
        FakeGameServer fake = kit.NewServer(new NetworkSimulation(0.2d, 0d, 1d, false));
        var server = new CountingServer(fake);
        int commits = 0;
        fake.Committed.Subscribe(_ => commits++);
        ServerCommandService service = kit.NewService(server, kit.NewState());

        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, 0.1);
        fake.Network = TestServer.Latency(0.2d); // 다음 시도부터 응답이 온다
        kit.RunUntil(service, 5.0);

        Assert.AreEqual(CommandStatus.Success, call.Result.Status);
        Assert.AreEqual(2, server.Sent.Count);
        Assert.AreEqual(server.Sent[0].requestId, server.Sent[1].requestId);
        Assert.AreEqual(1, commits);
        Assert.AreEqual(2700, fake.CreateSnapshot().gems);
    }

    [Test]
    public void LostRequest_IsProcessedOnceByTheRetry()
    {
        FakeGameServer fake = kit.NewServer(new NetworkSimulation(0.2d, 1d, 0d, false));
        ServerCommandService service = kit.NewService(fake, kit.NewState());

        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, 0.1);
        fake.Network = TestServer.Latency(0.2d);
        kit.RunUntil(service, 5.0);

        Assert.AreEqual(CommandStatus.Success, call.Result.Status);
        Assert.AreEqual(2700, fake.CreateSnapshot().gems);
    }

    // 연결 상태 = 서버에 마지막으로 닿은 결과(8-16). 받지 않는 서버(고장) → Unavailable(응답이라 자동 재시도 없음, 상태 없음),
    // 연결 실패 → Offline, 다시 닿았는데 여전히 고장 → Unavailable, 서버 초기화 뒤의 응답 → Online.
    [Test]
    public void Connection_FollowsTheLastContact_UnavailableOfflineOnline()
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(kit.DatabasePath, "{ broken");
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));
        FakeGameServer fake = kit.NewServer(TestServer.Instant);
        var server = new CountingServer(fake);
        ServerOwnedState state = kit.NewState();
        ServerCommandService service = kit.NewService(server, state);

        ServerCall<long> query = service.RefreshState();
        service.Tick();
        Assert.AreEqual(ServerConnection.Unavailable, service.Connection.Value);
        Assert.AreEqual(CommandStatus.Rejected, query.Result.Status);
        Assert.AreEqual(ServerRejectReason.Unavailable, query.Result.Reason);
        Assert.IsFalse(state.HasData.Value, "받지 않는 서버는 상태를 주지 않는다");

        ServerCall<GachaReward> gacha = service.Gacha(1);
        kit.RunUntil(service, Settings.MaxWaitSeconds + 1d);
        Assert.AreEqual(ServerRejectReason.Unavailable, gacha.Result.Reason);
        Assert.AreEqual(2, server.Sent.Count, "응답이 왔으니 자동 재시도하지 않는다");
        Assert.IsFalse(service.HasUnresolved, "결과를 아는 거절이다(확인창 대상이 아니다)");

        fake.Network = new NetworkSimulation(0d, 0d, 0d, true);
        service.RefreshState();
        kit.RunUntil(service, kit.Now + Settings.MaxWaitSeconds);
        Assert.AreEqual(ServerConnection.Offline, service.Connection.Value);

        fake.Network = TestServer.Instant;
        service.RefreshState();
        service.Tick();
        Assert.AreEqual(ServerConnection.Unavailable, service.Connection.Value, "다시 닿았지만 아직 받지 않는다");

        Assert.IsTrue(fake.TryResetAccount(Path.Combine(kit.Folder, "backups", "broken.json"), out string error), error);
        service.RefreshState();
        service.Tick();
        Assert.AreEqual(ServerConnection.Online, service.Connection.Value);
        Assert.IsTrue(state.HasData.Value);
    }

    // 판정으로 거절(보석 부족)도 서버가 받은 것이라 Online이다. ServerError(이 요청 하나를 처리하지 못함)도 같다.
    [Test]
    public void JudgedRejection_IsStillOnline()
    {
        kit.Rules = new FakeServerRules(initialGems: 0, freeGemAmount: 300, freeGemIntervalMilliseconds: 3_600_000);
        ServerCommandService service = kit.NewService(kit.NewServer(TestServer.Instant), kit.NewState());

        ServerCall<GachaReward> call = service.Gacha(1);
        service.Tick();

        Assert.AreEqual(ServerRejectReason.NotEnoughGems, call.Result.Reason);
        Assert.AreEqual(ServerConnection.Online, service.Connection.Value);
    }

    // 모두 유실되면 계산한 시각에 정확히 Timeout: (재시도 + 1) × 제한 + 재시도 × 간격. 시도 수 = 재시도 + 1.
    [Test]
    public void EverythingLost_TimesOutExactlyAtTheComputedTime()
    {
        var server = new CountingServer(kit.NewServer(new NetworkSimulation(0d, 1d, 0d, false)));
        ServerCommandService service = kit.NewService(server, kit.NewState());
        double limit = Settings.MaxWaitSeconds;
        Assert.AreEqual(6.5, limit);

        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, limit - 0.5, step: 0.5);
        Assert.IsFalse(call.IsCompleted);
        kit.RunUntil(service, limit, step: 0.5);

        Assert.AreEqual(CommandStatus.Timeout, call.Result.Status);
        Assert.AreEqual(Settings.AutoRetries + 1, server.Sent.Count);
        Assert.AreEqual(ServerConnection.Offline, service.Connection.Value);
        Assert.IsTrue(service.HasUnresolved);
    }

    [Test]
    public void Offline_EndsAsNetworkError_SoonerThanTheTimeout()
    {
        var server = new CountingServer(kit.NewServer(new NetworkSimulation(0d, 0d, 0d, true)));
        ServerCommandService service = kit.NewService(server, kit.NewState());

        ServerCall<long> call = service.ClaimFreeGems();
        kit.RunUntil(service, 1.0, step: 0.02);

        Assert.AreEqual(CommandStatus.NetworkError, call.Result.Status);
        Assert.IsTrue(call.Result.IsUnknown);
        Assert.AreEqual(2, server.Sent.Count);
    }

    // 사용자가 포기한 뒤 늦은 응답이 오면 상태만 적용하고 결과는 버린다. 포기는 상태 조회를 보낸다.
    [Test]
    public void LateResponse_AfterAbandon_AppliesStateOnly()
    {
        FakeGameServer fake = kit.NewServer(TestServer.Latency(20d)); // 대기 상한(6.5초)보다 늦다
        ServerOwnedState state = kit.NewState();
        var server = new CountingServer(fake);
        ServerCommandService service = kit.NewService(server, state);

        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, 7.0);
        Assert.AreEqual(CommandStatus.Timeout, call.Result.Status);

        Assert.IsTrue(service.Abandon(call));
        Assert.AreEqual(ServerRequestKind.StateQuery, server.Sent.Last().kind, "포기 = 상태 조회");
        Assert.IsFalse(service.HasUnresolved);

        kit.RunUntil(service, 21.0);
        Assert.AreEqual(CommandStatus.Timeout, call.Result.Status, "끝난 결과는 바뀌지 않는다");
        Assert.AreEqual(2700, state.Gems.Value, "늦은 응답의 상태는 적용된다");
    }

    // 재시도 중에 앞 시도의 응답이 늦게 오면 그것으로 끝난다(먼저 온 것이 이긴다).
    [Test]
    public void LateResponse_DuringTheRetry_CompletesTheCall()
    {
        FakeGameServer fake = kit.NewServer(TestServer.Latency(3.2d)); // 제한(3초)보다 조금 늦다
        var server = new CountingServer(fake);
        ServerCommandService service = kit.NewService(server, kit.NewState());

        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, 3.3, step: 0.1);

        Assert.AreEqual(CommandStatus.Success, call.Result.Status);
        Assert.AreEqual(1, server.Sent.Count, "재시도 간격(0.5초) 전에 첫 응답이 왔다");
    }

    // 순서가 바뀐 응답: 이번 실행에서 받은 것보다 낮은 리비전은 버린다.
    [Test]
    public void OutOfOrderResponses_LowerRevisionIsDropped()
    {
        var server = new ScriptedServer();
        ServerOwnedState state = kit.NewState();
        ServerCommandService service = kit.NewService(server, state);

        service.RefreshState();             // 0: 오래 걸리는 조회
        ServerCall<GachaReward> gacha = service.Gacha(1); // 1
        server.Deliver(1, ScriptedServer.StateResponse(revision: 6, gems: 2700, (1, 1)));
        service.Tick();
        server.Deliver(0, ScriptedServer.StateResponse(revision: 5, gems: 3000));
        service.Tick();

        Assert.AreEqual(CommandStatus.Success, gacha.Result.Status);
        Assert.AreEqual(6, state.Revision.Value);
        Assert.AreEqual(2700, state.Gems.Value);
        Assert.AreEqual(1, state.CountOf(1));
    }

    [Test]
    public void SecondCommand_WhileOneIsInFlight_IsBusy_StateQueriesMerge()
    {
        ServerCommandService service = kit.NewService(kit.NewServer(TestServer.Latency(1d)), kit.NewState());

        ServerCall<GachaReward> first = service.Gacha(1);
        ServerCall<long> second = service.ClaimFreeGems();
        Assert.IsTrue(second.IsCompleted);
        Assert.AreEqual(CommandStatus.Busy, second.Result.Status);

        ServerCall<long> q1 = service.RefreshState();
        ServerCall<long> q2 = service.RefreshState();
        Assert.AreSame(q1, q2, "진행 중인 조회를 준다");

        kit.RunUntil(service, 2.0);
        Assert.AreEqual(CommandStatus.Success, first.Result.Status);
        Assert.AreEqual(CommandStatus.Success, q1.Result.Status);
    }

    // 사용자의 "다시 시도"는 같은 요청 ID를 쓴다. 처리됐던 명령이면 서버가 처음 응답을 준다(차감 한 번).
    [Test]
    public void Retry_UsesTheSameRequestId()
    {
        FakeGameServer fake = kit.NewServer(new NetworkSimulation(0d, 0d, 1d, false)); // 처리는 되는데 응답이 없다
        var server = new CountingServer(fake);
        ServerCommandService service = kit.NewService(server, kit.NewState());

        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, 7.0);
        Assert.IsTrue(call.Result.IsUnknown);

        fake.Network = TestServer.Instant;
        Assert.IsTrue(service.TryRetry(call, out ServerCall<GachaReward> retried));
        Assert.AreEqual(call.RequestId, retried.RequestId);
        kit.RunUntil(service, 7.1);

        Assert.AreEqual(CommandStatus.Success, retried.Result.Status);
        Assert.IsTrue(server.Sent.All(r => r.requestId == call.RequestId));
        Assert.AreEqual(2700, fake.CreateSnapshot().gems, "차감 한 번");
        Assert.IsFalse(service.TryRetry(retried, out ServerCall<GachaReward> again), "성공한 명령은 다시 보내지 않는다");
        Assert.IsNull(again);
        Assert.Throws<ArgumentNullException>(() => service.TryRetry<GachaReward>(null, out _), "없는 명령은 부르는 쪽의 오류다");
    }

    // 결과를 모르는 명령을 두고 새 명령을 부르면 앞 명령은 포기한 것으로 본다(상태 조회). 서비스가 Busy에 갇히지 않는다.
    [Test]
    public void NewCommand_WhileAnUnknownIsLeft_AbandonsIt()
    {
        FakeGameServer fake = kit.NewServer(new NetworkSimulation(0d, 1d, 0d, false));
        var server = new CountingServer(fake);
        ServerCommandService service = kit.NewService(server, kit.NewState());

        ServerCall<GachaReward> lost = service.Gacha(1);
        kit.RunUntil(service, 7.0);
        Assert.IsTrue(service.HasUnresolved);

        fake.Network = TestServer.Instant;
        ServerCall<long> next = service.ClaimFreeGems();
        Assert.IsFalse(next.IsCompleted, "Busy가 아니다");
        Assert.IsFalse(service.HasUnresolved);
        Assert.IsTrue(server.Sent.Any(r => r.kind == ServerRequestKind.StateQuery));
        Assert.IsFalse(service.TryRetry(lost, out _), "포기된 명령은 다시 보내지 않는다(예외가 아니라 결과)");
        Assert.IsFalse(service.Abandon(lost));

        kit.RunUntil(service, 7.1);
        Assert.AreEqual(CommandStatus.Success, next.Result.Status);
    }

    [Test]
    public void Rejection_CarriesTheServersState()
    {
        kit.Rules = new FakeServerRules(100, 300, 3_600_000);
        ServerOwnedState state = kit.NewState();
        state.ApplyInitial(new ServerStateData { revision = 3, gems = 99999, equipment = new OwnedEquipmentData[0] }); // 서버와 다른 처음 값
        ServerCommandService service = kit.NewService(kit.NewServer(), state);

        ServerCall<GachaReward> call = service.Gacha(1);
        service.Tick();

        Assert.AreEqual(CommandStatus.Rejected, call.Result.Status);
        Assert.AreEqual(ServerRejectReason.NotEnoughGems, call.Result.Reason);
        Assert.AreEqual(100, state.Gems.Value, "아는 값이 낡았어도 거절의 상태로 맞춘다");
    }

    // 서비스를 버리고 새로 만든다(재시도 중 앱 종료를 흉내): 시작 조회로 서버와 같아진다.
    [Test]
    public void RecreatedService_StartupRefresh_MatchesTheServer()
    {
        FakeGameServer fake = kit.NewServer(new NetworkSimulation(0.2d, 0d, 1d, false));
        ServerOwnedState oldState = kit.NewState();
        ServerCommandService old = kit.NewService(fake, oldState);
        old.Gacha(2);
        kit.RunUntil(old, 1.0); // 처리는 됐고 응답은 사라졌다. 재시도 중
        ServerStateData cache = oldState.CreateSnapshot(); // 받은 것이 없다(null)
        old.Dispose();

        fake.Network = TestServer.Latency(0.2d);
        kit.RunUntil(old, 10.0); // 버린 서비스는 아무것도 하지 않는다
        Assert.IsFalse(oldState.HasData.Value);

        ServerOwnedState fresh = kit.NewState();
        fresh.ApplyInitial(cache);
        ServerCommandService service = kit.NewService(fake, fresh);
        service.RefreshState();
        kit.RunUntil(service, 11.0);

        Assert.AreEqual(JsonUtility.ToJson(fake.CreateSnapshot()), JsonUtility.ToJson(fresh.CreateSnapshot()));
        Assert.AreEqual(300, fresh.Gems.Value);
        Assert.AreEqual(10, fresh.Equipment.Value.Sum(e => e.Count));
    }

    [Test]
    public void FreeGemReady_FollowsTheEstimatedServerClock()
    {
        FakeGameServer fake = kit.NewServer();
        ServerOwnedState state = kit.NewState();
        ServerCommandService service = kit.NewService(fake, state);
        Assert.IsFalse(service.FreeGemReady.Value, "서버 시각을 모른다");

        service.RefreshState();
        service.Tick();
        Assert.IsTrue(service.FreeGemReady.Value, "새 계정은 바로 받을 수 있다");

        service.ClaimFreeGems();
        service.Tick();
        Assert.IsFalse(service.FreeGemReady.Value);
        Assert.AreEqual(3600d, service.Clock.SecondsUntil(state.FreeGem.Value.ReadyAtMilliseconds), 0.001);

        kit.RunUntil(service, 3599.9, step: 50);
        Assert.IsFalse(service.FreeGemReady.Value);
        kit.RunUntil(service, 3600.0, step: 0.1);
        Assert.IsTrue(service.FreeGemReady.Value, "그 시각을 지날 때 Tick이 다시 계산한다");
    }

    // 같은 요청 ID의 재전송에 서버는 처음 응답을 주지만 그 응답의 서버 시각은 보낼 때 찍는다(docs/SERVER_DESIGN.md 8-22).
    // 처음 시각을 그대로 받으면 추정이 그만큼 뒤로 가서, 무료 보석을 받을 수 있는데 "아직"으로 보였다(상점은 그 추정으로 요청을 막는다).
    [Test]
    public void ReplayedResponse_DoesNotTakeTheServerClockBack()
    {
        FakeGameServer fake = kit.NewServer(TestServer.Instant);
        ServerOwnedState state = kit.NewState();
        ServerCommandService service = kit.NewService(fake, state);
        service.RefreshState();
        service.Tick();
        service.ClaimFreeGems();
        service.Tick();
        long readyAt = state.FreeGem.Value.ReadyAtMilliseconds;

        kit.RunUntil(service, kit.Now + 3400d, step: 1d);       // 받을 수 있기 200초 전
        fake.Network = TestServer.Instant.WithResponseLoss(1d); // 처리는 되는데 응답이 없다
        ServerCall<GachaReward> call = service.Gacha(1);
        kit.RunUntil(service, kit.Now + 10d);
        Assert.IsTrue(call.Result.IsUnknown);

        kit.RunUntil(service, kit.Now + 300d, step: 1d);        // 확인창을 300초 둔다(그 사이 받을 수 있게 됐다)
        Assert.GreaterOrEqual(kit.Clock.UtcNowMilliseconds, readyAt);
        Assert.IsTrue(service.FreeGemReady.Value);

        fake.Network = TestServer.Instant;
        Assert.IsTrue(service.TryRetry(call, out ServerCall<GachaReward> retried));
        service.Tick();

        Assert.AreEqual(CommandStatus.Success, retried.Result.Status);
        Assert.AreEqual(kit.Clock.UtcNowMilliseconds, service.Clock.EstimateNowMilliseconds(), "재전송 응답의 시각도 보낸 시각이다");
        Assert.IsTrue(service.FreeGemReady.Value, "받을 수 있음이 꺼지지 않는다");
    }

    // 이미 끝난 요청의 늦은 응답으로는 서버 시각을 맞추지 않는다(얼마나 묵었는지 알 수 없다). 상태는 지금처럼 적용한다.
    [Test]
    public void LateResponseOfAFinishedRequest_DoesNotMoveTheServerClock()
    {
        var server = new ScriptedServer();
        ServerOwnedState state = kit.NewState();
        ServerCommandService service = kit.NewService(server, state);

        ServerCall<long> slow = service.RefreshState(); // 보낸 것 0(첫 시도), 1(자동 재시도): 응답이 한참 뒤에 온다
        kit.RunUntil(service, 7.0);
        Assert.IsTrue(slow.Result.IsUnknown);
        Assert.AreEqual(2, server.Pending.Count);

        ServerCall<long> fresh = service.RefreshState(); // 보낸 것 2
        ServerResponse current = ScriptedServer.StateResponse(revision: 2, gems: 100);
        current.serverTime = kit.Clock.UtcNowMilliseconds;
        server.Deliver(2, current);
        service.Tick();
        Assert.AreEqual(CommandStatus.Success, fresh.Result.Status);
        Assert.AreEqual(kit.Clock.UtcNowMilliseconds, service.Clock.EstimateNowMilliseconds());

        kit.Advance(60d);
        ServerResponse stale = ScriptedServer.StateResponse(revision: 3, gems: 50);
        stale.serverTime = TestServer.StartUtc; // 한참 전에 찍힌 응답이 이제 왔다
        server.Deliver(0, stale);
        service.Tick();

        Assert.AreEqual(50, state.Gems.Value, "늦은 응답의 상태는 적용된다(리비전이 더 높다)");
        Assert.AreEqual(kit.Clock.UtcNowMilliseconds, service.Clock.EstimateNowMilliseconds(), "서버 시각 추정은 뒤로 가지 않고 그대로 흐른다");
    }

    // 마지막으로 요청을 끝낸 응답이 기준이라, 서버 시계가 뒤로 가도 다음 응답에서 따라간다(가짜 서버의 시계는 기기 시계다).
    [Test]
    public void ServerClockGoingBack_IsFollowedOnTheNextResponse()
    {
        FakeGameServer fake = kit.NewServer(TestServer.Instant);
        ServerCommandService service = kit.NewService(fake, kit.NewState());
        service.RefreshState();
        service.Tick();

        kit.Clock.UtcNowMilliseconds -= 3_600_000;
        Assert.Greater(service.Clock.EstimateNowMilliseconds(), kit.Clock.UtcNowMilliseconds, "아직 옛 시각으로 추정한다");

        service.RefreshState();
        service.Tick();
        Assert.AreEqual(kit.Clock.UtcNowMilliseconds, service.Clock.EstimateNowMilliseconds());
    }

    [Test]
    public void InvalidSettings_AreRefused_AndTheDefaultFitsBeforeTheInputBlockerWarning()
    {
        var errors = new List<string>();
        ServerCommandSettings.Default.CollectErrors(errors, InputBlocker.WarningSeconds);
        CollectionAssert.IsEmpty(errors);

        new ServerCommandSettings(4d, 1, 2.5d).CollectErrors(errors, InputBlocker.WarningSeconds); // 10.5초
        Assert.AreEqual(1, errors.Count);
        new ServerCommandSettings(4d, 1, 2d).CollectErrors(errors, 10d); // 정확히 10초도 안 된다
        Assert.AreEqual(2, errors.Count);

        Assert.Throws<ArgumentException>(() => new ServerCommandService(kit.NewServer(), kit.NewState(), new ServerCommandSettings(0d, 1, 0d), () => kit.Now));
        Assert.Throws<ArgumentException>(() => new ServerCommandService(kit.NewServer(), kit.NewState(), new ServerCommandSettings(1d, -1, 0d), () => kit.Now));
    }

    // ── 무작위 장시간 ──

    // 시드마다 무작위 지연·유실·오프라인·명령·포기·다시 시도·프레임 길이. 서버 시각도 흘러 무료 보석이 열린다.
    // 불변식: (1) 서버 보석 = 처음 지급 + 받은 무료 보석 − 처리된 요청 ID마다 비용, 같은 요청 ID는 한 번만 처리된다
    //         (2) 클라이언트 리비전은 이번 실행에서 줄지 않는다 (3) 모든 명령이 상한 시간 안에 끝난다
    //         (4) 끝에 통신을 고치고 조회하면 클라이언트 = 서버
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(17)]
    [TestCase(123)]
    [TestCase(2026)]
    public void RandomLongRun_KeepsTheLedger_AndEveryCallEnds(int seed)
    {
        var random = new System.Random(seed);
        kit.Rules = new FakeServerRules(initialGems: 6000, freeGemAmount: 300, freeGemIntervalMilliseconds: 20_000);
        FakeGameServer fake = kit.NewServer(TestServer.Instant, seed);
        ServerOwnedState state = kit.NewState();
        ServerCommandService service = kit.NewService(fake, state);

        var processedIds = new HashSet<string>();
        long expectedGems = 6000;
        fake.Committed.Subscribe(c =>
        {
            Assert.IsNotNull(c.Request);
            Assert.IsTrue(processedIds.Add(c.Request.requestId), $"요청 ID {c.Request.requestId}가 두 번 처리됐다");
            if (c.Request.kind == ServerRequestKind.Gacha) expectedGems -= kit.Products.GetById(c.Request.ProductId()).GemCost;
            if (c.Request.kind == ServerRequestKind.ClaimFreeGems) expectedGems += c.Response.GemsReceived();
        });

        long highest = long.MinValue;
        bool received = false;
        state.Revision.Subscribe(r =>
        {
            if (!state.HasData.Value) return;
            if (received) Assert.GreaterOrEqual(r, highest, "클라이언트 리비전이 줄었다");
            received = true;
            highest = Math.Max(highest, r);
        });

        var open = new List<(Func<bool> done, double startedAt)>();
        ServerCall<GachaReward> lastGacha = null;
        ServerCall<long> lastFree = null;
        double maxStep = 0.3;
        double bound = Settings.MaxWaitSeconds + (Settings.AutoRetries + 1) * maxStep + 1e-9;

        for (int frame = 0; frame < 6000; frame++)
        {
            if (random.Next(40) == 0)
            {
                fake.Network = new NetworkSimulation(
                    latencySeconds: random.Next(4) == 0 ? random.NextDouble() * 8d : random.NextDouble() * 1.5d,
                    requestLossRate: random.Next(3) == 0 ? random.NextDouble() : 0d,
                    responseLossRate: random.Next(3) == 0 ? random.NextDouble() : 0d,
                    offline: random.Next(10) == 0);
            }

            switch (random.Next(12))
            {
                case 0:
                case 1:
                    lastGacha = service.Gacha(random.Next(4) == 0 ? 2 : (random.Next(20) == 0 ? 404 : 1));
                    open.Add((() => lastGacha.IsCompleted, kit.Now));
                    break;
                case 2:
                    lastFree = service.ClaimFreeGems();
                    open.Add((() => lastFree.IsCompleted, kit.Now));
                    break;
                case 3:
                    ServerCall<long> query = service.RefreshState();
                    open.Add((() => query.IsCompleted, kit.Now));
                    break;
                case 4:
                    if (service.HasUnresolved && lastGacha != null && lastGacha.IsCompleted && lastGacha.Result.IsUnknown && !service.IsBusy)
                    {
                        // false = 마지막 미해결이 무료 보석이었다
                        if (service.TryRetry(lastGacha, out ServerCall<GachaReward> retry))
                        {
                            lastGacha = retry;
                            open.Add((() => retry.IsCompleted, kit.Now));
                        }
                    }
                    break;
                case 5:
                    if (lastFree != null) service.Abandon(lastFree);
                    if (lastGacha != null) service.Abandon(lastGacha);
                    break;
            }

            kit.Advance(0.01 + random.NextDouble() * (maxStep - 0.01));
            service.Tick();

            foreach (var o in open)
                if (!o.done()) Assert.LessOrEqual(kit.Now - o.startedAt, bound, "상한 시간 안에 끝나지 않은 명령");
            open.RemoveAll(o => o.done());
        }

        // 남은 것을 끝낸다: 통신을 고치고 기다린 뒤 조회.
        fake.Network = TestServer.Instant;
        double until = kit.Now + bound + 1;
        kit.RunUntil(service, until, step: 0.1);
        Assert.IsTrue(open.All(o => o.done()));
        ServerCall<long> final = service.RefreshState();
        kit.RunUntil(service, until + 1, step: 0.1);
        Assert.AreEqual(CommandStatus.Success, final.Result.Status);

        ServerStateData server = fake.CreateSnapshot();
        Assert.AreEqual(expectedGems, server.gems, "서버 보석 장부");
        Assert.GreaterOrEqual(server.gems, 0);
        Assert.AreEqual(JsonUtility.ToJson(server), JsonUtility.ToJson(state.CreateSnapshot()), "클라이언트 = 서버");
        Assert.Greater(processedIds.Count, 20, "명령이 실제로 처리됐다");
    }

}
