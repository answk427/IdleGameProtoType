using System;
using System.Collections;
using UnityEngine;

// 세이브 저장소: 로컬 파일 + 서버 사본(docs/SERVER_DESIGN.md 8-17, S1a). 시작한 뒤의 세이브는 이 저장소 하나가 갖는다.
// - 로컬: 저장 계기마다 그 자리에서 쓴다(LocalFileSaveStorage, 지금과 같다. 오프라인에서도). 읽기·복구·삭제는 로컬이다
//   (서버에서 받아오기는 다음 항목. 그때 시작한 뒤 서버 세이브를 묻는 단계가 여기 생긴다).
// - 서버: 저장할 때마다 "올릴 것"을 그 세이브로 바꿔 두고, 마지막으로 보낸 뒤 간격(클라이언트 설정)이 지나면 보낸다. 업그레이드를
//   연타해도 요청은 간격마다 하나다. 한 번에 하나만 보내고, 보내는 동안 저장하면 응답 뒤 다음 간격에 그때의 마지막 세이브를 보낸다.
// - 실패하거나 결과를 모르면(연결 끊김, 시간 초과, 서버 점검·오류) 그 세이브를 다시 올릴 것으로 두고 다음 간격에 보낸다(그 사이 새로
//   저장했으면 새 것). 요청 ID는 보낼 때마다 새것이다: 같은 요청의 재시도는 명령 서비스가 같은 ID로 한다. 입력 차단·안내 없이 뒤에서 한다
//   (로컬은 이미 썼으므로 잃는 것이 없다).
// - 서버가 읽을 수 없다고 하면(InvalidSave) 그 세이브는 다시 보내지 않는다(같은 것을 보내면 같은 답이다). 에러 로그.
// - 시작: 조립 지점이 RequestUpload(지금 진행도)로 다음 Tick에 한 번 보낸다(지난 실행의 마지막 올리기가 끊겼을 수 있다).
// - 일시정지·종료: Flush가 간격을 기다리지 않고 보낸다. 응답은 기다리지 않는다(다음 시작이 다시 보낸다).
//   기기 안의 가짜 서버는 요청을 다음 Pump에 처리하므로 종료 때 보낸 것은 처리되지 않는다(진짜 서버라면 요청이 나간다).
// 실제 시간(단조, 배속과 무관)으로 잰다.
public sealed class ServerSaveStorage : ISaveStorage
{
    private readonly ISaveStorage local;
    private readonly ISaveUploads uploads;
    private readonly Func<double> realtime;
    private readonly double intervalSeconds;

    private string pending;            // 올릴 마지막 세이브(세이브 형식 JSON). 없으면 null
    private string sendingJson;        // 보내는 중인 세이브
    private ServerCall<long> sending;  // 보내는 중인 올리기
    private double nextSendAt = double.NegativeInfinity; // 다음에 보낼 수 있는 실제 시각(마지막으로 보낸 시각 + 간격)

    // local: 세이브를 읽고 복구한 그 저장소. uploads: 명령 서비스(세이브 올리기 줄). intervalSeconds: 올리기 사이의 최소 간격(0보다 큼).
    public ServerSaveStorage(ISaveStorage local, ISaveUploads uploads, Func<double> realtime, double intervalSeconds)
    {
        this.local = local ?? throw new ArgumentNullException(nameof(local));
        this.uploads = uploads ?? throw new ArgumentNullException(nameof(uploads));
        this.realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        if (!(intervalSeconds > 0d) || double.IsInfinity(intervalSeconds))
            throw new ArgumentOutOfRangeException(nameof(intervalSeconds), intervalSeconds, "올리기 간격은 0보다 큰 유한한 수여야 합니다.");
        this.intervalSeconds = intervalSeconds;
    }

    // 서버가 마지막으로 보관했다고 답한 세이브의 번호(이번 실행, 0 = 아직). 개발자 도구와 시험이 본다.
    public long LastSavedNumber { get; private set; }
    public bool HasPending => pending != null;
    public bool IsSending => sending != null;

    public SaveLoadResult Load() => local.Load();

    public bool TryRecover(SaveRecovery recovery, out string error) => local.TryRecover(recovery, out error);

    public void Delete() => local.Delete();

    // 올릴 것을 먼저 정해 두고(로컬 쓰기가 실패해도 서버 사본은 남는다) 로컬에 쓴다.
    public IEnumerator Save(PlayerSaveData data)
    {
        Offer(data);
        IEnumerator write = local.Save(data);
        while (write.MoveNext()) yield return write.Current;
    }

    // 지금 진행도를 곧(다음 Tick) 올린다. 시작할 때 조립 지점이 부른다.
    public void RequestUpload(PlayerSaveData current)
    {
        Offer(current);
        nextSendAt = double.NegativeInfinity;
    }

    public void Tick()
    {
        local.Tick();
        if (!CollectFinished()) return;
        if (pending != null && realtime() >= nextSendAt) Send();
    }

    public void Flush()
    {
        local.Flush();
        if (CollectFinished() && pending != null) Send();
    }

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

    private void Complete(CommandResult<long> result)
    {
        if (result.IsSuccess)
        {
            LastSavedNumber = result.Value;
            GameLog.Trace($"[ServerSaveStorage] 서버가 세이브 #{result.Value}로 보관함");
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
}
