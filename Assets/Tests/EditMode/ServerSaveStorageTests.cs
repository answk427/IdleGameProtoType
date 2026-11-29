using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 세이브 저장소의 서버 사본(docs/SERVER_DESIGN.md 8-17, S1a). 서버 없이 올리기 줄을 손으로 끝내며 규칙을 본다:
// 로컬은 그 자리에서 쓴다, 간격마다 마지막 세이브 하나, 보내는 중에는 기다림, 실패·모름은 다음 간격에 다시(새 세이브가 있으면 새 것),
// 서버가 읽을 수 없다고 한 것은 다시 보내지 않음, 시작의 올리기와 Flush는 간격을 기다리지 않음, 읽기·복구·삭제는 로컬.
[TestFixture]
public class ServerSaveStorageTests
{
    private const double Interval = 30d;

    private sealed class FakeLocal : ISaveStorage
    {
        public readonly List<PlayerSaveData> Saved = new List<PlayerSaveData>();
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

        public void Delete() => Deletes++;
        public void Tick() => Ticks++;
        public void Flush() => Flushes++;
    }

    private sealed class FakeUploads : ISaveUploads
    {
        public readonly List<(string json, ServerCall<long> call)> Sent = new List<(string, ServerCall<long>)>();
        public CommandResult<long>? Immediate; // 정하면 부르는 즉시 그 결과로 끝난다(Busy, 끝낸 서비스)

        public ServerCall<long> UploadSave(string saveJson)
        {
            var call = new ServerCall<long>(new ServerRequest("u" + Sent.Count, ServerRequestKind.UploadSave, saveJson: saveJson));
            if (Immediate.HasValue) call.Complete(Immediate.Value);
            Sent.Add((saveJson, call));
            return call;
        }

        public void Answer(int index, CommandResult<long> result) => Sent[index].call.Complete(result);
    }

    private FakeLocal local;
    private FakeUploads uploads;
    private double now;
    private ServerSaveStorage storage;

    [SetUp]
    public void SetUp()
    {
        local = new FakeLocal();
        uploads = new FakeUploads();
        now = 0d;
        storage = new ServerSaveStorage(local, uploads, () => now, Interval);
    }

    private static PlayerSaveData Data(double gold) => new PlayerSaveData { gold = gold };

    private static string Json(double gold)
    {
        Assert.IsTrue(PlayerSaveFormat.TrySerialize(Data(gold), prettyPrint: false, out string json, out string error), error);
        return json;
    }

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
        uploads.Answer(0, CommandResult<long>.Success(1));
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
        Assert.AreEqual(Json(5), uploads.Sent[1].json, "그 사이의 마지막 세이브 하나");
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

        uploads.Answer(0, CommandResult<long>.Success(1));
        TickAt(Interval * 3);
        Assert.AreEqual(2, uploads.Sent.Count, "답이 오면 그 Tick에 보낸다(간격은 이미 지났다)");
        Assert.AreEqual(Json(2), uploads.Sent[1].json);
    }

    [Test]
    public void AnsweredBeforeTheInterval_TheNextStillWaitsForTheInterval()
    {
        Save(1);
        TickAt(0);
        Save(2);
        uploads.Answer(0, CommandResult<long>.Success(1));
        TickAt(1);
        Assert.AreEqual(1, uploads.Sent.Count, "간격은 마지막으로 보낸 시각부터 센다");
        TickAt(Interval);
        Assert.AreEqual(2, uploads.Sent.Count);
    }

    private static IEnumerable<TestCaseData> Retried()
    {
        yield return new TestCaseData(CommandResult<long>.Failed(CommandStatus.NetworkError)).SetName("Retried_NetworkError");
        yield return new TestCaseData(CommandResult<long>.Failed(CommandStatus.Timeout)).SetName("Retried_Timeout");
        yield return new TestCaseData(CommandResult<long>.Failed(CommandStatus.Busy)).SetName("Retried_Busy");
        yield return new TestCaseData(CommandResult<long>.Rejected(ServerRejectReason.Unavailable)).SetName("Retried_Unavailable");
        yield return new TestCaseData(CommandResult<long>.Rejected(ServerRejectReason.ServerError)).SetName("Retried_ServerError");
    }

    [TestCaseSource(nameof(Retried))]
    public void FailedOrUnknown_IsSentAgainAtTheNextInterval(CommandResult<long> result)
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
        uploads.Answer(0, CommandResult<long>.Failed(CommandStatus.NetworkError));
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
        uploads.Answer(0, CommandResult<long>.Rejected(reason));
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
        uploads.Immediate = CommandResult<long>.Failed(CommandStatus.Busy);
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
        Assert.AreEqual(Json(9), uploads.Sent[1].json);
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
        Assert.AreEqual(Json(2), uploads.Sent[1].json);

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
        uploads.Answer(0, CommandResult<long>.Success(42));
        storage.Tick();
        Assert.AreEqual(42, storage.LastSavedNumber);
    }

    [Test]
    public void LoadRecoverDeleteTick_GoToTheLocalStorage()
    {
        Assert.IsTrue(storage.Load().Succeeded);
        Assert.IsTrue(storage.TryRecover(SaveRecovery.StartFresh, out _));
        storage.Delete();
        storage.Tick();
        Assert.AreEqual(1, local.Loads);
        Assert.AreEqual(SaveRecovery.StartFresh, local.Recovered);
        Assert.AreEqual(1, local.Deletes);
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

    [TestCase(0d)]
    [TestCase(-1d)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void UnusableInterval_IsRefused(double seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ServerSaveStorage(local, uploads, () => now, seconds));
    }

    [Test]
    public void MissingParts_AreRefused()
    {
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(null, uploads, () => now, Interval));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(local, null, () => now, Interval));
        Assert.Throws<ArgumentNullException>(() => new ServerSaveStorage(local, uploads, null, Interval));
    }
}
