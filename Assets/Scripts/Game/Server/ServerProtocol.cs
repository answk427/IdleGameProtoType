using System;
using UnityEngine;

// 클라이언트와 서버의 약속(docs/SERVER_DESIGN.md 8-5, 8-22): 요청, 응답, 거절 이유, 명령별 내용. 진짜 서버로 바꿀 때 이 모양은 그대로다.
//
// 메시지는 봉투와 내용으로 나뉜다.
// - 봉투(ServerRequest, ServerResponse): 모든 명령이 같이 쓰는 칸(요청 ID, 종류, 받음·거절과 이유, 바뀐 뒤의 서버 소유 상태, 서버 시각).
// - 내용(body): 그 명령만의 칸. 명령마다 요청·응답 형식이 따로 있고(GachaRequestBody 등), 봉투에는 그 JSON이 글로 실린다.
//   어느 명령이 어느 형식을 쓰는지는 명령 정의(ServerApi) 한 곳에 있다. 클라이언트(명령 서비스)와 서버가 같은 정의로 쓰고 읽으므로
//   형식이 어긋나면 컴파일되지 않는다. 명령을 더할 때는 내용 형식 둘과 정의 한 줄을 더한다(다른 명령의 칸을 건드리지 않는다).
//   예전에는 모든 명령의 칸이 요청·응답 클래스 하나에 같이 있었다: 다른 명령의 칸을 읽어도 컴파일됐고, 칸을 더할 때마다
//   "같은 내용인가"의 비교(SameContentAs)를 손으로 맞춰야 했다.
//
// 모두 기본 형식만 담는 직렬화 대상이다(JsonUtility, 필드 이름 = 키). 가짜 서버도 JSON으로 한 번 거쳐 넘겨서(ServerMessage.Copy)
// 네트워크처럼 경계에서 복사되고 직렬화되지 않는 값이 섞이면 바로 드러난다.
// enum 번호는 메시지에 정수로 실리므로 바꾸지 않는다.

public enum ServerRequestKind
{
    StateQuery = 1,    // 서버 소유 상태 전부를 다시 받는다(시작, 포기 뒤, 다시 앞으로 올 때, 개발자 도구)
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
    ProgressRejected = 8, // 진행도가 서버의 검사(범위, 증가 상한)를 통과하지 못함. 응답에 되돌릴 세이브가 있다. 판정이다(8-18)
    SaveConflict = 9,     // 올린 세이브의 기준 번호가 서버의 지금 세이브 번호가 아님(서버에 이 기기가 모르는 세이브가 있다). 응답에 서버의 세이브. 판정이다(8-19)
}

// ServerError와 Unavailable은 판정이 아니다(서버가 결정하지 못했다). 서버는 이 둘을 요청 ID 기록에 남기지 않아서,
// 같은 ID로 다시 오면 다시 처리해 본다(서버가 돌아온 뒤 같은 요청이 처리된다). 클라이언트의 연결 상태는 Unavailable이면
// ServerConnection.Unavailable이다(docs/SERVER_DESIGN.md 8-16).

// ── 봉투 ──

[Serializable]
public class ServerRequest
{
    // 명령 하나에 하나. 자동 재시도와 사용자의 "다시 시도"가 같은 ID를 쓴다. 서버는 처리한 ID면 다시 처리하지 않고 처음 응답을 준다.
    public string requestId;
    public ServerRequestKind kind;
    // 그 명령의 요청 내용(ServerApi의 요청 형식을 JSON으로 쓴 글). 내용이 없는 명령은 빈 글.
    public string body = "";

    public ServerRequest() { }

    public ServerRequest(string requestId, ServerRequestKind kind, string body = "")
    {
        this.requestId = requestId;
        this.kind = kind;
        this.body = body ?? "";
    }

    // 같은 요청 ID로 온 두 요청의 내용이 같은가(다르면 RequestMismatch). 종류와 내용 전체를 본다: 명령의 칸을 더해도 여기는 그대로다.
    // JsonUtility는 null을 빈 글로 쓰므로 둘을 같게 본다.
    public bool SameContentAs(ServerRequest other) => other != null && kind == other.kind && (body ?? "") == (other.body ?? "");

    public override string ToString() => string.IsNullOrEmpty(body) ? $"{kind} #{requestId}" : $"{kind}({body.Length}자) #{requestId}";
}

[Serializable]
public class ServerResponse
{
    public string requestId;
    public bool accepted;                // 받음 / 거절
    public ServerRejectReason reason;    // 거절 이유(받으면 None)
    // 그 명령의 응답 내용(ServerApi의 응답 형식을 JSON으로 쓴 글). 내용이 없으면 빈 글.
    // 거절에도 내용을 싣는 명령이 있다(세이브 올리기의 ProgressRejected·SaveConflict: 서버가 지금 보관한 세이브).
    public string body = "";
    // 바뀐 뒤의 전체 상태. 거절에도 실린다(클라이언트가 아는 보석이 낡았다면 실제 값으로 맞춘다).
    // 서버가 상태를 줄 수 없으면(고장) hasState가 false다(JsonUtility는 null을 쓰지 않는다).
    public bool hasState;
    public ServerStateData state = new ServerStateData();
    // 이 응답을 보낸 서버 시각(UTC, Unix 밀리초). 클라이언트의 서버 시각 추정(ServerClock)이 쓴다.
    // 서버는 보낼 때 찍는다: 같은 요청 ID의 재전송(기록해 둔 처음 응답)도 지금 시각이다(docs/SERVER_DESIGN.md 8-22).
    public long serverTime;

    public override string ToString() => accepted ? $"받음 #{requestId} (리비전 {(hasState ? state.revision : -1)})" : $"거절 {reason} #{requestId}";
}

// ── 명령별 내용 ──

// 내용이 없는 요청·응답(상태 조회, 무료 보석·계정 받기의 요청). 봉투의 body는 빈 글이다.
[Serializable]
public sealed class NoBody
{
}

[Serializable]
public sealed class GachaRequestBody
{
    public int productId; // 뽑기 상품(GachaDatabase id)
}

[Serializable]
public sealed class GachaResponseBody
{
    public GachaPullData[] pulls = new GachaPullData[0]; // 뽑기 결과(뽑은 순서)
}

[Serializable]
public sealed class FreeGemsResponseBody
{
    public long gemsReceived; // 받은 보석
}

[Serializable]
public sealed class UploadSaveRequestBody
{
    // 올리는 세이브: 세이브 형식(PlayerSaveFormat)의 JSON 문자열. 세이브 형식이 바뀌어도 프로토콜은 그대로다.
    public string saveJson = "";
    // 올리는 세이브가 이어진 서버 세이브의 번호(8-19). 서버의 지금 번호와 다르면 SaveConflict. 0 = 서버와 맞춘 적 없음
    public long baseSaveNumber;
}

// 계정의 세이브: 세이브 올리기와 계정 받기의 응답 내용.
// - 세이브 올리기를 받음: saveNumber = 서버가 보관한 그 세이브의 번호(계정마다 1부터, 받을 때마다 +1). 나머지는 비어 있다.
// - 세이브 올리기의 ProgressRejected·SaveConflict, 계정 받기: 서버가 지금 보관한 세이브(번호, 세이브 형식 JSON, 받은 서버 시각).
//   보관한 세이브가 없으면 빈 글과 0이고 번호는 지금 번호다(초기화 뒤에도 이어 센다).
[Serializable]
public sealed class AccountSaveBody
{
    public long saveNumber;
    public string serverSaveJson = "";
    public long serverSavedAt;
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

// ── 명령 정의 ──

// 명령 하나의 정의: 종류와 그 명령의 요청·응답 내용 형식. 클라이언트와 서버가 같은 정의로 내용을 쓰고 읽는다.
public sealed class ServerCommand<TRequest, TResponse>
    where TRequest : class, new()
    where TResponse : class, new()
{
    internal ServerCommand(ServerRequestKind kind)
    {
        Kind = kind;
    }

    public ServerRequestKind Kind { get; }

    // 이 명령의 요청(클라이언트). 내용이 없는 명령은 body를 주지 않는다.
    public ServerRequest NewRequest(string requestId, TRequest body = null) => new ServerRequest(requestId, Kind, Write(body));

    // 요청의 내용(서버). 다른 명령의 요청을 넘기면 코드 오류다.
    public TRequest RequestOf(ServerRequest request)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (request.kind != Kind) throw new ArgumentException($"{Kind}의 정의로 {request.kind} 요청을 읽을 수 없습니다.", nameof(request));
        return Read<TRequest>(request.body);
    }

    // 응답에 이 명령의 내용을 싣는다(서버).
    public void SetResponse(ServerResponse response, TResponse body)
    {
        if (response == null) throw new ArgumentNullException(nameof(response));
        response.body = Write(body);
    }

    // 응답의 내용(클라이언트). 내용이 없는 응답(내용을 싣지 않는 거절 등)은 기본값이다.
    public TResponse ResponseOf(ServerResponse response)
    {
        if (response == null) throw new ArgumentNullException(nameof(response));
        return Read<TResponse>(response.body);
    }

    private static string Write<T>(T body) where T : class => body == null || typeof(T) == typeof(NoBody) ? "" : JsonUtility.ToJson(body);

    private static T Read<T>(string json) where T : class, new() => string.IsNullOrEmpty(json) ? new T() : JsonUtility.FromJson<T>(json);
}

// 이 게임의 서버 명령 전부. 종류(ServerRequestKind)마다 정의가 하나다(구조 테스트가 본다).
public static class ServerApi
{
    public static readonly ServerCommand<NoBody, NoBody> StateQuery = new ServerCommand<NoBody, NoBody>(ServerRequestKind.StateQuery);
    public static readonly ServerCommand<GachaRequestBody, GachaResponseBody> Gacha =
        new ServerCommand<GachaRequestBody, GachaResponseBody>(ServerRequestKind.Gacha);
    public static readonly ServerCommand<NoBody, FreeGemsResponseBody> ClaimFreeGems =
        new ServerCommand<NoBody, FreeGemsResponseBody>(ServerRequestKind.ClaimFreeGems);
    public static readonly ServerCommand<UploadSaveRequestBody, AccountSaveBody> UploadSave =
        new ServerCommand<UploadSaveRequestBody, AccountSaveBody>(ServerRequestKind.UploadSave);
    public static readonly ServerCommand<NoBody, AccountSaveBody> LoadAccount =
        new ServerCommand<NoBody, AccountSaveBody>(ServerRequestKind.LoadAccount);
}

public static class ServerMessage
{
    // 메시지를 JSON으로 한 번 거친 사본(네트워크를 흉내 내는 경계 복사).
    public static T Copy<T>(T message) where T : class =>
        message == null ? null : JsonUtility.FromJson<T>(JsonUtility.ToJson(message));
}
