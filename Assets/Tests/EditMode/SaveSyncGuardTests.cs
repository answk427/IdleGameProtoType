using System;
using System.Collections.Generic;
using NUnit.Framework;

// 실행 중 서버 연결을 지키는 쪽(docs/SERVER_DESIGN.md 8-21, SaveSyncGuard). 연결 상태를 손으로 알리며 규칙을 본다:
// 끊기면 멈추고 창(다시 시도), 다시 시도 = 바로 보내기 + 결과까지 입력 차단, 또 실패면 창을 다시, 성공이면 이어 감,
// 창이 떠 있는 동안 연결이 돌아오면 창을 닫고 이어 감, 올리기 멈춤은 다시 접속 창(끊김 창을 바꾼다), 다시 접속 = 다시 시작.
// 끝에서 끝까지: 진짜 저장소 + 명령 서비스 + 가짜 서버(오프라인 → 창 → 다시 연결 → 다시 시도 → 이어 감).
[TestFixture]
public class SaveSyncGuardTests
{
    private sealed class Prompt
    {
        public SaveErrorArgs Args;
        public Action<WindowResult<SaveRecovery>> OnClosed;
        public bool ClosedFromOutside;
        public void Choose(SaveRecovery recovery) => OnClosed(new WindowResult<SaveRecovery>(WindowStatus.Closed, recovery));
    }

    private Subject<SaveSync> reported;
    private List<Prompt> prompts;
    private List<string> calls;
    private int blocks, unblocks;
    private bool retryResult;
    private string stopReason;
    private SaveSyncGuard guard;

    [SetUp]
    public void SetUp()
    {
        reported = new Subject<SaveSync>();
        prompts = new List<Prompt>();
        calls = new List<string>();
        blocks = unblocks = 0;
        retryResult = true;
        stopReason = "서버의 세이브를 읽지 못했습니다";
        guard = new SaveSyncGuard(reported, () => stopReason, () => { calls.Add("retry"); return retryResult; }, Open,
            () => calls.Add("suspend"), () => calls.Add("resume"), Block, () => calls.Add("restart"));
    }

    [TearDown]
    public void TearDown() => guard.Dispose();

    private Action Open(SaveErrorArgs args, Action<WindowResult<SaveRecovery>> onClosed)
    {
        var prompt = new Prompt { Args = args, OnClosed = onClosed };
        prompts.Add(prompt);
        return () =>
        {
            prompt.ClosedFromOutside = true;
            onClosed(new WindowResult<SaveRecovery>(WindowStatus.Dismissed, default));
        };
    }

    private IDisposable Block()
    {
        blocks++;
        return new Lease(() => unblocks++);
    }

    private sealed class Lease : IDisposable
    {
        private Action release;
        public Lease(Action release) => this.release = release;
        public void Dispose()
        {
            release?.Invoke();
            release = null;
        }
    }

    private Prompt Last => prompts[prompts.Count - 1];

    [TestCase(SaveSync.Offline, SaveProblem.ServerOffline)]
    [TestCase(SaveSync.Timeout, SaveProblem.ServerTimeout)]
    [TestCase(SaveSync.Unavailable, SaveProblem.ServerUnavailable)]
    public void ADisconnect_SuspendsAndAsks_RetryOrQuit(SaveSync state, SaveProblem problem)
    {
        reported.OnNext(state);

        CollectionAssert.AreEqual(new[] { "suspend" }, calls);
        Assert.IsTrue(guard.IsActive);
        Assert.AreEqual(1, prompts.Count);
        Assert.AreEqual(problem, Last.Args.Problem);
        Assert.AreEqual(SaveErrorPhase.Running, Last.Args.Phase);
        CollectionAssert.AreEqual(new[] { SaveRecovery.Retry }, Last.Args.Recoveries);
    }

    [Test]
    public void Ok_WhenNothingIsWrong_DoesNothing()
    {
        reported.OnNext(SaveSync.Ok);
        CollectionAssert.IsEmpty(calls);
        CollectionAssert.IsEmpty(prompts);
    }

    [Test]
    public void Retry_SendsAtOnce_BlocksInput_ThenResumesOnSuccess()
    {
        reported.OnNext(SaveSync.Offline);
        Last.Choose(SaveRecovery.Retry);

        CollectionAssert.AreEqual(new[] { "suspend", "retry" }, calls);
        Assert.AreEqual(1, blocks, "결과까지 입력을 막는다");
        Assert.IsTrue(guard.IsActive, "아직 멈춘 채다");

        reported.OnNext(SaveSync.Ok);
        CollectionAssert.AreEqual(new[] { "suspend", "retry", "resume" }, calls);
        Assert.AreEqual(1, unblocks);
        Assert.IsFalse(guard.IsActive);
        Assert.AreEqual(1, prompts.Count, "창을 다시 열지 않았다");
    }

    [Test]
    public void Retry_ThatFailsAgain_AsksAgain()
    {
        reported.OnNext(SaveSync.Offline);
        Last.Choose(SaveRecovery.Retry);
        reported.OnNext(SaveSync.Timeout);

        Assert.AreEqual(2, prompts.Count, "다시 묻는다");
        Assert.AreEqual(SaveProblem.ServerTimeout, Last.Args.Problem, "이번 실패의 이유로");
        Assert.AreEqual(1, unblocks, "입력 차단은 풀었다");
        CollectionAssert.AreEqual(new[] { "suspend", "retry" }, calls, "멈춘 채(다시 멈추지 않는다)");
    }

    [Test]
    public void Retry_WithNothingToSend_Resumes()
    {
        retryResult = false;
        reported.OnNext(SaveSync.Offline);
        Last.Choose(SaveRecovery.Retry);

        CollectionAssert.AreEqual(new[] { "suspend", "retry", "resume" }, calls, "서버에 올리지 못한 진행도가 없다");
        Assert.AreEqual(0, blocks);
        Assert.IsFalse(guard.IsActive);
    }

    [Test]
    public void TheAutomaticRetryFailingWhileTheWindowIsOpen_KeepsTheSameWindow()
    {
        reported.OnNext(SaveSync.Offline);
        reported.OnNext(SaveSync.Offline);
        reported.OnNext(SaveSync.Unavailable);
        Assert.AreEqual(1, prompts.Count);
        Assert.IsFalse(Last.ClosedFromOutside);
    }

    [Test]
    public void TheConnectionComingBackWhileTheWindowIsOpen_ClosesItAndResumes()
    {
        reported.OnNext(SaveSync.Offline);
        reported.OnNext(SaveSync.Ok); // 간격의 자동 재시도가 성공했다

        Assert.IsTrue(Last.ClosedFromOutside, "창을 닫았다");
        CollectionAssert.AreEqual(new[] { "suspend", "resume" }, calls);
        Assert.IsFalse(guard.IsActive);

        reported.OnNext(SaveSync.Offline); // 다시 끊기면 다시 묻는다
        Assert.AreEqual(2, prompts.Count);
        CollectionAssert.AreEqual(new[] { "suspend", "resume", "suspend" }, calls);
    }

    [Test]
    public void Stopped_AsksToReconnect_WithTheReason_AndReconnectRestarts()
    {
        reported.OnNext(SaveSync.Stopped);

        Assert.AreEqual(SaveProblem.SyncStopped, Last.Args.Problem);
        Assert.AreEqual(stopReason, Last.Args.Detail);
        CollectionAssert.AreEqual(new[] { SaveRecovery.Reconnect }, Last.Args.Recoveries);

        Last.Choose(SaveRecovery.Reconnect);
        CollectionAssert.AreEqual(new[] { "suspend", "restart" }, calls, "멈춘 채로 다시 시작한다(이어 가지 않는다)");
    }

    [Test]
    public void Stopped_WhileTheDisconnectWindowIsOpen_ReplacesIt()
    {
        reported.OnNext(SaveSync.Offline);
        Prompt first = Last;
        reported.OnNext(SaveSync.Stopped);

        Assert.IsTrue(first.ClosedFromOutside, "끊김 창은 닫았다");
        Assert.AreEqual(2, prompts.Count);
        Assert.AreEqual(SaveProblem.SyncStopped, Last.Args.Problem);
        CollectionAssert.AreEqual(new[] { "suspend" }, calls, "닫은 창의 결과로 다시 시도하거나 이어 가지 않는다");
    }

    [Test]
    public void Stopped_WhileRetrying_AsksToReconnect()
    {
        reported.OnNext(SaveSync.Offline);
        Last.Choose(SaveRecovery.Retry);
        reported.OnNext(SaveSync.Stopped);

        Assert.AreEqual(SaveProblem.SyncStopped, Last.Args.Problem);
        Assert.AreEqual(1, unblocks);
    }

    [TestCase(WindowStatus.Failed)]
    [TestCase(WindowStatus.Cancelled)]
    public void AWindowThatCouldNotOpenOrWasTornDown_StaysSuspended(WindowStatus status)
    {
        reported.OnNext(SaveSync.Offline);
        Last.OnClosed(new WindowResult<SaveRecovery>(status, default));

        CollectionAssert.AreEqual(new[] { "suspend" }, calls, "이어 가지 않는다(올리지 못한 진행도가 쌓인다)");
        Assert.IsTrue(guard.IsActive);
    }

    [Test]
    public void AfterDispose_NothingHappens()
    {
        reported.OnNext(SaveSync.Offline);
        Last.Choose(SaveRecovery.Retry);
        guard.Dispose();
        Assert.AreEqual(1, unblocks, "입력 차단을 풀었다");

        reported.OnNext(SaveSync.Ok);
        reported.OnNext(SaveSync.Stopped);
        CollectionAssert.AreEqual(new[] { "suspend", "retry" }, calls);
        Assert.AreEqual(1, prompts.Count);
    }

    // ── 끝에서 끝까지 ──

    [Test]
    public void EndToEnd_GoingOffline_Suspends_AndRetryAfterReconnectingResumes()
    {
        using (var kit = new TestServer())
        {
            FakeGameServer server = kit.NewServer(TestServer.Latency(0.1));
            ServerCommandService service = kit.NewService(server, kit.NewState());
            var progress = new FakeProgressAccess();
            var storage = new ServerSaveStorage(service, progress, () => kit.Now, 30d, new PlayerSaveData(), false, 0);
            bool suspended = false;
            var opened = new List<Prompt>();
            using (var endToEnd = new SaveSyncGuard(storage.SyncReported, () => storage.StopReason, storage.RetryNow,
                       (args, onClosed) =>
                       {
                           var p = new Prompt { Args = args, OnClosed = onClosed };
                           opened.Add(p);
                           return () => { p.ClosedFromOutside = true; onClosed(new WindowResult<SaveRecovery>(WindowStatus.Dismissed, default)); };
                       },
                       () => suspended = true, () => suspended = false, () => new Lease(null), () => Assert.Fail("다시 시작하지 않는다")))
            {
                void Run(double seconds)
                {
                    double until = kit.Now + seconds;
                    while (kit.Now < until)
                    {
                        kit.Advance(0.02);
                        service.Tick();
                        storage.Tick();
                    }
                }

                storage.RequestUpload(new PlayerSaveData());
                Run(1);
                Assert.AreEqual(1, server.SavedNumber);

                server.Network = new NetworkSimulation(0.1, 0d, 0d, true); // 오프라인
                storage.Save(new PlayerSaveData { gold = 10 });
                Run(10);
                Assert.IsTrue(suspended, "연결이 끊겨 멈췄다");
                Assert.AreEqual(1, opened.Count);
                Assert.AreEqual(SaveProblem.ServerOffline, opened[0].Args.Problem);

                opened[0].Choose(SaveRecovery.Retry); // 아직 오프라인
                Run(10);
                Assert.AreEqual(2, opened.Count, "또 실패해 다시 물었다");
                Assert.IsTrue(suspended);

                server.Network = TestServer.Latency(0.1);
                opened[1].Choose(SaveRecovery.Retry);
                Run(1);
                Assert.IsFalse(suspended, "다시 연결돼 이어 간다");
                Assert.AreEqual(2, server.SavedNumber, "끊긴 동안의 진행도가 올라갔다");
                Assert.AreEqual(2, opened.Count);
            }
            service.Dispose();
        }
    }
}
