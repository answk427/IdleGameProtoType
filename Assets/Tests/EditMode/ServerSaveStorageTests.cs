using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 세이브 저장소의 서버 사본(docs/SERVER_DESIGN.md 8-17, S1a). 서버 없이 올리기 줄을 손으로 끝내며 규칙을 본다:
// 로컬은 그 자리에서 쓴다, 간격마다 마지막 세이브 하나, 보내는 중에는 기다림, 실패·모름은 다음 간격에 다시(새 세이브가 있으면 새 것),
// 서버가 읽을 수 없다고 한 것은 다시 보내지 않음, 시작의 올리기와 Flush는 간격을 기다리지 않음, 읽기·복구·삭제·보관은 로컬.
// 진행도를 받지 않으면(8-18, S1b): 보관 → 되돌리기 → 올릴 것 비우기 → 안내(이 순서, 보관은 한 번), 그동안 올리지 않음, 전환 중이면 다시,
// 보관 실패·읽을 수 없는 세이브·게임이 받지 않음은 되돌리지 않고 이번 실행의 올리기를 멈춤, 되돌리기는 Tick에서만(Flush는 하지 않는다).
// 기준 번호(8-19, B1): 읽은 세이브에서 시작, 로컬에 쓸 때 찍고 보낼 때 싣는다(올리는 중에 저장한 것은 받아진 번호로 나간다), 받으면·바꾸면 그 번호.
// 충돌: 자기가 올린 것(결과를 모른 올리기, 시작한 세이브)이면 그 번호로 이어 감, 처음 상태면 서버 것을 받음(replaced/), 둘 다 진행했으면
// 아무것도 덮지 않고 올리기를 멈춤, 서버의 세이브를 읽지 못하면 멈춤.
[TestFixture]
public class ServerSaveStorageTests
{
    private const double Interval = 30d;

    private sealed class FakeLocal : ISaveStorage
    {
        public readonly List<PlayerSaveData> Saved = new List<PlayerSaveData>();
        public readonly List<PlayerSaveData> Archived = new List<PlayerSaveData>();
        public readonly List<SaveReplaceReason> ArchiveReasons = new List<SaveReplaceReason>();
        public List<string> Calls; // 되돌리기의 순서를 보는 공용 기록(있으면)
        public bool ArchiveFails;
        public int Loads, Deletes, Ticks, Flushes;
        public SaveRecovery? Recovered;

        public SaveLoadResult Load()
        {
            Loads++;
            return SaveLoadResult.Loaded(new PlayerSaveData());
        }

        public bool TryRecover(SaveRecovery recovery, out string error)
        {
            Recovered = recovery;
            error = null;
            return true;
        }

        public IEnumerator Save(PlayerSaveData data)
        {
            Saved.Add(data.Clone());
            yield break;
        }

        public bool TryArchive(PlayerSaveData data, SaveReplaceReason reason, out string error)
        {
            Calls?.Add("archive");
            if (ArchiveFails)
            {
                error = "디스크가 가득 참";
                return false;
            }
            Archived.Add(data.Clone());
            ArchiveReasons.Add(reason);
            error = null;
            return true;
        }

        public void Delete() => Deletes++;
        public void Tick() => Ticks++;
        public void Flush() => Flushes++;
    }

    private sealed class FakeUploads : ISaveUploads
    {
        public readonly List<(string json, long baseNumber, ServerCall<SaveUploadResult> call)> Sent =
            new List<(string, long, ServerCall<SaveUploadResult>)>();
        public CommandResult<SaveUploadResult>? Immediate; // 정하면 부르는 즉시 그 결과로 끝난다(Busy, 끝낸 서비스)

        public ServerCall<SaveUploadResult> UploadSave(string saveJson, long baseSaveNumber)
        {
            var call = new ServerCall<SaveUploadResult>(new ServerRequest("u" + Sent.Count, ServerRequestKind.UploadSave, saveJson: saveJson,
                baseSaveNumber: baseSaveNumber));
            if (Immediate.HasValue) call.Complete(Immediate.Value);
            Sent.Add((saveJson, baseSaveNumber, call));
            return call;
        }

        public void Answer(int index, CommandResult<SaveUploadResult> result) => Sent[index].call.Complete(result);
    }

    private FakeLocal local;
    private FakeUploads uploads;
    private FakeProgressRestorer restorer;
    private List<string> calls;
    private double now;
    private ServerSaveStorage storage;

    [SetUp]
    public void SetUp()
    {
        calls = new List<string>();
        local = new FakeLocal { Calls = calls };
        uploads = new FakeUploads();
        restorer = new FakeProgressRestorer { Calls = calls };
        now = 0d;
        storage = NewStorage(new PlayerSaveData());
    }

    // loaded: 시작할 때 읽은 세이브(기준 번호의 처음 값).
    private ServerSaveStorage NewStorage(PlayerSaveData loaded) => new ServerSaveStorage(local, uploads, restorer, () => now, Interval, loaded);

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

    private void Save(double gold)
    {
        IEnumerator routine = storage.Save(Data(gold));
        while (routine.MoveNext()) { }
    }

    private void TickAt(double seconds)
    {
        now = seconds;
        storage.Tick();
    }

    // 처음 하나를 보내고 성공으로 끝낸다(그 뒤의 간격을 보는 시험의 출발점). 보낸 시각은 0.
    private void SendFirstAndSucceed()
    {
        Save(1);
        TickAt(0);
        Assert.AreEqual(1, uploads.Sent.Count);
        uploads.Answer(0, Ok(1));
        storage.Tick();
    }

    [Test]
    public void Save_WritesLocallyAtOnce_AndUploadsAtTheNextTick()
    {
        Save(7);
        Assert.AreEqual(1, local.Saved.Count, "로컬은 그 자리에서");
        Assert.AreEqual(7, local.Saved[0].gold);
        Assert.AreEqual(0, uploads.Sent.Count, "보내는 것은 Tick에서");
        Assert.IsTrue(storage.HasPending);

        TickAt(0);
        Assert.AreEqual(1, uploads.Sent.Count);
        Assert.AreEqual(Json(7), uploads.Sent[0].json, "세이브 형식의 JSON 그대로");
        Assert.IsTrue(storage.IsSending);
        Assert.IsFalse(storage.HasPending);
    }

    [Test]
    public void SavesWithinTheInterval_SendOne_TheLatest()
    {
        SendFirstAndSucceed();
        for (int gold = 2; gold <= 5; gold++)
        {
            now = gold;
            Save(gold);
            storage.Tick();
        }

        TickAt(Interval - 0.001);
        Assert.AreEqual(1, uploads.Sent.Count, "간격 전에는 보내지 않는다");
        TickAt(Interval);
        Assert.AreEqual(2, uploads.Sent.Count, "간격에 딱 맞춰 보낸다");
        Assert.AreEqual(Json(5, serverSaveNumber: 1), uploads.Sent[1].json, "그 사이의 마지막 세이브 하나(받아진 #1 위에)");
    }

    [Test]
    public void NothingSaved_SendsNothing()
    {
        for (int i = 0; i < 100; i++) TickAt(i * Interval);
        Assert.AreEqual(0, uploads.Sent.Count);

        SendFirstAndSucceed();
        for (int i = 1; i < 100; i++) TickAt(i * Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "올릴 것이 없으면 간격이 지나도 보내지 않는다");
    }

    [Test]
    public void WhileSending_TheNextWaitsForTheAnswer_ThenGoesAtTheInterval()
    {
        Save(1);
        TickAt(0);
        Save(2);
        TickAt(Interval * 3);
        Assert.AreEqual(1, uploads.Sent.Count, "한 번에 하나");

        uploads.Answer(0, Ok(1));
        TickAt(Interval * 3);
        Assert.AreEqual(2, uploads.Sent.Count, "답이 오면 그 Tick에 보낸다(간격은 이미 지났다)");
        Assert.AreEqual(Json(2, serverSaveNumber: 1), uploads.Sent[1].json);
    }

    [Test]
    public void AnsweredBeforeTheInterval_TheNextStillWaitsForTheInterval()
    {
        Save(1);
        TickAt(0);
        Save(2);
        uploads.Answer(0, Ok(1));
        TickAt(1);
        Assert.AreEqual(1, uploads.Sent.Count, "간격은 마지막으로 보낸 시각부터 센다");
        TickAt(Interval);
        Assert.AreEqual(2, uploads.Sent.Count);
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
    public void FailedOrUnknown_IsSentAgainAtTheNextInterval(CommandResult<SaveUploadResult> result)
    {
        Save(1);
        TickAt(0);
        uploads.Answer(0, result);
        TickAt(1);
        Assert.AreEqual(1, uploads.Sent.Count, "바로 다시 보내지 않는다");
        Assert.IsTrue(storage.HasPending, "다시 올릴 것으로 남는다");

        TickAt(Interval);
        Assert.AreEqual(2, uploads.Sent.Count);
        Assert.AreEqual(Json(1), uploads.Sent[1].json, "같은 세이브를 새 요청으로");
    }

    [Test]
    public void Failed_ButANewerSaveCame_SendsTheNewer()
    {
        Save(1);
        TickAt(0);
        Save(2);
        uploads.Answer(0, Failed(CommandStatus.NetworkError));
        TickAt(Interval);
        Assert.AreEqual(2, uploads.Sent.Count);
        Assert.AreEqual(Json(2), uploads.Sent[1].json, "실패한 옛 세이브가 새 세이브를 덮지 않는다");
    }

    [TestCase(ServerRejectReason.InvalidSave)]
    [TestCase(ServerRejectReason.RequestMismatch)]
    public void ServerCannotTakeIt_IsNotSentAgain(ServerRejectReason reason)
    {
        Save(1);
        TickAt(0);
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*" + reason));
        uploads.Answer(0, Rejected(reason));
        for (int i = 1; i < 5; i++) TickAt(i * Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "같은 것을 보내면 같은 답이다");
        Assert.IsFalse(storage.HasPending);

        Save(2);
        TickAt(5 * Interval);
        Assert.AreEqual(2, uploads.Sent.Count, "새로 저장하면 다시 보낸다");
    }

    [Test]
    public void ImmediatelyFinishedCalls_AreTakenAtOnce()
    {
        uploads.Immediate = Failed(CommandStatus.Busy);
        Save(1);
        TickAt(0);
        Assert.IsFalse(storage.IsSending, "바로 끝난 것은 보내는 중이 아니다");
        Assert.IsTrue(storage.HasPending, "다음 간격에 다시");
    }

    [Test]
    public void RequestUpload_SendsAtTheNextTick_EvenWithinTheInterval()
    {
        SendFirstAndSucceed();
        now = 5;
        storage.RequestUpload(Data(9));
        Assert.AreEqual(1, local.Saved.Count, "로컬에는 쓰지 않는다(시작의 세이브는 이미 파일에 있다)");
        TickAt(5);
        Assert.AreEqual(2, uploads.Sent.Count);
        Assert.AreEqual(Json(9, serverSaveNumber: 1), uploads.Sent[1].json);
    }

    [Test]
    public void Flush_SendsAtOnce_IgnoringTheInterval_ButNotOverAnUnansweredOne()
    {
        SendFirstAndSucceed();
        now = 1;
        Save(2);
        storage.Flush();
        Assert.AreEqual(1, local.Flushes, "로컬에도 전한다");
        Assert.AreEqual(2, uploads.Sent.Count, "간격을 기다리지 않는다");
        Assert.AreEqual(Json(2, serverSaveNumber: 1), uploads.Sent[1].json);

        Save(3);
        storage.Flush();
        Assert.AreEqual(2, uploads.Sent.Count, "보내는 중이면 겹쳐 보내지 않는다");
        Assert.IsTrue(storage.HasPending);
    }

    [Test]
    public void Success_RemembersTheServersNumber()
    {
        Assert.AreEqual(0, storage.LastSavedNumber);
        Save(1);
        TickAt(0);
        uploads.Answer(0, Ok(42));
        storage.Tick();
        Assert.AreEqual(42, storage.LastSavedNumber);
    }

    [Test]
    public void LoadRecoverDeleteArchiveTick_GoToTheLocalStorage()
    {
        Assert.IsTrue(storage.Load().Succeeded);
        Assert.IsTrue(storage.TryRecover(SaveRecovery.StartFresh, out _));
        storage.Delete();
        Assert.IsTrue(storage.TryArchive(Data(5), SaveReplaceReason.Rejected, out _));
        storage.Tick();
        Assert.AreEqual(1, local.Loads);
        Assert.AreEqual(SaveRecovery.StartFresh, local.Recovered);
        Assert.AreEqual(1, local.Deletes);
        Assert.AreEqual(5, local.Archived[0].gold);
        Assert.AreEqual(1, local.Ticks);
    }

    [Test]
    public void AnInvalidSave_IsWrittenByTheLocalRules_ButNotUploaded()
    {
        var invalid = new PlayerSaveData();
        invalid.stats.level = 0; // 형식 검사가 거부하는 값
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*올리지 않습니다"));
        IEnumerator routine = storage.Save(invalid);
        while (routine.MoveNext()) { }
        TickAt(0);

        Assert.AreEqual(1, local.Saved.Count, "로컬 저장소에는 넘긴다(로컬이 자기 규칙으로 거부한다)");
        Assert.AreEqual(0, uploads.Sent.Count);
    }

    // ── 진행도를 받지 않음(8-18) ──

    // 진행도 1000을 보내고 그 사이 1001을 저장한 뒤, 서버가 받지 않고 3을 돌려준다. 지금 진행도(되돌리기 전)는 1002.
    private void RejectWhileANewerSaveWaits(string restoredJson)
    {
        Save(1000);
        TickAt(0);
        Save(1001);
        restorer.Current = Data(1002);
        uploads.Answer(0, Rolled(restoredJson));
    }

    [Test]
    public void ProgressRejected_ArchivesThenRestoresThenNotifies_AndDropsTheRejectedSaves()
    {
        RejectWhileANewerSaveWaits(Json(3));
        TickAt(1);

        CollectionAssert.AreEqual(new[] { "archive", "restore", "notify" }, calls, "보관 → 되돌리기 → 안내");
        Assert.AreEqual(1002, local.Archived[0].gold, "보관하는 것은 지금 진행도(마지막 세이브보다 새것)");
        Assert.AreEqual(3, restorer.Restored[0].gold, "서버가 마지막으로 받은 세이브로");
        CollectionAssert.AreEqual(new[] { SaveReplaceReason.Rejected }, local.ArchiveReasons, "rejected/에 보관");
        CollectionAssert.AreEqual(new[] { SaveReplaceReason.Rejected }, restorer.Reasons, "되돌림 안내");
        Assert.AreEqual(3, storage.ConfirmedNumber, "되돌린 세이브의 번호가 기준 번호");
        Assert.IsFalse(storage.IsReplacing);
        Assert.IsFalse(storage.HasPending, "거절된 진행도의 세이브(1001)는 올리지 않는다");
        Assert.AreEqual(2, local.Saved.Count, "로컬에 쓴 것(1000, 1001)은 저장소가 고치지 않는다(되돌린 진행도는 게임의 다음 저장이 쓴다)");

        Save(3); // 되돌린 진행도의 스테이지 입장
        TickAt(Interval);
        Assert.AreEqual(2, uploads.Sent.Count, "그 뒤의 세이브는 평소처럼 올린다");
        Assert.AreEqual(Json(3, serverSaveNumber: 3), uploads.Sent[1].json);
        Assert.AreEqual(3, uploads.Sent[1].baseNumber);
    }

    [Test]
    public void WhileTheStageIsChanging_TheRestoreIsRetried_ArchivingOnce_AndNothingIsSent()
    {
        restorer.Results.Enqueue(SnapshotLoad.Busy);
        restorer.Results.Enqueue(SnapshotLoad.Busy);
        RejectWhileANewerSaveWaits(Json(3));

        TickAt(1);
        Assert.IsTrue(storage.IsReplacing);
        Save(1003); // 전환 중의 저장(거절된 진행도의 것)
        TickAt(2 * Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "되돌리는 동안 올리지 않는다");
        storage.Flush();
        Assert.AreEqual(1, uploads.Sent.Count, "Flush도 보내지 않는다");

        TickAt(3 * Interval);
        CollectionAssert.AreEqual(new[] { "archive", "restore", "restore", "restore", "notify" }, calls, "보관은 한 번, 바꾸기는 받을 때까지");
        Assert.IsFalse(storage.IsReplacing);
        Assert.IsFalse(storage.HasPending, "전환 중의 저장도 거절된 진행도의 것");
    }

    [Test]
    public void ArchiveFails_DoesNotRestore_AndStopsUploadsForThisRun()
    {
        local.ArchiveFails = true;
        RejectWhileANewerSaveWaits(Json(3));
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*보관하지 못해 서버의 진행도로 바꾸지 않습니다.*올리지 않습니다"));
        TickAt(1);

        Assert.AreEqual(0, restorer.Restored.Count, "보관하지 못하면 바꾸지 않는다");
        Assert.AreEqual(0, restorer.Notified);
        AssertUploadsStopped();
    }

    [Test]
    public void TheGameRefusesTheRestoredSave_StopsUploads()
    {
        restorer.Results.Enqueue(SnapshotLoad.Refused);
        RejectWhileANewerSaveWaits(Json(3));
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*게임이 받지 않았습니다"));
        TickAt(1);

        Assert.AreEqual(1, local.Archived.Count, "보관은 했다");
        Assert.AreEqual(0, restorer.Notified);
        AssertUploadsStopped();
    }

    [TestCase(null, "서버의 세이브가 없습니다")]
    [TestCase("{broken", "읽지 못했습니다")]
    public void AnUnusableRestoredSave_TouchesNothing_AndStopsUploads(string restoredJson, string message)
    {
        RejectWhileANewerSaveWaits(restoredJson);
        LogAssert.Expect(LogType.Error, new Regex(@"\[ServerSaveStorage\].*" + message));
        TickAt(1);

        CollectionAssert.IsEmpty(calls, "보관도 바꾸기도 하지 않는다");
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
        CollectionAssert.AreEqual(new[] { "archive", "restore", "notify" }, calls);
    }

    private void AssertUploadsStopped()
    {
        Assert.IsTrue(storage.UploadsStopped);
        Assert.IsFalse(storage.IsReplacing);
        Save(5);
        storage.RequestUpload(Data(6));
        for (int i = 1; i < 5; i++) TickAt(i * Interval);
        storage.Flush();
        Assert.AreEqual(1, uploads.Sent.Count, "이번 실행에서는 올리지 않는다");
        Assert.AreEqual(5, local.Saved[local.Saved.Count - 1].gold, "로컬 저장은 그대로");
    }

    [TestCase(0d)]
    [TestCase(-1d)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void UnusableInterval_IsRefused(double seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ServerSaveStorage(local, uploads, restorer, () => now, seconds, new PlayerSaveData()));
    }

    [Test]
    public void MissingParts_AreRefused()
    {
        var loaded = new PlayerSaveData();
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(null, uploads, restorer, () => now, Interval, loaded));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(local, null, restorer, () => now, Interval, loaded));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(local, uploads, null, () => now, Interval, loaded));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(local, uploads, restorer, null, Interval, loaded));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(local, uploads, restorer, () => now, Interval, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => NewStorage(Data(0, serverSaveNumber: -1)));
    }

    // ── 기준 번호(8-19) ──

    [Test]
    public void TheBaseNumber_StartsFromTheLoadedSave_IsStampedOnLocalWrites_AndSentWithUploads()
    {
        storage = NewStorage(Data(0, serverSaveNumber: 4));
        Assert.AreEqual(4, storage.ConfirmedNumber);

        Save(1);
        Assert.AreEqual(4, local.Saved[0].serverSaveNumber, "로컬 세이브에 찍는다(다음 실행이 이어 간다)");
        TickAt(0);
        Assert.AreEqual(4, uploads.Sent[0].baseNumber, "요청에 싣는다");
        Assert.AreEqual(Json(1, serverSaveNumber: 4), uploads.Sent[0].json, "올린 세이브에도 찍혀 있다");

        uploads.Answer(0, Ok(5));
        storage.Tick();
        Assert.AreEqual(5, storage.ConfirmedNumber, "받으면 그 번호");
        Save(2);
        Assert.AreEqual(5, local.Saved[1].serverSaveNumber);
    }

    // 저장할 때가 아니라 보낼 때 찍는다: 올리는 중에 저장한 세이브가 그 올리기가 받아지기 전의 번호로 나가면 자기 올리기와 충돌한다.
    [Test]
    public void ASaveMadeWhileUploading_GoesOutWithTheNumberThatUploadGot()
    {
        Save(1);
        TickAt(0);
        Save(2);
        Assert.AreEqual(0, local.Saved[1].serverSaveNumber, "로컬에는 그때의 기준(0)");
        uploads.Answer(0, Ok(1));
        TickAt(Interval);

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
        Save(2);
        TickAt(Interval);
        Assert.AreEqual(0, uploads.Sent[1].baseNumber, "모르니 옛 기준으로 보낸다");

        uploads.Answer(1, Conflict(1, Json(1)));
        TickAt(Interval + 1);

        CollectionAssert.IsEmpty(calls, "보관도 바꾸기도 하지 않는다");
        Assert.AreEqual(1, storage.ConfirmedNumber);
        Assert.IsFalse(storage.HasUnresolvedConflict);
        Assert.AreEqual(3, uploads.Sent.Count, "간격을 기다리지 않고 다시");
        Assert.AreEqual(1, uploads.Sent[2].baseNumber);
        Assert.AreEqual(Json(2, serverSaveNumber: 1), uploads.Sent[2].json);
    }

    // ① 올린 뒤 번호를 적기 전에 꺼졌다(비정상 종료): 서버의 세이브가 시작할 때 읽은 세이브와 같으면 이 기기의 것. 같은 것이라 다시 보내지 않는다.
    [Test]
    public void Conflict_WithTheSaveItStartedFrom_IsItsOwn_AndNeedsNoResend()
    {
        storage = NewStorage(Data(7, serverSaveNumber: 2));
        storage.RequestUpload(Data(7));
        TickAt(0);
        uploads.Answer(0, Conflict(3, Json(7, serverSaveNumber: 2)));
        TickAt(1);

        Assert.AreEqual(3, storage.ConfirmedNumber);
        CollectionAssert.IsEmpty(calls);
        TickAt(3 * Interval);
        Assert.AreEqual(1, uploads.Sent.Count, "서버에 이미 있는 진행도라 다시 보내지 않는다");

        Save(8);
        TickAt(4 * Interval);
        Assert.AreEqual(3, uploads.Sent[1].baseNumber, "다음 세이브는 그 번호 위에");
    }

    // ② 새로 설치했거나 세이브 오류 창에서 새로 시작했다(올린 것이 처음 상태): 잃는 것이 없으니 묻지 않고 서버의 진행도를 받는다.
    [Test]
    public void Conflict_FromTheInitialProgress_ReceivesTheServersProgress()
    {
        storage.RequestUpload(new PlayerSaveData());
        TickAt(0);
        restorer.Current = Data(3); // 응답을 기다리는 사이 조금 벌었다
        uploads.Answer(0, Conflict(5, Json(500, serverSaveNumber: 4)));
        TickAt(1);

        CollectionAssert.AreEqual(new[] { "archive", "restore", "notify" }, calls);
        CollectionAssert.AreEqual(new[] { SaveReplaceReason.Received }, local.ArchiveReasons, "replaced/에 보관");
        Assert.AreEqual(3, local.Archived[0].gold, "보관하는 것은 지금 진행도");
        Assert.AreEqual(500, restorer.Restored[0].gold, "서버의 진행도로");
        CollectionAssert.AreEqual(new[] { SaveReplaceReason.Received }, restorer.Reasons, "받음 안내");
        Assert.AreEqual(5, storage.ConfirmedNumber);
        Assert.IsFalse(storage.HasPending);

        Save(500);
        Assert.AreEqual(5, local.Saved[0].serverSaveNumber);
        TickAt(Interval);
        Assert.AreEqual(5, uploads.Sent[1].baseNumber);
    }

    // ③ 서버와 이 기기가 둘 다 진행했다: 어느 쪽도 덮지 않는다(고르는 창은 B2). 로컬 저장은 계속, 올리기는 멈춘다.
    [Test]
    public void Conflict_WhenBothProgressed_OverwritesNeither_AndHoldsUploads()
    {
        Save(10);
        TickAt(0);
        uploads.Answer(0, Conflict(4, Json(99, serverSaveNumber: 3)));
        TickAt(1);

        CollectionAssert.IsEmpty(calls, "보관도 바꾸기도 하지 않는다");
        Assert.IsTrue(storage.HasUnresolvedConflict);
        Assert.AreEqual(0, storage.ConfirmedNumber, "기준 번호도 그대로(서버 것을 이어 간 것이 아니다)");

        Save(11);
        storage.RequestUpload(Data(12));
        for (int i = 1; i < 5; i++) TickAt(i * Interval);
        storage.Flush();
        Assert.AreEqual(1, uploads.Sent.Count, "서버를 덮지 않는다");
        Assert.AreEqual(11, local.Saved[local.Saved.Count - 1].gold, "로컬 저장은 그대로");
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

    // 결과를 모르는 올리기는 정해진 수까지만 기억한다(가장 오래된 것부터 잊는다). 잊은 것이 서버에 있으면 자기 것인지 알 수 없어 ③으로 멈춘다.
    [Test]
    public void TheUnknownUploads_AreRememberedUpToTheLimit()
    {
        int count = ServerSaveStorage.UnknownUploadMemory + 1;
        for (int i = 0; i < count; i++)
        {
            Save(100 + i);
            TickAt(i * Interval);
            uploads.Answer(i, Failed(CommandStatus.NetworkError));
        }
        Save(999);
        TickAt(count * Interval);
        uploads.Answer(count, Conflict(1, Json(100))); // 맨 처음 것: 잊었다
        TickAt(count * Interval + 1);
        Assert.IsTrue(storage.HasUnresolvedConflict, "잊은 것은 자기 것으로 보지 않는다(덮지 않는 쪽)");

        SetUp();
        for (int i = 0; i < count; i++)
        {
            Save(100 + i);
            TickAt(i * Interval);
            uploads.Answer(i, Failed(CommandStatus.NetworkError));
        }
        Save(999);
        TickAt(count * Interval);
        uploads.Answer(count, Conflict(1, Json(100 + count - 1))); // 가장 최근 것: 기억한다
        TickAt(count * Interval + 1);
        Assert.IsFalse(storage.HasUnresolvedConflict);
        Assert.AreEqual(1, storage.ConfirmedNumber);
    }
}

// 진행도 되돌리기의 가짜(ServerSaveStorage 시험과 끝에서 끝까지 시험): 지금 진행도를 주고, 바꾸라는 세이브를 쥐고, 결과는 정한 차례대로
// (없으면 Loaded), 안내를 센다. Calls가 있으면 순서를 거기 남긴다.
public sealed class FakeProgressRestorer : IProgressRestorer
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
