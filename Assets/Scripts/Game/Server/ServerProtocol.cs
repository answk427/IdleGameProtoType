using System;
using UnityEngine;

// 클라이언트와 서버의 약속(docs/SERVER_DESIGN.md 8-5): 요청, 응답, 거절 이유. 진짜 서버로 바꿀 때 이 모양은 그대로다.
// 메시지는 기본 형식만 담는 직렬화 대상이다(JsonUtility, 필드 이름 = 키). 가짜 서버도 JSON으로 한 번 거쳐 넘겨서(ServerMessage.Copy)
// 네트워크처럼 경계에서 복사되고 직렬화되지 않는 값이 섞이면 바로 드러난다.
// enum 번호는 메시지에 정수로 실리므로 바꾸지 않는다.

public enum ServerRequestKind
{
    StateQuery = 1,    // 서버 소유 상태 전부를 다시 받는다(시작, 포기 뒤, 개발자 도구)
    Gacha = 2,         // 뽑기(상품 id). 요청 하나 = 보석 차감 한 번
    ClaimFreeGems = 3, // 무료 보석 받기(서버 시각 기준)
    UploadSave = 4,    // 세이브(세이브 형식의 JSON)를 계정의 세이브로 보관한다(ServerSaveStorage가 뒤에서, docs/SERVER_DESIGN.md 8-17)
    LoadAccount = 5,   // 계정 전부를 받는다: 서버 소유 상태 + 계정의 세이브(시작할 때 게임을 만들기 전에, 8-20)
}

public enum ServerRejectReason
{
    None = 0,
    NotEnoughGems = 1,   // 보석이 모자람
    UnknownProduct = 2,  // 서버가 모르는 상품(클라이언트 데이터가 옛것)
    NotReady = 3,        // 무료 보석을 받을 시각 전
    RequestMismatch = 4, // 같은 요청 ID에 다른 내용(코드 오류)
    ServerError = 5,     // 이 요청을 처리하지 못함(DB에 쓰지 못함 등). 서버는 요청을 받고 있다
    Unavailable = 6,     // 서버가 요청을 받지 않는 상태(점검, 고장: 가짜 서버 DB를 읽지 못함). 상태를 주지 않는다
    InvalidSave = 7,     // 서버가 받을 수 없는 세이브(세이브 형식 검사 실패, 더 새 형식, 되돌릴 세이브가 없는데 검사를 통과하지 못함). 판정이다
    ProgressRejected = 8, // 진행도가 서버의 검사(범위, 증가 상한)를 통과하지 못함. 응답에 되돌릴 세이브(serverSaveJson)가 있다. 판정이다(8-18)
    SaveConflict = 9,     // 올린 세이브의 기준 번호가 서버의 지금 세이브 번호가 아님(서버에 이 기기가 모르는 세이브가 있다). 응답에 서버의 세이브. 판정이다(8-19)
}

// ServerError와 Unavailable은 판정이 아니다(서버가 결정하지 못했다). 서버는 이 둘을 요청 ID 기록에 남기지 않아서,
// 같은 ID로 다시 오면 다시 처리해 본다(서버가 돌아온 뒤 같은 요청이 처리된다). 클라이언트의 연결 상태는 Unavailable이면
// ServerConnection.Unavailable이다(docs/SERVER_DESIGN.md 8-16).

[Serializable]
public class ServerRequest
{
    // 명령 하나에 하나. 자동 재시도와 사용자의 "다시 시도"가 같은 ID를 쓴다. 서버는 처리한 ID면 다시 처리하지 않고 처음 응답을 준다.
    public string requestId;
    public ServerRequestKind kind;
    public int productId; // 뽑기 상품(GachaDatabase id). 다른 명령은 0
    // 올리는 세이브(UploadSave): 세이브 형식(PlayerSaveFormat)의 JSON 문자열. 세이브 형식이 바뀌어도 프로토콜은 그대로다. 다른 명령은 빈 글
    public string saveJson = "";
    // 올리는 세이브가 이어진 서버 세이브의 번호(UploadSave, 8-19). 서버의 지금 번호와 다르면 SaveConflict. 0 = 서버와 맞춘 적 없음
    public long baseSaveNumber;

    public ServerRequest() { }

    public ServerRequest(string requestId, ServerRequestKind kind, int productId = 0, string saveJson = null, long baseSaveNumber = 0)
    {
        this.requestId = requestId;
        this.kind = kind;
        this.productId = productId;
        this.saveJson = saveJson ?? "";
        this.baseSaveNumber = baseSaveNumber;
    }

    // 같은 요청 ID로 온 두 요청의 내용이 같은가(다르면 RequestMismatch). JsonUtility는 null을 빈 글로 쓰므로 둘을 같게 본다.
    public bool SameContentAs(ServerRequest other) =>
        other != null && kind == other.kind && productId == other.productId && (saveJson ?? "") == (other.saveJson ?? "") &&
        baseSaveNumber == other.baseSaveNumber;

    public override string ToString()
    {
        switch (kind)
        {
            case ServerRequestKind.Gacha: return $"{kind}({productId}) #{requestId}";
            case ServerRequestKind.UploadSave: return $"{kind}({(saveJson ?? "").Length}자, 기준 #{baseSaveNumber}) #{requestId}";
            default: return $"{kind} #{requestId}";
        }
    }
}

[Serializable]
public class ServerResponse
{
    public string requestId;
    public bool accepted;                // 받음 / 거절
    public ServerRejectReason reason;    // 거절 이유(받으면 None)
    public GachaPullData[] pulls = new GachaPullData[0]; // 뽑기 결과(뽑은 순서)
    public long gemsReceived;            // 무료 보석으로 받은 양
    public long saveNumber;              // 세이브를 받으면 서버가 보관한 그 세이브의 번호(계정마다 1부터, 받을 때마다 +1). 거절·계정 받기면 지금 번호
    // ProgressRejected·SaveConflict·LoadAccount면 서버가 지금 보관한 세이브(세이브 형식 JSON)와 그것을 받은 서버 시각.
    // 아니면(또는 보관한 세이브가 없으면) 빈 글과 0
    public string serverSaveJson = "";
    public long serverSavedAt;
    // 바뀐 뒤의 전체 상태. 거절에도 실린다(캐시가 낡아 보석이 모자랐다면 실제 값으로 맞춘다).
    // 서버가 상태를 줄 수 없으면(고장) hasState가 false다(JsonUtility는 null을 쓰지 않는다).
    public bool hasState;
    public ServerStateData state = new ServerStateData();
    public long serverTime;              // 응답을 만든 서버 시각(UTC, Unix 밀리초). 클라이언트의 서버 시각 추정(ServerClock)이 쓴다

    public override string ToString() => accepted ? $"받음 #{requestId} (리비전 {(hasState ? state.revision : -1)})" : $"거절 {reason} #{requestId}";
}

[Serializable]
public class GachaPullData
{
    public int equipmentId;
    public bool isNew; // 이 뽑기 전에는 없던 장비(10회 안에서 같은 장비가 또 나오면 두 번째부터는 false)

    public GachaPullData() { }

    public GachaPullData(int equipmentId, bool isNew)
    {
        this.equipmentId = equipmentId;
        this.isNew = isNew;
    }
}

public static class ServerMessage
{
    // 메시지를 JSON으로 한 번 거친 사본(네트워크를 흉내 내는 경계 복사).
    public static T Copy<T>(T message) where T : class =>
        message == null ? null : JsonUtility.FromJson<T>(JsonUtility.ToJson(message));
}
