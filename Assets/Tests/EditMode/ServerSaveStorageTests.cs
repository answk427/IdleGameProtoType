using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 세이브 저장소(docs/SERVER_DESIGN.md 8-20: 세이브는 서버에만). 서버 없이 올리기 줄을 손으로 끝내며 규칙을 본다:
// 저장 계기는 다음 Tick에 바로 보낸다, 보내는 중에는 기다렸다가 가장 최근 것 하나, 간격마다 진행도가 바뀌었으면 올린다, 서버가 가진 것과
// 같으면 보내지 않는다, 실패·모름은 간격 뒤에 다시(새 세이브가 있으면 새 것), 서버가 읽을 수 없다고 한 진행도는 다시 보내지 않는다,
// Flush는 서버에 닿게 하고(보내는 중인 것을 먼저 끝냄) 마지막 진행도를 보낸다.
// 진행도를 받지 않으면(8-18): 되돌리기 → 올릴 것 비우기 → 안내, 그동안 올리지 않음, 전환 중이면 다시, 읽을 수 없는 세이브·게임이 받지 않음은
// 되돌리지 않고 이번 실행의 올리기를 멈춤, 되돌리기는 Tick에서만.
// 기준 번호(8-19): 서버가 준 번호에서 시작, 보낼 때 싣는다(올리는 중에 저장한 것은 받아진 번호로), 받으면·바꾸면 그 번호.
// 충돌: 자기가 올린 것(결과를 모른 올리기, 시작한 진행도)이면 그 번호로 이어 감, 그 밖은 다른 기기라 서버의 진행도로 바꾸고 안내(8-20).
[TestFixture]
public class ServerSaveStorageTests
{
    private const double Interval = 30d;

    private sealed class FakeUploads : ISaveUploads
    {
        public readonly List<(string json, long baseNumber, ServerCall<SaveUploadResult> call)> Sent =
            new List<(string, long, ServerCall<SaveUploadResult>)>();
        public CommandResult<SaveUploadResult>? Immediate; // 정하면 부르는 즉시 그 결과로 끝난다(Busy, 끝낸 서비스)
        public Action OnFlush; // Flush가 서버에 닿게 한 결과(시험이 정한다. 없으면 아무것도 끝나지 않는다: 진짜 서버)
        public int Flushes;

        public ServerCall<SaveUploadResult> UploadSave(string saveJson, long baseSaveNumber)
        {
            var call = new ServerCall<SaveUploadResult>(new ServerRequest("u" + Sent.Count, ServerRequestKind.UploadSave, saveJson: saveJson,
                baseSaveNumber: baseSaveNumber));
            if (Immediate.HasValue) call.Complete(Immediate.Value);
            Sent.Add((saveJson, baseSaveNumber, call));
            return call;
        }

        public void Flush()
        {
            Flushes++;
            OnFlush?.Invoke();
        }

        public void Answer(int index, CommandResult<SaveUploadResult> result) => Sent[index].call.Complete(result);
    }

    private FakeUploads uploads;
    private FakeProgressAccess progress;
    private List<string> calls;
    private double now;
    private ServerSaveStorage storage;

    [SetUp]
    public void SetUp()
    {
        calls = new List<string>();
        uploads = new FakeUploads();
        progress = new FakeProgressAccess { Calls = calls };
        now = 0d;
        storage = NewStorage(new PlayerSaveData(), serverHasStart: true, number: 0);
    }

    private ServerSaveStorage NewStorage(PlayerSaveData start, bool serverHasStart, long number) =>
        new ServerSaveStorage(uploads, progress, () => now, Interval, start, serverHasStart, number);

    private static PlayerSaveData Data(double gold, long serverSaveNumber = 0) => new PlayerSaveData { gold = gold, serverSaveNumber = serverSaveNumber };

    // 그 골드의 세이브 JSON. 올린 세이브에는 기준 번호가 찍혀 있다(serverSaveNumber).
    private static string Json(double gold, long serverSaveNumber = 0)
    {
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(Data(gold, serverSaveNumber), prettyPrint: false, out string json, out string error), error);
        return json;
    }

    // 서버에 이 기기가 모르는 세이브가 있다(그 세이브와 번호).
    private static CommandResult<SaveUploadResult> Conflict(long number, string serverJson) =>
        CommandResult<SaveUploadResult>.Rejected(ServerRejectReason.SaveConflict, new SaveUploadResult(number, serverJson, 1234));

    private static CommandResult<SaveUploadResult> Ok(long number) => CommandResult<SaveUploadResult>.Success(new SaveUploadResult(number, null));
    private static CommandResult<SaveUploadResult> Failed(CommandStatus status) => CommandResult<SaveUploadResult>.Failed(status);
    private static CommandResult<SaveUploadResult> Rejected(ServerRejectReason reason) => CommandResult<SaveUploadResult>.Rejected(reason);

    // 서버가 진행도를 받지 않고 마지막으로 받은 세이브(restoredJson, 번호 3)를 돌려준다.
    private static CommandResult<SaveUploadResult> Rolled(string restoredJson) =>
        CommandResult<SaveUploadResult>.Rejected(ServerRejectReason.ProgressRejected, new SaveUploadResult(3, restoredJson));

    // 저장 계기. 지금 진행도도 그것이 된다(간격 올리기가 읽는다).
    private void Save(double gold)
    {
        progress.Current = Data(gold);
        storage.Save(Data(gold));
    }

    private void TickAt(double seconds)
    {
        now = seconds;
        storage.Tick();
    }

    // 처음 하나를 보내고 성공으로 끝낸다(그 뒤를 보는 시험의 출발점). 보낸 시각은 0.
    private void SendFirstAndSucceed()
    {
        Save(1);
        TickAt(0);
        Assert.AreEqual(1, uploads.Sent.Count);
        uploads.Answer(0, Ok(1));
        storage.Tick();
    }

    [Test]
    public void Save_IsSentAtTheNextTick()
    {
        Save(7);
        Assert.AreEqual(0, uploads.Sent.Count, "보내는 것은 Tick에서");
        Assert.IsTrue(storage.HasPending);

        TickAt(0);
        Assert.AreEqual(1, uploads.Sent.Count);
        Assert.AreEqual(Json(7), uploads.Sent[0].json, "세이브 형식의 JSON 그대로");
        Assert.IsTrue(storage.IsSending);
        Assert.IsFalse(storage.HasPending);
    }

    [Test]
    public void EachSaveTrigger_IsSentWithoutWaitingForAnInterval()
    {
        SendFirstAndSucceed();
        TickAt(1);
        Save(2);
        TickAt(1);
        Assert.AreEqual(2, uploads.Sent.Count, "저장 계기는 간격을 기다리지 않는다");
        Assert.AreEqual(Json(2, serverSaveNumber: 1), uploads.Sent[1].json, "받아진 #1 위에");
    }

    [Test]
    public void SavesWhileSending_SendOne_TheLatest_WhenTheAnswerComes()
    {
        Save(1);
        TickAt(0);
        for (int gold = 2; gold <= 5; gold++)
        {
            Save(gold);
            TickAt(gold);
        }
        Assert.AreEqual(1, uploads.Sent.Count, "한 번에 하나");

        uploads.Answer(0, Ok(1));
        TickAt(6);
        Assert.AreEqual(2, uploads.Sent.Count, "답이 오면 그 Tick에");
        Assert.AreEqual(Json(5, serverSaveNumber: 1), uploads.Sent[1].json, "그 사이의 마지막 세이브 하나");
    }

    [Test]
    public void TheProgressTheServerAlreadyHas_IsNotSent()
    {
        storage = NewStorage(Data(9), serverHasStart: true, number: 4);
        Save(9); // 서버에서 받은 그대로(스테이지 입장의 저장 등)
        TickAt(0);
        Assert.AreEqual(0, uploads.Sent.Count, "서버가 가진 진행도");

        Save(10);
        TickAt(1);
        Assert.AreEqual(1, uploads.Sent.Count);
        uploads.Answer(0, Ok(5));
        Save(10);
        TickAt(2);
        Assert.AreEqual(1, uploads.Sent.Count, "받아진 진행도와 같다");
    }

    [Test]
    public void AStartTheServerDoesNotHave_IsSentByTheFirstSnapshotEvenWithoutRequest()
    {
        storage = NewStorage(new PlayerSaveData(), serverHasStart: false, number: 0);
        TickAt(Interval - 0.001);
        Assert.AreEqual(0, uploads.Sent.Count);
        TickAt(Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "서버에 없는 진행도는 간격 올리기가 올린다");
    }

    [Test]
    public void TheIntervalSnapshot_SendsTheCurrentProgress_OnlyWhenItChanged()
    {
        SendFirstAndSucceed(); // 서버 = 1
        progress.Current = Data(1);
        TickAt(Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "바뀌지 않았으면 보내지 않는다");

        progress.Current = Data(40); // 계기가 아닌 골드·경험치
        TickAt(Interval + 1);
        Assert.AreEqual(1, uploads.Sent.Count, "간격 안에서는 기다린다");
        TickAt(2 * Interval);
        Assert.AreEqual(2, uploads.Sent.Count, "간격마다 지금 진행도");
        Assert.AreEqual(Json(40, serverSaveNumber: 1), uploads.Sent[1].json);
    }

    [Test]
    public void NothingChanged_SendsNothing_ForAnyTime()
    {
        for (int i = 0; i < 100; i++) TickAt(i * Interval);
        Assert.AreEqual(0, uploads.Sent.Count, "시작한 진행도는 서버에 있다");
    }

    private static IEnumerable<TestCaseData> Retried()
    {
        yield return new TestCaseData(Failed(CommandStatus.NetworkError)).SetName("Retried_NetworkError");
        yield return new TestCaseData(Failed(CommandStatus.Timeout)).SetName("Retried_Timeout");
        yield return new TestCaseData(Failed(CommandStatus.Busy)).SetName("Retried_Busy");
        yield return new TestCaseData(Rejected(ServerRejectReason.Unavailable)).SetName("Retried_Unavailable");
        yield return new TestCaseData(Rejected(ServerRejectReason.ServerError)).SetName("Retried_ServerError");
    }

    [TestCaseSource(nameof(Retried))]
    public void FailedOrUnknown_IsSentAgainAfterAnInterval(CommandResult<SaveUploadResult> result)
    {
        Save(1);
        TickAt(0);
        uploads.Answer(0, result);
        TickAt(1);
        Assert.AreEqual(1, uploads.Sent.Count, "바로 다시 보내지 않는다");
        Assert.IsTrue(storage.HasPending, "다시 올릴 것으로 남는다");

        TickAt(1 + Interval);
        Assert.AreEqual(2, uploads.Sent.Count);
        Assert.AreEqual(Json(1), uploads.Sent[1].json, "같은 세이브를 새 요청으로");
    }

    [Test]
    public void Failed_ButANewerSaveCame_SendsTheNewer_AfterTheInterval()
    {
        Save(1);
        TickAt(0);
        Save(2);
        uploads.Answer(0, Failed(CommandStatus.NetworkError));
        TickAt(1);
        Assert.AreEqual(1, uploads.Sent.Count, "실패한 뒤에는 간격을 기다린다");
        TickAt(1 + Interval);
        Assert.AreEqual(2, uploads.Sent.Count);
        Assert.AreEqual(Json(2), uploads.Sent[1].json, "실패한 옛 세이브가 새 세이브를 덮지 않는다");
    }

    [Test]
    public void ASaveTriggerAfterAFailure_IsSentAtOnce()
    {
        Save(1);
        TickAt(0);
        uploads.Answer(0, Failed(CommandStatus.NetworkError));
        TickAt(1);
        Save(2); // 레벨업 등
        TickAt(2);
        Assert.AreEqual(2, uploads.Sent.Count, "저장 계기는 기다리지 않는다(다시 연결됐을 수 있다)");
    }

    [TestCase(ServerRejectReason.InvalidSave)]
    [TestCase(ServerRejectReason.RequestMismatch)]
    public void ServerCannotTakeIt_ThatProgressIsNotSentAgain(ServerRejectReason reason)
    {
        Save(1);
        TickAt(0);
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*" + reason));
        uploads.Answer(0, Rejected(reason));
        for (int i = 1; i < 5; i++) TickAt(i * Interval);
        Save(1); // 같은 진행도의 저장
        TickAt(5 * Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "같은 것을 보내면 같은 답이다(간격 올리기도)");

        Save(2);
        TickAt(6 * Interval);
        Assert.AreEqual(2, uploads.Sent.Count, "진행도가 바뀌면 다시 보낸다");
    }

    [Test]
    public void ImmediatelyFinishedCalls_AreTakenAtOnce()
    {
        uploads.Immediate = Failed(CommandStatus.Busy);
        Save(1);
        TickAt(0);
        Assert.IsFalse(storage.IsSending, "바로 끝난 것은 보내는 중이 아니다");
        Assert.IsTrue(storage.HasPending, "간격 뒤에 다시");
    }

    [Test]
    public void Flush_SendsAtOnce_EvenWhileBackingOff()
    {
        Save(1);
        TickAt(0);
        uploads.Answer(0, Failed(CommandStatus.NetworkError)); // 간격 뒤까지 기다리는 중
        TickAt(1);
        Save(2);
        storage.Flush();
        Assert.AreEqual(2, uploads.Sent.Count, "일시정지·종료는 기다리지 않는다");
        Assert.AreEqual(Json(2), uploads.Sent[1].json);
        Assert.AreEqual(2, uploads.Flushes, "보내기 전에 한 번, 보낸 뒤에 한 번 서버에 닿게 한다");
    }

    [Test]
    public void Flush_FinishesTheUnansweredOneFirst_ThenSendsTheLast()
    {
        SendFirstAndSucceed();
        Save(2);
        TickAt(1); // #2를 보내는 중
        Save(3);
        // 서버에 닿게 하면 보내는 중인 것과 그 뒤에 보낸 것이 차례로 받아진다(가짜 서버의 Flush).
        uploads.OnFlush = () =>
        {
            for (int i = 0; i < uploads.Sent.Count; i++)
                if (!uploads.Sent[i].call.IsCompleted) uploads.Answer(i, Ok(i + 1));
        };
        storage.Flush();

        Assert.AreEqual(3, uploads.Sent.Count);
        Assert.AreEqual(Json(3, serverSaveNumber: 2), uploads.Sent[2].json, "앞의 것이 받아진 번호 위에 마지막 진행도");
        Assert.AreEqual(3, storage.ConfirmedNumber);
        Assert.IsFalse(storage.IsSending);
    }

    [Test]
    public void Flush_WithARealServer_LeavesTheUnansweredOneGoing()
    {
        Save(1);
        TickAt(0);
        Save(2);
        storage.Flush(); // 응답은 오지 않는다(진짜 서버)
        Assert.AreEqual(1, uploads.Sent.Count, "보내는 중이면 겹쳐 보내지 않는다");
        Assert.IsTrue(storage.HasPending);
    }

    [Test]
    public void Success_RemembersTheServersNumber_AndTellsTheAcceptedNumber()
    {
        var accepted = new List<long>();
        storage.Accepted += accepted.Add;
        Assert.AreEqual(0, storage.LastSavedNumber);
        Save(1);
        TickAt(0);
        uploads.Answer(0, Ok(42));
        storage.Tick();
        Assert.AreEqual(42, storage.LastSavedNumber);
        CollectionAssert.AreEqual(new[] { 42L }, accepted);
    }

    [Test]
    public void AnInvalidSave_IsNotUploaded()
    {
        var invalid = new PlayerSaveData();
        invalid.stats.level = 0; // 형식 검사가 거부하는 값
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*올리지 않습니다"));
        storage.Save(invalid);
        TickAt(0);
        Assert.AreEqual(0, uploads.Sent.Count);
    }

    // ── 진행도를 받지 않음(8-18) ──

    // 진행도 1000을 보내고 그 사이 1001을 저장한 뒤, 서버가 받지 않고 3을 돌려준다.
    private void RejectWhileANewerSaveWaits(string restoredJson)
    {
        Save(1000);
        TickAt(0);
        Save(1001);
        uploads.Answer(0, Rolled(restoredJson));
    }

    [Test]
    public void ProgressRejected_RestoresThenNotifies_AndDropsTheRejectedSaves()
    {
        RejectWhileANewerSaveWaits(Json(3));
        TickAt(1);

        CollectionAssert.AreEqual(new[] { "restore", "notify" }, calls, "되돌리기 → 안내(보관은 서버가 한다)");
        Assert.AreEqual(3, progress.Restored[0].gold, "서버가 마지막으로 받은 세이브로");
        CollectionAssert.AreEqual(new[] { SaveReplaceReason.Rejected }, progress.Reasons, "되돌림 안내");
        Assert.AreEqual(3, storage.ConfirmedNumber, "되돌린 세이브의 번호가 기준 번호");
        Assert.IsFalse(storage.IsReplacing);
        Assert.IsFalse(storage.HasPending, "거절된 진행도의 세이브(1001)는 올리지 않는다");

        Save(3); // 되돌린 진행도의 스테이지 입장
        TickAt(2);
        Assert.AreEqual(1, uploads.Sent.Count, "서버가 가진 진행도라 보내지 않는다");
        Save(4);
        TickAt(3);
        Assert.AreEqual(2, uploads.Sent.Count, "그 뒤의 세이브는 평소처럼 올린다");
        Assert.AreEqual(Json(4, serverSaveNumber: 3), uploads.Sent[1].json);
        Assert.AreEqual(3, uploads.Sent[1].baseNumber);
    }

    [Test]
    public void WhileTheStageIsChanging_TheRestoreIsRetried_AndNothingIsSent()
    {
        progress.Results.Enqueue(SnapshotLoad.Busy);
        progress.Results.Enqueue(SnapshotLoad.Busy);
        RejectWhileANewerSaveWaits(Json(3));

        TickAt(1);
        Assert.IsTrue(storage.IsReplacing);
        Save(1003); // 전환 중의 저장(거절된 진행도의 것)
        TickAt(2 * Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "되돌리는 동안 올리지 않는다");
        storage.Flush();
        Assert.AreEqual(1, uploads.Sent.Count, "Flush도 보내지 않는다");

        TickAt(3 * Interval);
        CollectionAssert.AreEqual(new[] { "restore", "restore", "restore", "notify" }, calls, "바꾸기는 받을 때까지");
        Assert.IsFalse(storage.IsReplacing);
        Assert.IsFalse(storage.HasPending, "전환 중의 저장도 거절된 진행도의 것");
    }

    [Test]
    public void TheGameRefusesTheRestoredSave_StopsUploads()
    {
        progress.Results.Enqueue(SnapshotLoad.Refused);
        RejectWhileANewerSaveWaits(Json(3));
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*게임이 받지 않았습니다"));
        TickAt(1);

        Assert.AreEqual(0, progress.Notified);
        AssertUploadsStopped();
    }

    [TestCase(null, "서버의 세이브가 없습니다")]
    [TestCase("{broken", "읽지 못했습니다")]
    public void AnUnusableRestoredSave_TouchesNothing_AndStopsUploads(string restoredJson, string message)
    {
        RejectWhileANewerSaveWaits(restoredJson);
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*" + message));
        TickAt(1);

        CollectionAssert.IsEmpty(calls, "바꾸지 않는다");
        AssertUploadsStopped();
    }

    [Test]
    public void TheRejectionCollectedByFlush_IsRestoredOnlyAtTheNextTick()
    {
        RejectWhileANewerSaveWaits(Json(3));
        storage.Flush(); // 일시정지·종료
        CollectionAssert.IsEmpty(calls, "일시정지·종료 중에는 진행도를 바꾸지 않는다");
        Assert.AreEqual(1, uploads.Sent.Count, "거절된 진행도를 다시 보내지도 않는다");

        TickAt(1);
        CollectionAssert.AreEqual(new[] { "restore", "notify" }, calls);
    }

    private void AssertUploadsStopped()
    {
        Assert.IsTrue(storage.UploadsStopped);
        Assert.IsFalse(storage.IsReplacing);
        int sent = uploads.Sent.Count;
        Save(5);
        storage.RequestUpload(Data(6));
        for (int i = 1; i < 5; i++) TickAt(i * Interval);
        storage.Flush();
        Assert.AreEqual(sent, uploads.Sent.Count, "이번 실행에서는 올리지 않는다");
    }

    [TestCase(0d)]
    [TestCase(-1d)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void UnusableInterval_IsRefused(double seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ServerSaveStorage(uploads, progress, () => now, seconds, new PlayerSaveData(), true, 0));
    }

    [Test]
    public void MissingParts_AreRefused()
    {
        var start = new PlayerSaveData();
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(null, progress, () => now, Interval, start, true, 0));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(uploads, null, () => now, Interval, start, true, 0));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(uploads, progress, null, Interval, start, true, 0));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(uploads, progress, () => now, Interval, null, true, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ServerSaveStorage(uploads, progress, () => now, Interval, start, true, -1));
    }

    // ── 기준 번호(8-19) ──

    [Test]
    public void TheBaseNumber_StartsFromTheServersNumber_AndIsSentWithUploads()
    {
        storage = NewStorage(Data(0), serverHasStart: true, number: 4);
        Assert.AreEqual(4, storage.ConfirmedNumber);

        Save(1);
        TickAt(0);
        Assert.AreEqual(4, uploads.Sent[0].baseNumber, "요청에 싣는다");
        Assert.AreEqual(Json(1, serverSaveNumber: 4), uploads.Sent[0].json, "올린 세이브에도 찍혀 있다");

        uploads.Answer(0, Ok(5));
        storage.Tick();
        Assert.AreEqual(5, storage.ConfirmedNumber, "받으면 그 번호");
    }

    // 저장할 때가 아니라 보낼 때 찍는다: 올리는 중에 저장한 세이브가 그 올리기가 받아지기 전의 번호로 나가면 자기 올리기와 충돌한다.
    [Test]
    public void ASaveMadeWhileUploading_GoesOutWithTheNumberThatUploadGot()
    {
        Save(1);
        TickAt(0);
        Save(2);
        uploads.Answer(0, Ok(1));
        TickAt(1);

        Assert.AreEqual(2, uploads.Sent.Count);
        Assert.AreEqual(1, uploads.Sent[1].baseNumber, "받아진 번호(1)로 나간다");
        Assert.AreEqual(Json(2, serverSaveNumber: 1), uploads.Sent[1].json);
    }

    // ① 결과를 모르고 끝난 올리기가 사실 받아졌다: 서버의 세이브가 그것이면 이 기기의 것이다. 그 번호로 이어 가고 새 세이브를 바로 다시 보낸다.
    [Test]
    public void Conflict_WithItsOwnUnansweredUpload_TakesTheNumber_AndResendsAtOnce()
    {
        Save(1);
        TickAt(0);
        uploads.Answer(0, Failed(CommandStatus.Timeout)); // 사실은 #1로 받아졌다
        TickAt(1);
        Save(2);
        TickAt(2);
        Assert.AreEqual(0, uploads.Sent[1].baseNumber, "모르니 옛 기준으로 보낸다");

        uploads.Answer(1, Conflict(1, Json(1)));
        TickAt(3);

        CollectionAssert.IsEmpty(calls, "바꾸지 않는다");
        Assert.AreEqual(1, storage.ConfirmedNumber);
        Assert.AreEqual(3, uploads.Sent.Count, "간격을 기다리지 않고 다시");
        Assert.AreEqual(1, uploads.Sent[2].baseNumber);
        Assert.AreEqual(Json(2, serverSaveNumber: 1), uploads.Sent[2].json);
    }

    // ① 서버의 세이브가 시작한 진행도와 같다(응답을 잃은 사이 번호만 올랐다): 이 기기의 것. 같은 것이라 다시 보내지 않는다.
    [Test]
    public void Conflict_WithTheProgressItStartedFrom_IsItsOwn_AndNeedsNoResend()
    {
        storage = NewStorage(Data(7), serverHasStart: false, number: 2);
        storage.RequestUpload(Data(7));
        TickAt(0);
        uploads.Answer(0, Conflict(3, Json(7, serverSaveNumber: 2)));
        TickAt(1);

        Assert.AreEqual(3, storage.ConfirmedNumber);
        CollectionAssert.IsEmpty(calls);
        progress.Current = Data(7);
        TickAt(3 * Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "서버에 이미 있는 진행도라 다시 보내지 않는다");

        Save(8);
        TickAt(4 * Interval);
        Assert.AreEqual(3, uploads.Sent[1].baseNumber, "다음 세이브는 그 번호 위에");
    }

    // ② 다른 기기가 진행했다: 서버의 진행도로 바꾸고 안내한다(8-20). 이 기기에서 받지 못한 진행도는 잃는다(알려진 한계).
    [Test]
    public void Conflict_FromAnotherDevice_ContinuesFromTheServersProgress()
    {
        Save(10);
        TickAt(0);
        uploads.Answer(0, Conflict(4, Json(99, serverSaveNumber: 3)));
        TickAt(1);

        CollectionAssert.AreEqual(new[] { "restore", "notify" }, calls);
        Assert.AreEqual(99, progress.Restored[0].gold, "서버의 진행도로");
        CollectionAssert.AreEqual(new[] { SaveReplaceReason.OtherDevice }, progress.Reasons, "다른 기기 안내");
        Assert.AreEqual(4, storage.ConfirmedNumber);
        Assert.IsFalse(storage.HasPending);

        Save(100);
        TickAt(2);
        Assert.AreEqual(4, uploads.Sent[1].baseNumber, "그 번호 위에 이어 간다");
    }

    [Test]
    public void Conflict_WithAnUnreadableServerSave_StopsUploads()
    {
        Save(10);
        TickAt(0);
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*서버의 세이브를 읽지 못했습니다"));
        uploads.Answer(0, Conflict(4, "{broken"));
        TickAt(1);

        CollectionAssert.IsEmpty(calls);
        AssertUploadsStopped();
    }

    // 서버가 준 번호는 기준 번호가 된다: 음수면 쓸 수 없는 응답이라 올리기를 멈춘다(그대로 쓰면 다음 올리기가 예외로 깨진다).
    [TestCase(true)]
    [TestCase(false)]
    public void ANegativeNumberFromTheServer_StopsUploads(bool accepted)
    {
        Save(10);
        TickAt(0);
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*쓸 수 없는 세이브 번호\(-1\)"));
        uploads.Answer(0, accepted ? Ok(-1) : Conflict(-1, Json(99)));
        TickAt(1);

        Assert.AreEqual(0, storage.ConfirmedNumber, "기준 번호는 그대로");
        CollectionAssert.IsEmpty(calls);
        AssertUploadsStopped();
    }

    // ── 연결 상태(8-21) ──

    private static IEnumerable<TestCaseData> SyncCases()
    {
        yield return new TestCaseData(Ok(1), SaveSync.Ok).SetName("Sync_Success_IsOk");
        yield return new TestCaseData(Failed(CommandStatus.NetworkError), SaveSync.Offline).SetName("Sync_NetworkError_IsOffline");
        yield return new TestCaseData(Failed(CommandStatus.Timeout), SaveSync.Timeout).SetName("Sync_Timeout_IsTimeout");
        yield return new TestCaseData(Rejected(ServerRejectReason.Unavailable), SaveSync.Unavailable).SetName("Sync_Unavailable_IsUnavailable");
        yield return new TestCaseData(Rejected(ServerRejectReason.ServerError), SaveSync.Unavailable).SetName("Sync_ServerError_IsUnavailable");
        yield return new TestCaseData(Rejected(ServerRejectReason.InvalidSave), SaveSync.Ok).SetName("Sync_ADecision_IsOk");
        yield return new TestCaseData(Conflict(4, Json(99)), SaveSync.Ok).SetName("Sync_Conflict_IsOk");
    }

    [TestCaseSource(nameof(SyncCases))]
    public void EachFinishedUpload_ReportsTheSync(CommandResult<SaveUploadResult> result, SaveSync expected)
    {
        var reported = new List<SaveSync>();
        storage.SyncReported.Subscribe(reported.Add);
        Save(1);
        TickAt(0);
        LogAssert.ignoreFailingMessages = true; // InvalidSave는 에러 로그를 낸다(그 시험은 따로 있다)
        uploads.Answer(0, result);
        TickAt(1);
        LogAssert.ignoreFailingMessages = false;

        CollectionAssert.AreEqual(new[] { expected }, reported);
        Assert.AreEqual(expected, storage.Sync.Value);
    }

    [Test]
    public void TheSameFailureAgain_IsReportedAgain_AndASuccessBringsItBack()
    {
        var reported = new List<SaveSync>();
        storage.SyncReported.Subscribe(reported.Add);
        Save(1);
        TickAt(0);
        uploads.Answer(0, Failed(CommandStatus.NetworkError));
        TickAt(1);
        TickAt(1 + Interval);
        uploads.Answer(1, Failed(CommandStatus.NetworkError));
        TickAt(2 + Interval);
        CollectionAssert.AreEqual(new[] { SaveSync.Offline, SaveSync.Offline }, reported, "같은 상태가 이어져도 올리기마다 알린다(다시 시도의 결과)");

        TickAt(2 + 2 * Interval);
        uploads.Answer(2, Ok(1));
        TickAt(3 + 2 * Interval);
        Assert.AreEqual(SaveSync.Ok, storage.Sync.Value);
    }

    [Test]
    public void Busy_DoesNotChangeTheSync()
    {
        var reported = new List<SaveSync>();
        storage.SyncReported.Subscribe(reported.Add);
        uploads.Immediate = Failed(CommandStatus.Busy);
        Save(1);
        TickAt(0);
        CollectionAssert.IsEmpty(reported, "보내지 않았다");
        Assert.AreEqual(SaveSync.Ok, storage.Sync.Value);
    }

    [Test]
    public void Stopped_IsReportedOnce_StaysForTheRun_AndKeepsTheReason()
    {
        var reported = new List<SaveSync>();
        storage.SyncReported.Subscribe(reported.Add);
        Save(10);
        TickAt(0);
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*서버의 세이브를 읽지 못했습니다"));
        uploads.Answer(0, Conflict(4, "{broken"));
        TickAt(1);

        CollectionAssert.AreEqual(new[] { SaveSync.Stopped }, reported);
        Assert.AreEqual(SaveSync.Stopped, storage.Sync.Value);
        StringAssert.Contains("서버의 세이브를 읽지 못했습니다", storage.StopReason);
        Assert.IsFalse(storage.RetryNow(), "멈춘 뒤에는 다시 보내지 않는다");
    }

    [Test]
    public void RetryNow_SendsAtTheNextTick_WithoutWaitingTheInterval()
    {
        Save(1);
        TickAt(0);
        uploads.Answer(0, Failed(CommandStatus.NetworkError));
        TickAt(1);
        Assert.IsTrue(storage.RetryNow());
        TickAt(2);
        Assert.AreEqual(2, uploads.Sent.Count, "간격 전에 다시 보냈다");
    }

    [Test]
    public void RetryNow_WithNothingToSend_IsFalse()
    {
        Assert.IsFalse(storage.RetryNow(), "올릴 것이 없다");
    }

    // 결과를 모르는 올리기는 정해진 수까지만 기억한다(가장 오래된 것부터 잊는다). 잊은 것이 서버에 있으면 자기 것인지 알 수 없어
    // 다른 기기의 것으로 본다(서버의 진행도로 이어 간다: 잃는 것은 그 뒤 이 기기에서 받지 못한 진행도다).
    [Test]
    public void TheUnknownUploads_AreRememberedUpToTheLimit()
    {
        int count = ServerSaveStorage.UnknownUploadMemory + 1;
        void FailAll()
        {
            for (int i = 0; i < count; i++)
            {
                Save(100 + i);
                TickAt(i * Interval);
                uploads.Answer(i, Failed(CommandStatus.NetworkError));
                TickAt(i * Interval + 1); // 실패를 받는다
            }
            Save(999);
            TickAt(count * Interval);
        }

        FailAll();
        uploads.Answer(count, Conflict(1, Json(100))); // 맨 처음 것: 잊었다
        TickAt(count * Interval + 1);
        CollectionAssert.AreEqual(new[] { SaveReplaceReason.OtherDevice }, progress.Reasons, "잊은 것은 자기 것으로 보지 않는다");

        SetUp();
        FailAll();
        uploads.Answer(count, Conflict(1, Json(100 + count - 1))); // 가장 최근 것: 기억한다
        TickAt(count * Interval + 1);
        CollectionAssert.IsEmpty(progress.Reasons);
        Assert.AreEqual(1, storage.ConfirmedNumber);
    }
}

// 진행도 접점의 가짜(ServerSaveStorage 시험과 끝에서 끝까지 시험): 지금 진행도를 주고, 바꾸라는 세이브를 쥐고, 결과는 정한 차례대로
// (없으면 Loaded), 안내를 센다. Calls가 있으면 순서를 거기 남긴다.
public sealed class FakeProgressAccess : IProgressAccess
{
    public PlayerSaveData Current = new PlayerSaveData();
    public readonly Queue<SnapshotLoad> Results = new Queue<SnapshotLoad>();
    public readonly List<PlayerSaveData> Restored = new List<PlayerSaveData>();
    public readonly List<SaveReplaceReason> Reasons = new List<SaveReplaceReason>();
    public List<string> Calls;
    public int Notified;

    public PlayerSaveData CurrentProgress() => Current.Clone();

    public SnapshotLoad TryRestore(PlayerSaveData save, out string error)
    {
        Calls?.Add("restore");
        SnapshotLoad result = Results.Count > 0 ? Results.Dequeue() : SnapshotLoad.Loaded;
        error = result == SnapshotLoad.Loaded ? null : $"가짜 결과 {result}";
        if (result == SnapshotLoad.Loaded)
        {
            Restored.Add(save.Clone());
            Current = save.Clone();
        }
        return result;
    }

    public void NotifyRestored(SaveReplaceReason reason)
    {
        Calls?.Add("notify");
        Reasons.Add(reason);
        Notified++;
    }
}
