using System;
using System.Collections;
using UnityEngine;

// 세이브 저장소: 로컬 파일 + 서버 사본(docs/SERVER_DESIGN.md 8-17 S1a, 거절 때 되돌리기 8-18 S1b). 시작한 뒤의 세이브는 이 저장소 하나가 갖는다.
// - 로컬: 저장 계기마다 그 자리에서 쓴다(LocalFileSaveStorage, 지금과 같다. 오프라인에서도). 읽기·복구·삭제는 로컬이다
//   (서버에서 받아오기는 다음 항목. 그때 시작한 뒤 서버 세이브를 묻는 단계가 여기 생긴다).
// - 서버: 저장할 때마다 "올릴 것"을 그 세이브로 바꿔 두고, 마지막으로 보낸 뒤 간격(클라이언트 설정)이 지나면 보낸다. 업그레이드를
//   연타해도 요청은 간격마다 하나다. 한 번에 하나만 보내고, 보내는 동안 저장하면 응답 뒤 다음 간격에 그때의 마지막 세이브를 보낸다.
// - 실패하거나 결과를 모르면(연결 끊김, 시간 초과, 서버 점검·오류) 그 세이브를 다시 올릴 것으로 두고 다음 간격에 보낸다(그 사이 새로
//   저장했으면 새 것). 요청 ID는 보낼 때마다 새것이다: 같은 요청의 재시도는 명령 서비스가 같은 ID로 한다. 입력 차단·안내 없이 뒤에서 한다
//   (로컬은 이미 썼으므로 잃는 것이 없다).
// - 서버가 읽을 수 없다고 하면(InvalidSave) 그 세이브는 다시 보내지 않는다(같은 것을 보내면 같은 답이다). 에러 로그.
// - 서버가 진행도 검사(8-18)에서 받지 않으면(ProgressRejected) 응답에 서버가 마지막으로 받은 세이브가 온다. 그때부터 올리기를 멈추고
//   (거절된 진행도를 다시 보내지 않는다) Tick마다: ① 지금 진행도를 기기에 보관하고(TryArchive, 한 번) ② 진행도를 그 세이브로 바꾸고
//   (IProgressRestorer → Game.LoadSnapshot. 스테이지 전환 중이면 다음 Tick에 다시) ③ 올릴 것을 비우고(거절된 진행도의 것) ④ 안내한다.
//   그 뒤의 세이브(되돌린 진행도의 스테이지 입장)는 평소처럼 올린다. 되돌리기는 Tick에서만 한다(Flush = 일시정지·종료 중에는 바꾸지 않는다:
//   다음 실행이 다시 올려 같은 답을 받는다).
//   돌아온 세이브를 읽지 못함·보관 실패·게임이 받지 않음(Refused)이면 바꾸지 않고 이번 실행의 올리기를 멈춘다(에러 로그. 로컬 저장은 그대로).
// - 시작: 조립 지점이 RequestUpload(지금 진행도)로 다음 Tick에 한 번 보낸다(지난 실행의 마지막 올리기가 끊겼을 수 있다).
// - 일시정지·종료: Flush가 간격을 기다리지 않고 보낸다. 응답은 기다리지 않는다(다음 시작이 다시 보낸다).
//   기기 안의 가짜 서버는 요청을 다음 Pump에 처리하므로 종료 때 보낸 것은 처리되지 않는다(진짜 서버라면 요청이 나간다).
// 실제 시간(단조, 배속과 무관)으로 잰다.
public sealed class ServerSaveStorage : ISaveStorage
{
    private readonly ISaveStorage local;
    private readonly ISaveUploads uploads;
    private readonly IProgressRestorer restorer;
    private readonly Func<double> realtime;
    private readonly double intervalSeconds;

    private string pending;            // 올릴 마지막 세이브(세이브 형식 JSON). 없으면 null
    private string sendingJson;        // 보내는 중인 세이브
    private ServerCall<SaveUploadResult> sending; // 보내는 중인 올리기
    private double nextSendAt = double.NegativeInfinity; // 다음에 보낼 수 있는 실제 시각(마지막으로 보낸 시각 + 간격)

    private PlayerSaveData restoreTarget; // 되돌릴 세이브(서버가 마지막으로 받은 것). 있는 동안 올리기를 멈춘다
    private bool restoreArchived;         // 되돌리기 전의 진행도를 보관했다
    private bool uploadsStopped;          // 이번 실행에서는 올리지 않는다(되돌리지 못함)

    // local: 세이브를 읽고 복구한 그 저장소. uploads: 명령 서비스(세이브 올리기 줄). restorer: 서버가 진행도를 받지 않았을 때 되돌리는 쪽.
    // intervalSeconds: 올리기 사이의 최소 간격(0보다 큼).
    public ServerSaveStorage(ISaveStorage local, ISaveUploads uploads, IProgressRestorer restorer, Func<double> realtime, double intervalSeconds)
    {
        this.local = local ?? throw new ArgumentNullException(nameof(local));
        this.uploads = uploads ?? throw new ArgumentNullException(nameof(uploads));
        this.restorer = restorer ?? throw new ArgumentNullException(nameof(restorer));
        this.realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        if (!(intervalSeconds > 0d) || double.IsInfinity(intervalSeconds))
            throw new ArgumentOutOfRangeException(nameof(intervalSeconds), intervalSeconds, "올리기 간격은 0보다 큰 유한한 수여야 합니다.");
        this.intervalSeconds = intervalSeconds;
    }

    // 서버가 마지막으로 보관했다고 답한 세이브의 번호(이번 실행, 0 = 아직). 개발자 도구와 시험이 본다.
    public long LastSavedNumber { get; private set; }
    public bool HasPending => pending != null;
    public bool IsSending => sending != null;
    public bool IsRestoring => restoreTarget != null;
    public bool UploadsStopped => uploadsStopped;

    public SaveLoadResult Load() => local.Load();

    public bool TryRecover(SaveRecovery recovery, out string error) => local.TryRecover(recovery, out error);

    public void Delete() => local.Delete();

    public bool TryArchive(PlayerSaveData data, out string error) => local.TryArchive(data, out error);

    // 올릴 것을 먼저 정해 두고(로컬 쓰기가 실패해도 서버 사본은 남는다) 로컬에 쓴다.
    public IEnumerator Save(PlayerSaveData data)
    {
        Offer(data);
        IEnumerator write = local.Save(data);
        while (write.MoveNext()) yield return write.Current;
    }

    // 지금 진행도를 곧(다음 Tick) 올린다. 시작할 때 조립 지점이, 진행도를 바꾼 뒤 개발자 도구가 부른다.
    public void RequestUpload(PlayerSaveData current)
    {
        Offer(current);
        nextSendAt = double.NegativeInfinity;
    }

    public void Tick()
    {
        local.Tick();
        if (!CollectFinished()) return;
        if (restoreTarget != null)
        {
            ContinueRestore();
            return;
        }
        if (CanSend && realtime() >= nextSendAt) Send();
    }

    public void Flush()
    {
        local.Flush();
        if (CollectFinished() && CanSend) Send();
    }

    private bool CanSend => pending != null && restoreTarget == null && !uploadsStopped;

    // 보내는 중인 것이 끝났으면 결과를 반영한다. 보낼 수 있는 상태면(보내는 중이 아님) true.
    private bool CollectFinished()
    {
        if (sending == null) return true;
        if (!sending.IsCompleted) return false;

        Complete(sending.Result);
        sending = null;
        sendingJson = null;
        return true;
    }

    private void Offer(PlayerSaveData data)
    {
        if (!PlayerSaveFormat.TrySerialize(data, prettyPrint: false, out string json, out string error))
        {
            Debug.LogError($"[ServerSaveStorage] 검사를 통과하지 못한 세이브라 올리지 않습니다: {error}");
            return;
        }
        pending = json;
    }

    private void Send()
    {
        sendingJson = pending;
        pending = null;
        nextSendAt = realtime() + intervalSeconds;
        sending = uploads.UploadSave(sendingJson);
        GameLog.Trace($"[ServerSaveStorage] 세이브 올리기 보냄({sendingJson.Length}자)");
        CollectFinished(); // 바로 끝나는 것(Busy, 끝낸 서비스)은 지금 반영한다
    }

    private void Complete(CommandResult<SaveUploadResult> result)
    {
        if (result.IsSuccess)
        {
            LastSavedNumber = result.Value.SaveNumber;
            GameLog.Trace($"[ServerSaveStorage] 서버가 세이브 #{result.Value.SaveNumber}로 보관함");
            return;
        }

        if (result.Status == CommandStatus.Rejected && result.Reason == ServerRejectReason.ProgressRejected)
        {
            BeginRestore(result.Value.RestoredSaveJson);
            return;
        }

        if (result.Status == CommandStatus.Rejected &&
            (result.Reason == ServerRejectReason.InvalidSave || result.Reason == ServerRejectReason.RequestMismatch))
        {
            // 같은 것을 보내면 같은 답이다(코드나 형식의 문제). 로컬은 그대로라 잃는 것은 없다.
            Debug.LogError($"[ServerSaveStorage] 서버가 세이브를 받지 않았습니다({result.Reason}). 이 세이브는 다시 보내지 않습니다.");
            return;
        }

        // 연결 끊김·시간 초과·서버 점검·서버 오류·Busy: 다음 간격에 다시(그 사이 새로 저장했으면 새 것).
        if (pending == null) pending = sendingJson;
        GameLog.Trace($"[ServerSaveStorage] 세이브 올리기 실패({result}), 다음 간격에 다시 보냄");
    }

    // 되돌릴 세이브를 읽어 둔다(바꾸는 것은 다음 Tick부터). 읽지 못하면 되돌리지 않는다.
    private void BeginRestore(string restoredJson)
    {
        Debug.LogWarning("[ServerSaveStorage] 서버가 진행도를 받지 않았습니다(진행도 검사). 서버에 마지막으로 저장된 진행도로 되돌립니다.");
        if (restoredJson == null)
        {
            StopUploads("응답에 되돌릴 세이브가 없습니다");
            return;
        }
        if (PlayerSaveFormat.TryRead(restoredJson, out PlayerSaveData restored, out string error) != SaveReadStatus.Ok)
        {
            StopUploads($"되돌릴 세이브를 읽지 못했습니다: {error}");
            return;
        }
        restoreTarget = restored;
        restoreArchived = false;
    }

    // 보관(한 번) → 바꾸기(전환 중이면 다음 Tick에 다시) → 올릴 것 비우기 → 안내.
    private void ContinueRestore()
    {
        if (!restoreArchived)
        {
            if (!local.TryArchive(restorer.CurrentProgress(), out string archiveError))
            {
                StopUploads($"지금 진행도를 보관하지 못해 되돌리지 않습니다: {archiveError}");
                return;
            }
            restoreArchived = true;
        }

        switch (restorer.TryRestore(restoreTarget, out string error))
        {
            case SnapshotLoad.Loaded:
                restoreTarget = null;
                pending = null; // 거절된 진행도의 것. 되돌린 진행도는 스테이지 입장의 저장이 올린다
                Debug.LogWarning("[ServerSaveStorage] 서버에 마지막으로 저장된 진행도로 되돌렸습니다(되돌리기 전의 진행도는 rejected 폴더에 보관).");
                restorer.NotifyRestored();
                return;
            case SnapshotLoad.Busy:
                return; // 스테이지 전환 중. 다음 Tick에 다시
            default:
                StopUploads($"되돌릴 세이브를 게임이 받지 않았습니다: {error}");
                return;
        }
    }

    private void StopUploads(string reason)
    {
        restoreTarget = null;
        uploadsStopped = true;
        Debug.LogError($"[ServerSaveStorage] {reason}. 이번 실행에서는 서버에 올리지 않습니다(로컬 저장은 그대로, 다음 실행이 다시 올린다).");
    }
}
