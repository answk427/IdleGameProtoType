using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

// 서버 명령의 UI 규칙(docs/SERVER_DESIGN.md 8-9, 8-11): 모든 길에서 입력 차단이 풀린다(성공, 거절, 실패 → 취소, 실패 → 다시 → 성공,
// 기다리는 중 Presenter를 버림), 다시 시도는 같은 요청 ID, 거절 이유 → 문장, 성공은 토스트 없음, 확인창이 떠 있는 동안은 차단하지 않음.
[TestFixture]
public class ServerCommandFlowTests
{
    private FakeServerCommands commands;
    private FakeDialogs dialogs;
    private FakeToasts toasts;
    private FakeInputBlock block;
    private ServerCommandFlow flow;

    [SetUp]
    public void SetUp()
    {
        commands = new FakeServerCommands();
        dialogs = new FakeDialogs();
        toasts = new FakeToasts();
        block = new FakeInputBlock();
        flow = new ServerCommandFlow(commands, block.Acquire, dialogs, toasts, TestText.Real);
    }

    private Awaitable<CommandResult<GachaReward>> RunGacha() => flow.Run("Gacha", () => commands.Gacha(1));

    private static bool IsDone<T>(Awaitable<T> a) => a.GetAwaiter().IsCompleted;
    private static T ResultOf<T>(Awaitable<T> a)
    {
        Assert.IsTrue(IsDone(a), "흐름이 아직 끝나지 않았다");
        return a.GetAwaiter().GetResult();
    }

    private static GachaReward Reward() => new GachaReward(1, new[] { new GachaPull(3, true) });

    [Test]
    public void Success_BlocksWhileWaiting_ThenReleases_WithoutToast()
    {
        var run = RunGacha();
        Assert.AreEqual(1, block.Active, "결과를 기다리는 동안 막는다");
        CollectionAssert.AreEqual(new[] { "Server:Gacha" }, block.Reasons);
        Assert.IsTrue(flow.IsRunning);

        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Success(Reward()));

        Assert.AreEqual(CommandStatus.Success, ResultOf(run).Status);
        Assert.AreEqual(0, block.Active);
        CollectionAssert.IsEmpty(toasts.Shown, "성공은 알리지 않는다");
        Assert.IsFalse(dialogs.IsOpen);
        Assert.IsFalse(flow.IsRunning);
    }

    [TestCase(ServerRejectReason.NotEnoughGems, "보석이 부족합니다")]
    [TestCase(ServerRejectReason.NotReady, "아직 받을 수 없습니다")]
    [TestCase(ServerRejectReason.UnknownProduct, "판매하지 않는 상품입니다")]
    [TestCase(ServerRejectReason.ServerError, "서버 오류가 발생했습니다")]
    [TestCase(ServerRejectReason.Unavailable, "서버 점검 중입니다. 잠시 후 다시 시도해 주세요")]
    [TestCase(ServerRejectReason.RequestMismatch, "서버 오류가 발생했습니다")]
    public void Rejected_ShowsTheReason_AndReleases(ServerRejectReason reason, string message)
    {
        var run = RunGacha();
        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Rejected(reason));

        Assert.AreEqual(CommandStatus.Rejected, ResultOf(run).Status);
        CollectionAssert.AreEqual(new[] { message }, toasts.Shown);
        Assert.AreEqual(0, block.Active);
        Assert.IsFalse(dialogs.IsOpen);
    }

    [TestCase(CommandStatus.Timeout, "서버 응답이 없습니다")]
    [TestCase(CommandStatus.NetworkError, "서버에 연결할 수 없습니다")]
    public void Unknown_ThenCancel_AbandonsAndTellsThatItWillSync(CommandStatus status, string title)
    {
        var run = RunGacha();
        string id = commands.LastGacha.RequestId;
        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Failed(status));

        Assert.IsTrue(dialogs.IsOpen);
        Assert.AreEqual(0, block.Active, "확인창이 떠 있는 동안은 막지 않는다(확인창이 모달이다)");
        Assert.AreEqual(title, dialogs.Asked[0].Title);
        Assert.AreEqual("결과를 확인하지 못했습니다. 다시 시도할까요?", dialogs.Asked[0].Message);
        Assert.AreEqual("다시 시도", dialogs.Asked[0].ConfirmLabel);
        Assert.AreEqual("취소", dialogs.Asked[0].CancelLabel);
        Assert.IsFalse(IsDone(run));

        dialogs.Answer(false); // 취소(뒤로가기·바깥 터치도 false)

        Assert.AreEqual(status, ResultOf(run).Status);
        CollectionAssert.Contains(commands.Log, "Abandon:" + id);
        CollectionAssert.AreEqual(new[] { "연결되면 결과가 반영됩니다" }, toasts.Shown);
        Assert.AreEqual(0, block.Active);
    }

    [Test]
    public void Unknown_ThenRetry_UsesTheSameRequestId_AndBlocksAgain()
    {
        var run = RunGacha();
        string id = commands.LastGacha.RequestId;
        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Failed(CommandStatus.Timeout));
        dialogs.Answer(true);

        CollectionAssert.Contains(commands.Log, "Retry:" + id);
        Assert.AreEqual(id, commands.LastGacha.RequestId, "다시 시도는 같은 요청 ID");
        Assert.AreEqual(1, block.Active, "다시 기다리는 동안 막는다");
        Assert.IsFalse(IsDone(run));

        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Success(Reward()));
        Assert.AreEqual(CommandStatus.Success, ResultOf(run).Status);
        Assert.AreEqual(0, block.Active);
        CollectionAssert.IsEmpty(toasts.Shown);
        Assert.AreEqual(2, block.Reasons.Count);
    }

    [Test]
    public void DisposedWhileWaiting_ReleasesAtOnce_AndSaysNothingLater()
    {
        var run = RunGacha();
        flow.Dispose();
        Assert.AreEqual(0, block.Active, "Presenter가 버려지면 차단을 푼다");

        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Rejected(ServerRejectReason.NotEnoughGems));
        Assert.AreEqual(CommandStatus.Rejected, ResultOf(run).Status);
        CollectionAssert.IsEmpty(toasts.Shown);
        Assert.AreEqual(0, block.Active);
    }

    // 결과를 모르는 채 버려졌으면 묻지 않고 포기한다(상태 조회로 맞는다).
    [Test]
    public void DisposedWhileWaiting_UnknownResult_AbandonsWithoutAsking()
    {
        var run = RunGacha();
        string id = commands.LastGacha.RequestId;
        flow.Dispose();
        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Failed(CommandStatus.Timeout));

        Assert.IsTrue(IsDone(run));
        Assert.IsFalse(dialogs.IsOpen);
        CollectionAssert.Contains(commands.Log, "Abandon:" + id);
        CollectionAssert.IsEmpty(toasts.Shown);
    }

    [Test]
    public void DisposedWhileTheDialogIsOpen_AbandonsWithoutToast()
    {
        var run = RunGacha();
        string id = commands.LastGacha.RequestId;
        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Failed(CommandStatus.Timeout));
        flow.Dispose();

        Assert.IsFalse(dialogs.IsOpen, "묻던 화면이 사라지면 확인창도 거둔다(취소)");
        Assert.IsTrue(IsDone(run));
        CollectionAssert.Contains(commands.Log, "Abandon:" + id);
        CollectionAssert.IsEmpty(toasts.Shown);
        Assert.AreEqual(0, block.Active);
    }

    [Test]
    public void BusyService_DoesNothing()
    {
        var busy = new ServerCall<GachaReward>(null);
        busy.Complete(CommandResult<GachaReward>.Failed(CommandStatus.Busy));
        var run = flow.Run("Gacha", () => busy);

        Assert.AreEqual(CommandStatus.Busy, ResultOf(run).Status);
        CollectionAssert.IsEmpty(block.Reasons, "막지 않는다");
        CollectionAssert.IsEmpty(toasts.Shown);
        Assert.IsFalse(dialogs.IsOpen);
    }

    [Test]
    public void SecondRun_WhileRunning_IsBusy_AndDoesNotStartTheCommand()
    {
        RunGacha();
        int before = commands.Log.Count;
        var second = flow.Run("FreeGems", commands.ClaimFreeGems);

        Assert.AreEqual(CommandStatus.Busy, ResultOf(second).Status);
        Assert.AreEqual(before, commands.Log.Count);
        Assert.AreEqual(1, block.Active);
    }

    [Test]
    public void RetryRefusedByTheService_EndsWithThePendingMessage()
    {
        var refusing = new RefusingRetry(commands);
        flow = new ServerCommandFlow(refusing, block.Acquire, dialogs, toasts, TestText.Real);
        var run = flow.Run("Gacha", () => commands.Gacha(1));
        FakeServerCommands.Complete(commands.LastGacha, CommandResult<GachaReward>.Failed(CommandStatus.Timeout));
        dialogs.Answer(true);

        Assert.AreEqual(CommandStatus.Timeout, ResultOf(run).Status);
        CollectionAssert.AreEqual(new[] { "연결되면 결과가 반영됩니다" }, toasts.Shown);
        Assert.AreEqual(0, block.Active);
    }

    // 그 사이 다른 명령이 이 명령을 포기시킨 서비스(TryRetry가 받지 않는다).
    private sealed class RefusingRetry : IServerCommands
    {
        private readonly FakeServerCommands inner;
        public RefusingRetry(FakeServerCommands inner) { this.inner = inner; }
        public IReadOnlyReactiveProperty<ServerConnection> Connection => inner.Connection;
        public IReadOnlyReactiveProperty<bool> FreeGemReady => inner.FreeGemReady;
        public ServerClock Clock => inner.Clock;
        public bool IsBusy => inner.IsBusy;
        public ServerCall<GachaReward> Gacha(int productId) => inner.Gacha(productId);
        public ServerCall<long> ClaimFreeGems() => inner.ClaimFreeGems();
        public ServerCall<long> RefreshState() => inner.RefreshState();
        public bool TryRetry<T>(ServerCall<T> unknown, out ServerCall<T> retried)
        {
            retried = null;
            return false;
        }
        public bool Abandon<T>(ServerCall<T> unknown) => false;
    }
}
