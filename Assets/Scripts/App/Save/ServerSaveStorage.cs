using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// 세이브 저장소: 로컬 파일 + 서버 사본(docs/SERVER_DESIGN.md 8-17 S1a, 거절 때 되돌리기 8-18 S1b, 서버 세이브와 맞추기 8-19 B1).
// 시작한 뒤의 세이브는 이 저장소 하나가 갖는다.
// - 로컬: 저장 계기마다 그 자리에서 쓴다(LocalFileSaveStorage, 오프라인에서도). 읽기·복구·삭제는 로컬이다.
// - 기준 번호(ConfirmedNumber): 이 기기의 진행도가 이어진 서버 세이브의 번호. 시작할 때 읽은 세이브의 serverSaveNumber에서 시작하고,
//   서버가 받으면 그 번호, 서버의 세이브로 바꾸면 그 번호가 된다. 로컬에 쓸 때 세이브에 찍고(다음 실행이 이어 간다), 올릴 때 요청에 싣는다.
//   보낼 때 찍는다(저장할 때가 아니다): 올리기가 진행 중일 때 저장한 세이브는 그 올리기가 받아진 뒤의 번호로 나가야 자기 것과 충돌하지 않는다.
// - 서버: 저장할 때마다 "올릴 것"을 그 진행도로 바꿔 두고, 마지막으로 보낸 뒤 간격(클라이언트 설정)이 지나면 보낸다. 한 번에 하나.
// - 실패하거나 결과를 모르면(연결 끊김, 시간 초과, 서버 점검·오류) 다음 간격에 다시 보낸다(그 사이 새로 저장했으면 새 것). 결과를 모르는
//   올리기(연결 끊김, 시간 초과)는 기억해 둔다: 사실 받아졌다면 다음 올리기가 충돌을 받고, 서버의 세이브가 그것이면 이 기기의 것이다.
// - 서버가 읽을 수 없다고 하면(InvalidSave) 그 세이브는 다시 보내지 않는다(같은 것을 보내면 같은 답이다). 에러 로그.
// - 서버가 진행도 검사(8-18)에서 받지 않으면(ProgressRejected): 서버가 마지막으로 받은 세이브로 되돌린다(아래 "바꾸기").
// - 충돌(SaveConflict, 8-19: 서버에 이 기기가 모르는 세이브가 있다):
//   ① 서버의 세이브가 이 기기가 올린 것이면(결과를 모르고 끝난 올리기, 또는 시작할 때 읽은 세이브와 진행도가 같음: 올린 뒤 번호를 적기 전에
//      꺼졌다) 그 번호를 기준으로 삼아 바로 다시 보낸다. 묻지 않는다.
//   ② 충돌을 낸 세이브가 처음 상태면(새로 설치, 세이브 오류 창의 새로 시작) 서버의 진행도를 받는다(아래 "바꾸기"). 잃는 진행도가 없다.
//   ③ 그 밖(서버와 이 기기가 둘 다 진행했다): 어느 쪽도 덮지 않고 이번 실행의 올리기를 멈춘다(경고). 고르는 창은 다음 단계(B2)다.
// - 바꾸기(서버의 세이브로): 올리기를 멈추고 Tick마다 ① 지금 진행도를 기기에 보관(TryArchive, 한 번: 거절이면 rejected/, 받기면 replaced/)
//   ② 진행도를 바꿈(IProgressRestorer → Game.LoadSnapshot. 스테이지 전환 중이면 다음 Tick에 다시) ③ 기준 번호를 그 세이브의 번호로,
//   올릴 것을 비움 ④ 안내. 바꾸기는 Tick에서만 한다(Flush = 일시정지·종료 중에는 바꾸지 않는다: 다음 실행이 다시 올려 같은 답을 받는다).
//   서버의 세이브를 읽지 못함(더 새 형식 포함)·보관 실패·게임이 받지 않음(Refused)이면 바꾸지 않고 이번 실행의 올리기를 멈춘다
//   (에러 로그. 로컬 저장은 그대로). 서버가 준 세이브 번호가 음수여도 받을 수 없는 응답이라 같다(기준 번호로 쓰면 다음 올리기가 깨진다).
// - 시작: 조립 지점이 RequestUpload(지금 진행도)로 다음 Tick에 한 번 보낸다. 이것이 서버 세이브와 맞추는 확인이기도 하다(따로 묻지 않는다).
// - 일시정지·종료: Flush가 간격을 기다리지 않고 보낸다. 응답은 기다리지 않는다(다음 시작이 다시 보낸다).
//   기기 안의 가짜 서버는 요청을 다음 Pump에 처리하므로 종료 때 보낸 것은 처리되지 않는다(진짜 서버라면 요청이 나간다).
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

    private readonly ISaveStorage local;
    private readonly ISaveUploads uploads;
    private readonly IProgressRestorer restorer;
    private readonly Func<double> realtime;
    private readonly double intervalSeconds;
    private readonly PlayerSaveData startProgress; // 시작할 때 읽은 세이브(①: 서버의 세이브가 이것과 같으면 이 기기가 올린 것)
    private readonly List<PlayerSaveData> unknownUploads = new List<PlayerSaveData>(); // 결과를 모르는 채 끝난 올리기(오래된 것부터)

    private PlayerSaveData pending;     // 올릴 마지막 진행도(검사를 통과한 사본). 없으면 null
    private PlayerSaveData sendingData; // 보내는 중인 세이브(기준 번호를 찍은 것)
    private ServerCall<SaveUploadResult> sending;
    private double nextSendAt = double.NegativeInfinity; // 다음에 보낼 수 있는 실제 시각(마지막으로 보낸 시각 + 간격)

    private Replacement replacement; // 바꿀 서버의 세이브. 있는 동안 올리기를 멈춘다
    private bool replacementArchived;
    private bool uploadsStopped;       // 이번 실행에서는 올리지 않는다(바꾸지 못함)
    private bool conflictUnresolved;   // ③ 서버와 이 기기가 둘 다 진행했다. 이번 실행에서는 올리지 않는다(고르는 창은 B2)

    // local: 세이브를 읽고 복구한 그 저장소. uploads: 명령 서비스(세이브 올리기 줄). restorer: 서버의 세이브로 진행도를 바꾸는 쪽.
    // intervalSeconds: 올리기 사이의 최소 간격(0보다 큼). loaded: 시작할 때 읽은 세이브(기준 번호의 처음 값, 세이브가 없었으면 새 데이터).
    public ServerSaveStorage(ISaveStorage local, ISaveUploads uploads, IProgressRestorer restorer, Func<double> realtime, double intervalSeconds,
        PlayerSaveData loaded)
    {
        this.local = local ?? throw new ArgumentNullException(nameof(local));
        this.uploads = uploads ?? throw new ArgumentNullException(nameof(uploads));
        this.restorer = restorer ?? throw new ArgumentNullException(nameof(restorer));
        this.realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        if (!(intervalSeconds > 0d) || double.IsInfinity(intervalSeconds))
            throw new ArgumentOutOfRangeException(nameof(intervalSeconds), intervalSeconds, "올리기 간격은 0보다 큰 유한한 수여야 합니다.");
        if (loaded == null) throw new ArgumentNullException(nameof(loaded));
        if (loaded.serverSaveNumber < 0) throw new ArgumentOutOfRangeException(nameof(loaded), loaded.serverSaveNumber, "서버 세이브 번호는 0 이상입니다.");
        this.intervalSeconds = intervalSeconds;
        startProgress = loaded.Clone();
        ConfirmedNumber = loaded.serverSaveNumber;
    }

    // 서버가 이번 실행에서 마지막으로 보관했다고 답한 세이브의 번호(0 = 아직). 개발자 도구와 시험이 본다.
    public long LastSavedNumber { get; private set; }
    // 기준 번호: 이 기기의 진행도가 이어진 서버 세이브의 번호(0 = 서버와 맞춘 적 없음).
    public long ConfirmedNumber { get; private set; }
    public bool HasPending => pending != null;
    public bool IsSending => sending != null;
    public bool IsReplacing => replacement != null;
    public bool UploadsStopped => uploadsStopped;
    public bool HasUnresolvedConflict => conflictUnresolved;

    public SaveLoadResult Load() => local.Load();

    public bool TryRecover(SaveRecovery recovery, out string error) => local.TryRecover(recovery, out error);

    public void Delete() => local.Delete();

    public bool TryArchive(PlayerSaveData data, SaveReplaceReason reason, out string error) => local.TryArchive(data, reason, out error);

    // 기준 번호를 찍어(다음 실행이 이어 간다) 올릴 것을 먼저 정해 두고(로컬 쓰기가 실패해도 서버 사본은 남는다) 로컬에 쓴다.
    public IEnumerator Save(PlayerSaveData data)
    {
        PlayerSaveData stamped = data?.Clone();
        if (stamped != null) stamped.serverSaveNumber = ConfirmedNumber;
        Offer(stamped);
        IEnumerator write = local.Save(stamped);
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
        if (replacement != null)
        {
            ContinueReplacement();
            return;
        }
        if (CanSend && realtime() >= nextSendAt) Send();
    }

    public void Flush()
    {
        local.Flush();
        if (CollectFinished() && CanSend) Send();
    }

    private bool CanSend => pending != null && replacement == null && !uploadsStopped && !conflictUnresolved;

    // 보내는 중인 것이 끝났으면 결과를 반영한다. 보낼 수 있는 상태면(보내는 중이 아님) true.
    private bool CollectFinished()
    {
        if (sending == null) return true;
        if (!sending.IsCompleted) return false;

        CommandResult<SaveUploadResult> result = sending.Result;
        sending = null;
        Complete(result);
        sendingData = null;
        return true;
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
        stamped.serverSaveNumber = ConfirmedNumber;
        pending = null;
        if (!PlayerSaveFormat.TrySerialize(stamped, prettyPrint: false, out string json, out string error))
        {
            Debug.LogError($"[ServerSaveStorage] 올릴 세이브를 만들지 못했습니다: {error}"); // Offer가 검사했다: 결함
            return;
        }

        sendingData = stamped;
        nextSendAt = realtime() + intervalSeconds;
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
            unknownUploads.Clear(); // 받아졌다면 이 올리기가 충돌했을 것이다: 모르던 것은 받아지지 않았다
            GameLog.Trace($"[ServerSaveStorage] 서버가 세이브 #{result.Value.SaveNumber}로 보관함");
            return;
        }

        if (result.Status == CommandStatus.Rejected)
        {
            switch (result.Reason)
            {
                case ServerRejectReason.ProgressRejected:
                    Debug.LogWarning("[ServerSaveStorage] 서버가 진행도를 받지 않았습니다(진행도 검사). 서버에 마지막으로 저장된 진행도로 되돌립니다.");
                    BeginReplacement(result.Value, SaveReplaceReason.Rejected);
                    return;
                case ServerRejectReason.SaveConflict:
                    HandleConflict(result.Value);
                    return;
                case ServerRejectReason.InvalidSave:
                case ServerRejectReason.RequestMismatch:
                    // 같은 것을 보내면 같은 답이다(코드나 형식의 문제). 로컬은 그대로라 잃는 것은 없다.
                    Debug.LogError($"[ServerSaveStorage] 서버가 세이브를 받지 않았습니다({result.Reason}). 이 세이브는 다시 보내지 않습니다.");
                    return;
            }
        }

        // 연결 끊김·시간 초과는 결과를 모른다(받아졌을 수 있다). 서버 점검·서버 오류·Busy는 처리되지 않았다. 모두 다음 간격에 다시.
        if (result.Status == CommandStatus.NetworkError || result.Status == CommandStatus.Timeout) RememberUnknown(sendingData);
        if (pending == null) pending = sendingData;
        GameLog.Trace($"[ServerSaveStorage] 세이브 올리기 실패({result}), 다음 간격에 다시 보냄");
    }

    private void RememberUnknown(PlayerSaveData data)
    {
        unknownUploads.Add(data);
        if (unknownUploads.Count > UnknownUploadMemory) unknownUploads.RemoveAt(0);
    }

    // 충돌: 서버에 이 기기가 모르는 세이브가 있다(①②③은 위 설명).
    private void HandleConflict(SaveUploadResult conflict)
    {
        if (!TryReadServerSave(conflict, out PlayerSaveData server)) return;

        if (IsUploadedByThisDevice(server))
        {
            Debug.LogWarning($"[ServerSaveStorage] 서버의 세이브 #{conflict.SaveNumber}는 이 기기가 올린 것입니다(응답을 받지 못했거나 번호를 적기 전에 꺼짐). 그 번호로 이어 갑니다.");
            ConfirmedNumber = conflict.SaveNumber;
            unknownUploads.Clear();
            // 충돌을 낸 세이브가 서버의 것보다 새로우면 새 기준 번호로 곧 다시 보낸다(그 사이 새로 저장했으면 새 것).
            if (pending == null && !PlayerSaveFormat.SameProgress(sendingData, server)) pending = sendingData;
            nextSendAt = double.NegativeInfinity;
            return;
        }

        if (PlayerSaveFormat.IsInitial(sendingData))
        {
            Debug.LogWarning($"[ServerSaveStorage] 이 기기의 진행도는 처음 상태이고 서버에 진행도(#{conflict.SaveNumber})가 있습니다. 서버의 진행도를 받습니다.");
            StartReplacement(server, conflict.SaveNumber, SaveReplaceReason.Received);
            return;
        }

        conflictUnresolved = true;
        Debug.LogWarning($"[ServerSaveStorage] 서버(#{conflict.SaveNumber})와 이 기기가 둘 다 진행했습니다. 어느 쪽도 덮지 않고 이번 실행에서는 서버에 올리지 않습니다" +
                         "(로컬 저장은 그대로, 고르는 창은 다음 단계).");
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

    private void BeginReplacement(SaveUploadResult answer, SaveReplaceReason reason)
    {
        if (TryReadServerSave(answer, out PlayerSaveData server)) StartReplacement(server, answer.SaveNumber, reason);
    }

    private void StartReplacement(PlayerSaveData server, long number, SaveReplaceReason reason)
    {
        replacement = new Replacement(server, number, reason);
        replacementArchived = false;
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

    // 보관(한 번) → 바꾸기(전환 중이면 다음 Tick에 다시) → 기준 번호, 올릴 것 비우기 → 안내.
    private void ContinueReplacement()
    {
        if (!replacementArchived)
        {
            if (!local.TryArchive(restorer.CurrentProgress(), replacement.Reason, out string archiveError))
            {
                StopUploads($"지금 진행도를 보관하지 못해 서버의 진행도로 바꾸지 않습니다: {archiveError}");
                return;
            }
            replacementArchived = true;
        }

        switch (restorer.TryRestore(replacement.Save, out string error))
        {
            case SnapshotLoad.Loaded:
                SaveReplaceReason reason = replacement.Reason;
                ConfirmedNumber = replacement.Number;
                replacement = null;
                pending = null; // 바꾸기 전 진행도의 것. 바꾼 진행도는 스테이지 입장의 저장이 올린다
                unknownUploads.Clear();
                Debug.LogWarning($"[ServerSaveStorage] 서버의 세이브 #{ConfirmedNumber}로 진행도를 바꿨습니다({reason}, 바꾸기 전의 진행도는 기기에 보관).");
                restorer.NotifyRestored(reason);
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
        uploadsStopped = true;
        Debug.LogError($"[ServerSaveStorage] {reason}. 이번 실행에서는 서버에 올리지 않습니다(로컬 저장은 그대로, 다음 실행이 다시 올린다).");
    }
}

// 서버의 세이브로 진행도를 바꾸는 이유(보관 폴더와 안내가 다르다).
public enum SaveReplaceReason
{
    Rejected, // 서버가 진행도 검사에서 받지 않아 마지막으로 받은 세이브로 되돌림(8-18). 보관: rejected/
    Received, // 이 기기는 처음 상태이고 서버에 진행도가 있어 받음(8-19). 보관: replaced/
}
