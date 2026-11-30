using System;
using System.Collections.Generic;
using UnityEngine;

// 세이브 저장소: 세이브는 서버(지금은 가짜 서버)의 계정 세이브 하나다(docs/SERVER_DESIGN.md 8-20). 기기에 세이브 파일을 두지 않는다.
// 시작할 때의 진행도는 조립 지점이 서버에서 받아(LoadAccount) 넘기고, 이 저장소는 그 뒤의 올리기를 맡는다.
// - 기준 번호(ConfirmedNumber): 이 기기의 진행도가 이어진 서버 세이브의 번호. 시작할 때 서버가 준 번호에서 시작하고, 서버가 받으면 그 번호,
//   서버의 세이브로 바꾸면 그 번호가 된다. 보낼 때 요청과 세이브에 찍는다.
// - 언제 올리나: 저장 계기(Save)마다 바로, 그리고 간격(intervalSeconds)마다 진행도가 바뀌었으면(계기가 아닌 경험치·골드: 앱이 죽으면
//   잃는 것이 그 간격 안이다). 한 번에 하나. 보내는 중에 또 저장하면 끝난 뒤 가장 최근 것 하나를 보낸다. 서버가 마지막으로 받은
//   진행도와 같으면 보내지 않는다.
// - 실패하거나 결과를 모르면(연결 끊김, 시간 초과, 서버 점검·오류) 간격 뒤에 다시 보낸다(그 사이 새로 저장했으면 새 것). 결과를 모르는
//   올리기(연결 끊김, 시간 초과)는 기억해 둔다: 사실 받아졌다면 다음 올리기가 충돌을 받고, 서버의 세이브가 그것이면 이 기기의 것이다.
// - 서버가 읽을 수 없다고 하면(InvalidSave) 그 세이브는 다시 보내지 않는다(같은 것을 보내면 같은 답이다). 에러 로그.
// - 진행도 검사에서 받지 않으면(ProgressRejected, 8-18): 서버가 마지막으로 받은 세이브로 되돌린다(아래 "바꾸기"). 받지 않은 세이브는
//   서버가 계정 기록에 남긴다(8-20).
// - 충돌(SaveConflict: 서버에 이 기기가 모르는 세이브가 있다):
//   ① 서버의 세이브가 이 기기가 올린 것이면(결과를 모르고 끝난 올리기, 또는 시작한 진행도와 같음) 그 번호를 기준으로 삼아 바로 다시 보낸다.
//   ② 그 밖은 다른 기기가 진행한 것이다: 서버의 진행도로 바꾼다(아래 "바꾸기"). 이 기기에서 서버가 받지 못한 진행도는 잃는다
//      (같은 계정을 두 기기에서 동시에 돌릴 때만 생긴다, 알려진 한계).
// - 바꾸기(서버의 세이브로): 올리기를 멈추고 Tick마다 진행도를 바꿈(IProgressAccess → Game.LoadSnapshot. 스테이지 전환 중이면 다음 Tick에
//   다시) → 기준 번호를 그 세이브의 번호로, 올릴 것을 비움 → 안내. Tick에서만 한다(Flush = 일시정지·종료 중에는 바꾸지 않는다: 다음 시작이
//   서버에서 그 진행도를 받는다). 서버의 세이브를 읽지 못함(더 새 형식 포함)·게임이 받지 않음(Refused)·쓸 수 없는 번호면 바꾸지 않고
//   이번 실행의 올리기를 멈춘다(에러 로그).
// - 일시정지·종료(Flush): 마지막 진행도를 보내고 서버에 닿게 한다(ISaveUploads.Flush). 보내는 중인 것이 있으면 그것을 먼저 끝낸다.
// - 연결 상태(Sync, 8-21): 올리기 하나가 끝날 때마다 그 결과로 정하고 알린다(SyncReported). 응답이 왔으면 Ok, 연결 실패 Offline,
//   시간 초과 Timeout, 점검·서버 오류 Unavailable, Busy는 그대로. 올리기를 멈추면 Stopped(이번 실행 내내). 바깥(SaveSyncGuard)이 이것으로
//   게임을 멈추고 묻는다. RetryNow는 간격을 기다리지 않고 다음 Tick에 다시 보낸다.
// 실제 시간(단조, 배속과 무관)으로 잰다.
public sealed class ServerSaveStorage : ISaveStorage
{
    // 결과를 모르는 채 끝난 올리기를 몇 개까지 기억하나(충돌 때 서버의 세이브가 이 기기가 올린 것인지 본다). 진단·안전 한도.
    public const int UnknownUploadMemory = 8;

    private sealed class Replacement
    {
        public readonly PlayerSaveData Save;   // 바꿀 서버의 세이브
        public readonly long Number;           // 그 세이브의 번호(바꾼 뒤의 기준 번호)
        public readonly SaveReplaceReason Reason;

        public Replacement(PlayerSaveData save, long number, SaveReplaceReason reason)
        {
            Save = save;
            Number = number;
            Reason = reason;
        }
    }

    private readonly ISaveUploads uploads;
    private readonly IProgressAccess progress;
    private readonly Func<double> realtime;
    private readonly double intervalSeconds;
    private readonly PlayerSaveData startProgress; // 시작한 진행도(①: 서버의 세이브가 이것과 같으면 이 기기가 올린 것)
    private readonly List<PlayerSaveData> unknownUploads = new List<PlayerSaveData>(); // 결과를 모르는 채 끝난 올리기(오래된 것부터)

    private PlayerSaveData pending;      // 올릴 마지막 진행도(검사를 통과한 사본). 없으면 null
    private PlayerSaveData sendingData;  // 보내는 중인 세이브(기준 번호를 찍은 것)
    private PlayerSaveData serverProgress; // 서버가 지금 가진 것으로 아는 진행도(받은 것, 시작한 것, 바꾼 것). 같으면 보내지 않는다
    private PlayerSaveData refusedProgress; // 서버가 읽을 수 없다고 한 진행도(InvalidSave). 같으면 보내지 않는다(같은 답이다)
    private ServerCall<SaveUploadResult> sending;
    private double nextSendAt = double.NegativeInfinity;    // 다음에 보낼 수 있는 실제 시각(실패 뒤에는 간격 뒤)
    private double nextSnapshotAt;                          // 다음 간격 올리기의 실제 시각

    private Replacement replacement; // 바꿀 서버의 세이브. 있는 동안 올리기를 멈춘다
    private bool uploadsStopped;     // 이번 실행에서는 올리지 않는다(바꾸지 못함)

    private readonly ReactiveProperty<SaveSync> sync = new ReactiveProperty<SaveSync>(SaveSync.Ok);
    private readonly Subject<SaveSync> syncReported = new Subject<SaveSync>();

    // uploads: 명령 서비스(세이브 올리기 줄). progress: 지금 진행도를 읽고 서버의 세이브로 바꾸는 쪽(게임 + 안내).
    // intervalSeconds: 간격 올리기와 실패 뒤 다시 보내기의 간격(0보다 큼).
    // start: 시작한 진행도. serverHasStart: 서버가 이미 그 진행도를 갖고 있다(서버에서 받아 시작했다). 아니면(새 계정, 옛 로컬 세이브에서
    // 이어 감) 부르는 쪽이 RequestUpload로 곧 올린다. confirmedNumber: 서버가 준 지금 번호(0 이상).
    public ServerSaveStorage(ISaveUploads uploads, IProgressAccess progress, Func<double> realtime, double intervalSeconds,
        PlayerSaveData start, bool serverHasStart, long confirmedNumber)
    {
        this.uploads = uploads ?? throw new ArgumentNullException(nameof(uploads));
        this.progress = progress ?? throw new ArgumentNullException(nameof(progress));
        this.realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        if (!(intervalSeconds > 0d) || double.IsInfinity(intervalSeconds))
            throw new ArgumentOutOfRangeException(nameof(intervalSeconds), intervalSeconds, "올리기 간격은 0보다 큰 유한한 수여야 합니다.");
        if (start == null) throw new ArgumentNullException(nameof(start));
        if (confirmedNumber < 0) throw new ArgumentOutOfRangeException(nameof(confirmedNumber), confirmedNumber, "서버 세이브 번호는 0 이상입니다.");
        this.intervalSeconds = intervalSeconds;
        startProgress = start.Clone();
        serverProgress = serverHasStart ? start.Clone() : null;
        ConfirmedNumber = confirmedNumber;
        nextSnapshotAt = realtime() + intervalSeconds;
    }

    // 서버가 이번 실행에서 마지막으로 보관했다고 답한 세이브의 번호(0 = 아직). 개발자 도구와 시험이 본다.
    public long LastSavedNumber { get; private set; }
    // 기준 번호: 이 기기의 진행도가 이어진 서버 세이브의 번호(0 = 서버에 세이브가 없었다).
    public long ConfirmedNumber { get; private set; }
    public bool HasPending => pending != null;
    public bool IsSending => sending != null;
    public bool IsReplacing => replacement != null;
    public bool UploadsStopped => uploadsStopped;

    // 서버가 올린 세이브를 받았을 때(번호). 조립 지점이 옛 로컬 세이브를 옮기는 때로 쓴다(8-20).
    public event Action<long> Accepted;

    // 마지막으로 끝난 올리기로 본 연결 상태(8-21). 처음은 Ok(계정을 받고 시작했다).
    public IReadOnlyReactiveProperty<SaveSync> Sync => sync;
    // 올리기 하나가 끝날 때마다(같은 상태가 이어져도) 그 결과, 그리고 올리기를 멈출 때 Stopped. 다시 시도의 결과를 기다리는 쪽이 본다.
    public Observable<SaveSync> SyncReported => syncReported;
    // 올리기를 멈춘 이유(경로 없는 한 줄). 멈추지 않았으면 null.
    public string StopReason { get; private set; }

    // 간격을 기다리지 않고 다음 Tick에 다시 보낸다(연결 끊김 창의 "다시 시도"). 보낼 것이 없거나 멈췄으면 false(보내지 않는다).
    public bool RetryNow()
    {
        if (uploadsStopped || replacement != null || pending == null) return false;
        nextSendAt = double.NegativeInfinity;
        return true;
    }

    public void Save(PlayerSaveData data)
    {
        Offer(data);
        nextSendAt = double.NegativeInfinity; // 저장 계기는 바로 보낸다
    }

    // 지금 진행도를 곧(다음 Tick) 올린다. 시작할 때 조립 지점이(서버에 그 진행도가 없을 때), 진행도를 바꾼 뒤 개발자 도구가 부른다.
    public void RequestUpload(PlayerSaveData current) => Save(current);

    public void Tick()
    {
        if (!CollectFinished()) return;
        if (replacement != null)
        {
            ContinueReplacement();
            return;
        }

        double now = realtime();
        if (now >= nextSnapshotAt)
        {
            nextSnapshotAt = now + intervalSeconds;
            if (pending == null && !uploadsStopped) Offer(progress.CurrentProgress()); // 서버가 가진 것과 같으면 Send가 버린다
        }
        if (CanSend && now >= nextSendAt) Send();
    }

    public void Flush()
    {
        // 보내는 중인 것을 서버에 닿게 하고 결과를 받은 뒤, 남은 마지막 진행도를 보내고 다시 닿게 한다.
        uploads.Flush();
        if (!CollectFinished()) return; // 진짜 서버: 응답은 아직이다. 보내는 중인 것은 나갔다
        if (!CanSend) return;
        Send();
        uploads.Flush();
        CollectFinished();
    }

    private bool CanSend => pending != null && replacement == null && !uploadsStopped;

    // 보내는 중인 것이 끝났으면 결과를 반영한다. 보낼 수 있는 상태면(보내는 중이 아님) true.
    private bool CollectFinished()
    {
        if (sending == null) return true;
        if (!sending.IsCompleted) return false;

        CommandResult<SaveUploadResult> result = sending.Result;
        sending = null;
        Complete(result);
        sendingData = null;
        Report(SyncAfter(result));
        return true;
    }

    // 끝난 올리기 하나의 결과로 본 연결 상태. null이면 바꾸지 않는다(Busy: 보내지 않았다).
    private static SaveSync? SyncAfter(CommandResult<SaveUploadResult> result)
    {
        switch (result.Status)
        {
            case CommandStatus.Success: return SaveSync.Ok;
            case CommandStatus.NetworkError: return SaveSync.Offline;
            case CommandStatus.Timeout: return SaveSync.Timeout;
            case CommandStatus.Rejected:
                return result.Reason == ServerRejectReason.Unavailable || result.Reason == ServerRejectReason.ServerError
                    ? SaveSync.Unavailable
                    : SaveSync.Ok; // 판정으로 거절했다: 서버에 닿았다
            default: return null;
        }
    }

    // 멈춘 뒤로는 Stopped 그대로다(그 실행 내내).
    private void Report(SaveSync? state)
    {
        if (state == null || uploadsStopped) return;
        sync.Value = state.Value;
        syncReported.OnNext(state.Value);
    }

    private void Offer(PlayerSaveData data)
    {
        if (!PlayerSaveFormat.TrySerialize(data, prettyPrint: false, out _, out string error))
        {
            Debug.LogError($"[ServerSaveStorage] 검사를 통과하지 못한 세이브라 올리지 않습니다: {error}");
            return;
        }
        pending = data.Clone();
    }

    private void Send()
    {
        PlayerSaveData stamped = pending.Clone();
        pending = null;
        if (PlayerSaveFormat.SameProgress(stamped, serverProgress)) return; // 서버가 이미 가진 진행도
        if (PlayerSaveFormat.SameProgress(stamped, refusedProgress)) return; // 서버가 받을 수 없다고 한 진행도

        stamped.serverSaveNumber = ConfirmedNumber;
        if (!PlayerSaveFormat.TrySerialize(stamped, prettyPrint: false, out string json, out string error))
        {
            Debug.LogError($"[ServerSaveStorage] 올릴 세이브를 만들지 못했습니다: {error}"); // Offer가 검사했다: 결함
            return;
        }

        sendingData = stamped;
        sending = uploads.UploadSave(json, ConfirmedNumber);
        GameLog.Trace($"[ServerSaveStorage] 세이브 올리기 보냄({json.Length}자, 기준 #{ConfirmedNumber})");
        CollectFinished(); // 바로 끝나는 것(Busy, 끝낸 서비스)은 지금 반영한다
    }

    private void Complete(CommandResult<SaveUploadResult> result)
    {
        if (result.IsSuccess)
        {
            if (!IsUsableNumber(result.Value.SaveNumber)) return;
            LastSavedNumber = result.Value.SaveNumber;
            ConfirmedNumber = result.Value.SaveNumber;
            serverProgress = sendingData;
            unknownUploads.Clear(); // 받아졌다면 이 올리기가 충돌했을 것이다: 모르던 것은 받아지지 않았다
            nextSendAt = double.NegativeInfinity; // 그 사이 저장한 것은 바로
            GameLog.Trace($"[ServerSaveStorage] 서버가 세이브 #{result.Value.SaveNumber}로 보관함");
            Accepted?.Invoke(result.Value.SaveNumber);
            return;
        }

        if (result.Status == CommandStatus.Rejected)
        {
            switch (result.Reason)
            {
                case ServerRejectReason.ProgressRejected:
                    Debug.LogWarning("[ServerSaveStorage] 서버가 진행도를 받지 않았습니다(진행도 검사). 서버에 마지막으로 저장된 진행도로 되돌립니다.");
                    if (TryReadServerSave(result.Value, out PlayerSaveData restored)) StartReplacement(restored, result.Value.SaveNumber, SaveReplaceReason.Rejected);
                    return;
                case ServerRejectReason.SaveConflict:
                    HandleConflict(result.Value);
                    return;
                case ServerRejectReason.InvalidSave:
                case ServerRejectReason.RequestMismatch:
                    // 같은 것을 보내면 같은 답이다(코드나 형식의 문제). 진행도가 바뀌면 다시 보낸다.
                    Debug.LogError($"[ServerSaveStorage] 서버가 세이브를 받지 않았습니다({result.Reason}). 이 진행도는 다시 보내지 않습니다.");
                    refusedProgress = sendingData;
                    return;
            }
        }

        // 연결 끊김·시간 초과는 결과를 모른다(받아졌을 수 있다). 서버 점검·서버 오류·Busy는 처리되지 않았다. 모두 간격 뒤에 다시.
        if (result.Status == CommandStatus.NetworkError || result.Status == CommandStatus.Timeout) RememberUnknown(sendingData);
        if (pending == null) pending = sendingData;
        nextSendAt = realtime() + intervalSeconds;
        GameLog.Trace($"[ServerSaveStorage] 세이브 올리기 실패({result}), 간격 뒤에 다시 보냄");
    }

    private void RememberUnknown(PlayerSaveData data)
    {
        unknownUploads.Add(data);
        if (unknownUploads.Count > UnknownUploadMemory) unknownUploads.RemoveAt(0);
    }

    // 충돌: 서버에 이 기기가 모르는 세이브가 있다(①②는 위 설명).
    private void HandleConflict(SaveUploadResult conflict)
    {
        if (!TryReadServerSave(conflict, out PlayerSaveData server)) return;

        if (IsUploadedByThisDevice(server))
        {
            Debug.LogWarning($"[ServerSaveStorage] 서버의 세이브 #{conflict.SaveNumber}는 이 기기가 올린 것입니다(응답을 받지 못함). 그 번호로 이어 갑니다.");
            ConfirmedNumber = conflict.SaveNumber;
            serverProgress = server;
            unknownUploads.Clear();
            // 충돌을 낸 세이브가 서버의 것보다 새로우면 새 기준 번호로 곧 다시 보낸다(그 사이 새로 저장했으면 새 것).
            if (pending == null) pending = sendingData;
            nextSendAt = double.NegativeInfinity;
            return;
        }

        Debug.LogWarning($"[ServerSaveStorage] 서버에 다른 기기가 진행한 세이브(#{conflict.SaveNumber})가 있습니다. 서버의 진행도로 이어 갑니다.");
        StartReplacement(server, conflict.SaveNumber, SaveReplaceReason.OtherDevice);
    }

    private bool IsUploadedByThisDevice(PlayerSaveData server)
    {
        if (PlayerSaveFormat.SameProgress(startProgress, server)) return true;
        foreach (PlayerSaveData uploaded in unknownUploads)
        {
            if (PlayerSaveFormat.SameProgress(uploaded, server)) return true;
        }
        return false;
    }

    private void StartReplacement(PlayerSaveData server, long number, SaveReplaceReason reason)
    {
        replacement = new Replacement(server, number, reason);
    }

    private bool TryReadServerSave(SaveUploadResult answer, out PlayerSaveData server)
    {
        server = null;
        if (!IsUsableNumber(answer.SaveNumber)) return false;
        if (answer.ServerSaveJson == null)
        {
            StopUploads("응답에 서버의 세이브가 없습니다");
            return false;
        }
        if (PlayerSaveFormat.TryRead(answer.ServerSaveJson, out server, out string error) != SaveReadStatus.Ok)
        {
            StopUploads($"서버의 세이브를 읽지 못했습니다: {error}");
            return false;
        }
        return true;
    }

    // 바꾸기(전환 중이면 다음 Tick에 다시) → 기준 번호, 올릴 것 비우기 → 안내.
    private void ContinueReplacement()
    {
        switch (progress.TryRestore(replacement.Save, out string error))
        {
            case SnapshotLoad.Loaded:
                SaveReplaceReason reason = replacement.Reason;
                ConfirmedNumber = replacement.Number;
                serverProgress = replacement.Save;
                replacement = null;
                pending = null; // 바꾸기 전 진행도의 것
                unknownUploads.Clear();
                Debug.LogWarning($"[ServerSaveStorage] 서버의 세이브 #{ConfirmedNumber}로 진행도를 바꿨습니다({reason}).");
                progress.NotifyRestored(reason);
                return;
            case SnapshotLoad.Busy:
                return; // 스테이지 전환 중. 다음 Tick에 다시
            default:
                StopUploads($"서버의 세이브를 게임이 받지 않았습니다: {error}");
                return;
        }
    }

    // 서버가 준 세이브 번호는 0 이상이어야 한다(기준 번호가 된다). 아니면 이번 실행의 올리기를 멈춘다.
    private bool IsUsableNumber(long number)
    {
        if (number >= 0) return true;
        StopUploads($"서버가 쓸 수 없는 세이브 번호({number})를 줬습니다");
        return false;
    }

    private void StopUploads(string reason)
    {
        replacement = null;
        // 이유는 문장으로 끝날 수 있어(바깥의 오류 글) 뒤에 둔다.
        Debug.LogError($"[ServerSaveStorage] 이번 실행에서는 서버에 올리지 않습니다(다음 시작이 서버에서 다시 받는다). 이유: {reason}");
        if (uploadsStopped) return;
        uploadsStopped = true;
        StopReason = reason;
        sync.Value = SaveSync.Stopped;
        syncReported.OnNext(SaveSync.Stopped);
    }
}

// 서버와의 연결 상태(세이브 올리기로 본 것, docs/SERVER_DESIGN.md 8-21).
public enum SaveSync
{
    Ok,          // 마지막 올리기가 서버에 닿았다(받음, 또는 판정으로 거절)
    Offline,     // 마지막 올리기가 연결 실패로 끝났다
    Timeout,     // 마지막 올리기가 응답 없이 끝났다
    Unavailable, // 서버가 요청을 받지 않았다(점검, 고장) 또는 처리하지 못했다(서버 오류)
    Stopped,     // 이번 실행에서는 더 올리지 않는다(서버의 세이브로 바꾸지 못함 등). 다시 접속해야 한다
}

// 서버의 세이브로 진행도를 바꾸는 이유(안내가 다르다).
public enum SaveReplaceReason
{
    Rejected,    // 서버가 진행도 검사에서 받지 않아 마지막으로 받은 세이브로 되돌림(8-18)
    OtherDevice, // 서버에 다른 기기가 진행한 세이브가 있어 그것으로 이어 감(8-20)
}
