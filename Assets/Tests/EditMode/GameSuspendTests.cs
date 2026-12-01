using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

// 멈춤은 게임의 상태다(docs/SERVER_DESIGN.md 8-22).
// - 멈춘 동안 고정 단계가 돌지 않고, 이어 갈 때 따라잡지 않는다. 멈춘 프레임이 끼어도 시뮬레이션 시각의 일은 같다.
// - 전환 페이드는 "전환 중이고 멈추지 않았을 때"만 입력 차단을 쥔다.
// - 조합(불변식): 서버에 닿지 못해 게임이 멈춘 동안에는 게임 쪽(시뮬레이션 시간으로 풀리는) 입력 차단이 없다.
//   전환 시간·재시도 설정·프레임률이 무엇이든 성립해야 한다(값이 우연히 맞아 비껴가는 것이 아니라 구조로).
//   실행기(GameRunner.Update)와 같은 순서로 진짜 저장소·명령 서비스·가짜 서버·SaveSyncGuard·InputBlocker·FadeController를 돌린다.
[TestFixture]
public class GameSuspendTests
{
    private const double Frame = 1d / 60d;

    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created)
        {
            if (o != null) Object.DestroyImmediate(o);
        }
        created.Clear();
    }

    private T Track<T>(T o) where T : Object
    {
        created.Add(o);
        return o;
    }

    private InputBlocker NewBlocker()
    {
        GameObject root = Track(new GameObject("UIRootForTest", typeof(RectTransform), typeof(Canvas)));
        return new InputBlocker(root.transform, TestUISettings.SpinnerDelaySeconds);
    }

    private FadeController NewFade(InputBlocker blocker, Game game)
    {
        FadeController fade = Track(new GameObject("FadeForTest")).AddComponent<FadeController>();
        fade.Initialize(blocker, game.Flow, game.Suspended);
        return fade;
    }

    // ── 게임 ──

    [Test]
    public void Suspended_RunsNoSteps_AndResumingDoesNotCatchUp()
    {
        var headless = new HeadlessGame(new PlayerSaveData(), challengeBosses: false, record: false);
        Game game = headless.Game;
        headless.RunUntil(1.0, _ => Frame);
        double before = headless.Now;
        float alpha = game.RenderAlpha;

        Assert.IsFalse(game.Suspended.Value);
        game.Suspend();
        Assert.IsTrue(game.Suspended.Value);
        for (int i = 0; i < 100; i++) Assert.AreEqual(0, game.Advance(0.1), "멈춘 동안은 단계를 돌리지 않는다");
        Assert.AreEqual(before, headless.Now, "시뮬레이션 시각이 그대로다");
        Assert.AreEqual(alpha, game.RenderAlpha, "보간 비율도 그대로다(그림이 움직이지 않는다)");

        game.Resume();
        Assert.IsFalse(game.Suspended.Value);
        int steps = game.Advance(0.1);
        Assert.Greater(steps, 0);
        Assert.LessOrEqual(steps, 6, "멈춘 10초를 한꺼번에 따라잡지 않는다(그 프레임의 시간만)");
        game.Dispose();
    }

    [Test]
    public void SuspendedFrames_DoNotChangeWhatHappensInSimulationTime()
    {
        const double until = 20.0;
        var straight = new HeadlessGame(new PlayerSaveData(), challengeBosses: true);
        straight.RunUntil(until, _ => Frame);

        var paused = new HeadlessGame(new PlayerSaveData(), challengeBosses: true);
        for (int frame = 0; paused.Now < until; frame++)
        {
            if (frame % 7 == 3)
            {
                paused.Game.Suspend();
                for (int i = 0; i < 5; i++) paused.Game.Advance(0.25);
                paused.Game.Resume();
            }
            paused.Game.Advance(Frame);
        }

        string expected = straight.LogBefore(until);
        Assert.IsNotEmpty(expected, "비교할 기록이 있다(피해·처치)");
        Assert.AreEqual(expected, paused.LogBefore(until), "멈춘 프레임이 끼어도 같은 시뮬레이션 시각에 같은 일이 일어난다");
        straight.Game.Dispose();
        paused.Game.Dispose();
    }

    // ── 전환 페이드의 입력 차단 ──

    [Test]
    public void Fade_HoldsInput_OnlyWhileTransitioningAndNotSuspended()
    {
        var headless = new HeadlessGame(new PlayerSaveData(), challengeBosses: false, record: false);
        Game game = headless.Game;
        headless.RunUntil(1.0, _ => Frame);
        InputBlocker blocker = NewBlocker();
        NewFade(blocker, game);
        Assert.IsFalse(blocker.IsBlocked.Value, "전환 중이 아니다");

        Assert.AreEqual(RestartResult.Accepted, game.Flow.RestartAt(game.Flow.CurrentStageNumber.Value));
        for (int i = 0; i < 10 && game.Flow.Phase.Value != FlowPhase.Transition; i++) game.Advance(Frame);
        Assert.AreEqual(FlowPhase.Transition, game.Flow.Phase.Value);
        Assert.IsTrue(blocker.IsBlocked.Value, "전환 중에는 입력을 막는다");

        game.Suspend();
        Assert.IsFalse(blocker.IsBlocked.Value, "멈춘 동안은 쥐지 않는다(멈춘 이유를 묻는 창을 눌러야 한다)");
        for (int i = 0; i < 600; i++) game.Advance(Frame);
        Assert.AreEqual(FlowPhase.Transition, game.Flow.Phase.Value, "멈춘 동안 전환은 끝나지 않는다");
        Assert.IsFalse(blocker.IsBlocked.Value);

        game.Resume();
        Assert.IsTrue(blocker.IsBlocked.Value, "이어 가면 전환의 남은 동안 다시 막는다");
        for (int i = 0; i < 600 && game.Flow.Phase.Value == FlowPhase.Transition; i++) game.Advance(Frame);
        Assert.AreNotEqual(FlowPhase.Transition, game.Flow.Phase.Value);
        Assert.IsFalse(blocker.IsBlocked.Value, "전환이 끝나면 푼다");

        // 전환 밖에서 멈췄다 이어 가도 쥐지 않는다.
        game.Suspend();
        game.Resume();
        Assert.IsFalse(blocker.IsBlocked.Value);
        game.Dispose();
    }

    // ── 정렬: 시스템 창은 페이드 위 ──

    [Test]
    public void SystemWindows_SitAboveTheFade_AndTheFadeAboveTheGameScreen()
    {
        int fade = UISort.FadeOrder;
        Assert.Greater(fade, (int)UISortBand.Toast, "페이드는 토스트를 덮는다");
        Assert.Greater(fade, UISort.WindowOrder(UISortBand.Popup, 99) + 8, "페이드는 가장 높은 팝업의 가장 높은 칸보다 위다");

        int lowestSystemWindow = UISort.WindowOrder(UISortBand.System, 0);
        Assert.Greater(UISort.DimOrder(lowestSystemWindow), fade, "시스템 창과 그 딤은 페이드 위다(멈춘 어두운 화면 위에서 보이고 눌린다)");
        Assert.Greater(UISort.InputBlockOrder, UISort.WindowOrder(UISortBand.System, 98) + 8, "입력 차단은 모든 시스템 창 위다");
    }

    // ── 조합: 멈춘 동안 게임 쪽 입력 차단이 없다 ──

    private sealed class GameProgress : IProgressAccess
    {
        private readonly Game game;
        public GameProgress(Game game) { this.game = game; }
        public PlayerSaveData CurrentProgress() => game.CreateSaveData();
        public SnapshotLoad TryRestore(PlayerSaveData save, out string error) => game.LoadSnapshot(save, out error);
        public void NotifyRestored(SaveReplaceReason reason) { }
    }

    // (전환 시간, 자동 재시도, 재시도 간격, 프레임률, 올리기를 전환보다 먼저 보내는가)
    private static IEnumerable<TestCaseData> SuspendCases()
    {
        double[] durations = { 0.0, 0.02, 1.0, 3.0, 30.0 };
        (int retries, double interval)[] settings = { (1, 0.5), (0, 0.5), (1, 0.0), (1, 0.2) };
        int[] frameRates = { 30, 120 };
        foreach (double duration in durations)
        {
            foreach ((int retries, double interval) in settings)
            {
                foreach (int fps in frameRates)
                {
                    // 스테이지 입장(전환 가운데)의 저장이 실패하는 경우와, 그보다 먼저 보낸 올리기가 전환 앞 절반에서 실패하는 경우.
                    yield return new TestCaseData(duration, retries, interval, fps, false)
                        .SetName($"StageEntryUploadFails(전환 {duration}초, 재시도 {retries}번·{interval}초, {fps}fps)");
                    yield return new TestCaseData(duration, retries, interval, fps, true)
                        .SetName($"EarlierUploadFails(전환 {duration}초, 재시도 {retries}번·{interval}초, {fps}fps)");
                }
            }
        }
    }

    [TestCaseSource(nameof(SuspendCases))]
    public void WhileTheGuardHasSuspendedTheGame_NothingOnTheGameSideHoldsInput(double transitionDuration, int autoRetries, double retryInterval,
        int fps, bool uploadBeforeTransition)
    {
        // 실제 데이터 한 벌에서 전환 시간만 바꾼다(엑셀의 값만 바뀐 것과 같다).
        var errors = new List<string>();
        GameTables real = HeadlessGame.Load<GameDataAssets>().Prepare(errors);
        Assert.IsNotNull(real, string.Join("\n", errors));
        BalanceDatabase balance = Track(TestTables.Balance(transitionDuration: transitionDuration));
        var data = new GameData(new GameTables(real.PlayerStats, real.Upgrades, real.Monsters, real.Stages, real.Skills, real.Characters, real.Unlocks,
            real.Equipment, real.Gacha, balance, real.ServerRules, real.Texts));

        using (var kit = new TestServer())
        {
            FakeGameServer fake = kit.NewServer(TestServer.Instant);
            var state = new ServerOwnedState(data.Equipment);
            ServerCommandService service = kit.NewService(fake, state, new ServerCommandSettings(3d, autoRetries, retryInterval));
            ServerCall<AccountSnapshot> account = service.LoadAccount();
            service.Tick();
            Assert.IsTrue(account.IsCompleted && account.Result.IsSuccess, "계정 받기");

            GameStart start = Game.TryCreate(data, new PlayerSaveData(), state, new GameOptions(1));
            Assert.IsTrue(start.Succeeded, start.Error.ToString());
            Game game = start.Game;
            InputBlocker blocker = NewBlocker();
            NewFade(blocker, game);

            var storage = new ServerSaveStorage(service, new GameProgress(game), () => kit.Now, 30d, new PlayerSaveData(), false,
                account.Result.Value.SaveNumber);
            game.SaveRequested.Subscribe(_ => storage.Save(game.CreateSaveData()));

            Action<WindowResult<SaveRecovery>> promptClosed = null;
            int prompts = 0;
            using (new SaveSyncGuard(storage.SyncReported, () => storage.StopReason, storage.RetryNow,
                       (args, onClosed) =>
                       {
                           prompts++;
                           promptClosed = onClosed;
                           return () => { };
                       },
                       game.Suspend, game.Resume, () => blocker.Acquire("서버에 다시 연결"), () => Assert.Fail("다시 시작하지 않는다")))
            {
                double dt = 1d / fps;
                void RunFrame()
                {
                    kit.Advance(dt);
                    service.Tick();
                    storage.Tick();
                    game.Advance(dt);
                }

                game.Begin();
                storage.RequestUpload(game.CreateSaveData());
                for (int i = 0; i < fps; i++) RunFrame();
                Assert.AreEqual(1, fake.SavedNumber, "시작한 진행도가 서버에 올라갔다");
                Assert.IsFalse(game.Suspended.Value);

                // 서버가 가진 것과 다른 진행도로 만들고(처치 보상과 같은 길) 연결을 끊은 뒤 스테이지를 다시 시작한다(전환).
                Assert.IsTrue(game.Session.GrantReward(GameNumber.FromDouble(10d), 0));
                fake.Network = TestServer.Instant.WithOffline(true);
                if (uploadBeforeTransition) storage.RequestUpload(game.CreateSaveData());
                Assert.AreEqual(RestartResult.Accepted, game.Flow.RestartAt(game.Flow.CurrentStageNumber.Value));

                int limit = (int)((transitionDuration + 10d) * fps);
                for (int i = 0; i < limit && !game.Suspended.Value; i++) RunFrame();
                Assert.IsTrue(game.Suspended.Value, "연결이 끊겨 게임이 멈췄다");
                Assert.AreEqual(1, prompts, "다시 시도 창이 떴다");
                Assert.IsFalse(blocker.IsBlocked.Value, $"멈춘 순간 입력을 쥔 것이 없다(흐름 {game.Flow.Phase.Value})");

                // 끊긴 채로 있는 동안에도 그대로다.
                FlowPhase frozen = game.Flow.Phase.Value;
                double frozenAt = game.Flow.Now;
                for (int i = 0; i < fps * 2; i++)
                {
                    RunFrame();
                    Assert.IsFalse(blocker.IsBlocked.Value, "멈춘 동안 입력을 쥔 것이 없다");
                }
                Assert.IsTrue(game.Suspended.Value);
                Assert.AreEqual(frozen, game.Flow.Phase.Value);
                Assert.AreEqual(frozenAt, game.Flow.Now, "멈춘 동안 시뮬레이션 시각이 흐르지 않는다");

                // 다시 연결하고 창의 "다시 시도"를 누른다: 결과까지 입력을 막고(다시 시도의 차단), 성공하면 이어 간다.
                fake.Network = TestServer.Instant;
                promptClosed(new WindowResult<SaveRecovery>(WindowStatus.Closed, SaveRecovery.Retry));
                for (int i = 0; i < fps * 5 && game.Suspended.Value; i++) RunFrame();
                Assert.IsFalse(game.Suspended.Value, "다시 연결돼 이어 간다");

                // 남은 전환이 끝나고 입력이 풀린다.
                limit = (int)((transitionDuration + 2d) * fps);
                for (int i = 0; i < limit && (game.Flow.Phase.Value == FlowPhase.Transition || blocker.IsBlocked.Value); i++) RunFrame();
                Assert.AreNotEqual(FlowPhase.Transition, game.Flow.Phase.Value, "전환이 끝났다");
                Assert.IsFalse(blocker.IsBlocked.Value);
                Assert.Greater(fake.SavedNumber, 1, "끊긴 동안의 진행도가 올라갔다");
            }

            game.Dispose();
            service.Dispose();
        }
    }
}
