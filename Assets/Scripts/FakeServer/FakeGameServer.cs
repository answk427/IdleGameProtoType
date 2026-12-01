using System;
using System.Collections.Generic;

// 기기 안의 가짜 서버(docs/SERVER_DESIGN.md 5장, 8-5). "다른 기계"라 어셈블리를 따로 둔다(FakeServer: App과 DevTools만 참조).
// 클라이언트는 서버 접점(IGameServer)만 안다. 진짜 서버로 바꿀 때 바뀌는 것은 조립 지점의 한 줄이다.
//
// - 판정: 보석 차감, 뽑기(GachaOdds의 정수 굴림, 뽑기 난수), 무료 보석(서버 시각 IClock 기준)을 여기서 한다.
// - 계정의 세이브(8-17): 받은 세이브를 세이브 형식으로 읽을 수 있으면 보관하고 번호를 +1 한다(앞의 세이브는 기록으로 남긴다).
//   읽을 수 없으면 InvalidSave(판정). 서버 소유 상태는 바뀌지 않는다(리비전 그대로).
//   먼저 기준 번호를 본다(8-19): 보관한 세이브가 있는데 올린 세이브의 기준 번호가 지금 번호가 아니면 받지 않고 SaveConflict와 서버의 세이브.
//   그다음 이상치 검사(ProgressCheck, 8-18): 통과하지 못하면 ProgressRejected와 되돌릴 세이브(마지막으로 받은 세이브).
//   되돌릴 세이브가 없으면 InvalidSave다. 받으면 검사 기준을 올린다.
// - 시각: 요청은 보낸 시각 + 지연의 절반에 처리되고, 응답은 보낸 시각 + 지연에 도착한다. 도착한 결과는 Pump에서 콜백으로 낸다.
//   지연·유실은 통신 흉내(NetworkSimulation)이고 유실을 정하는 난수는 뽑기 난수와 따로다(유실률을 바꿔도 같은 시드의 뽑기가 같다).
// - 요청 ID: 처리한 요청의 ID → 요청 내용과 응답, 최근 RequestLogCapacity개. 같은 ID가 다시 오면 다시 처리하지 않고 처음 응답을 준다
//   (응답의 서버 시각만 보낼 때 새로 찍는다).
//   기록은 메모리에만 있다: 같은 ID를 다시 보내는 클라이언트(한 명령의 재시도)와 같은 프로세스라 함께 끝난다(S8).
// - 저장: 상태를 바꿀 때마다 DB 파일에 원자적으로 쓴다. 쓰지 못하면 그 변경을 확정하지 않고 ServerError로 거절한다.
//   DB를 읽지 못하면 새 계정으로 대신하지 않는다: 고장 상태로 모든 요청을 Unavailable(상태 없음)로 거절하고 파일을 건드리지 않는다.
//   스스로 벗어나지 않는다(진짜 DB처럼 멈춘다). 벗어나는 길은 관리 명령의 서버 초기화(백업 뒤)뿐이다.
// - 리비전: 상태를 바꿀 때마다 +1. 서버 초기화도 바꾸는 것이라 +1이다(줄면 클라이언트의 순서 규칙이 이번 실행의 응답을 버린다).
// - 관리 명령(보석 지급, 서버 초기화, 통신 흉내)은 서버 접점을 지나지 않는 서버 쪽 일이다. 개발자 도구만 쓴다.
public sealed class FakeGameServer : IGameServer
{
    public const int RequestLogCapacity = 128;

    private readonly FakeServerDatabase database;
    private readonly EquipmentDatabase equipment;
    private readonly GachaDatabase products;
    private readonly FakeServerRules rules;
    private readonly ProgressCheck progressCheck;
    private readonly IClock clock;
    private readonly Func<double> realtime;
    private readonly Random gachaRandom;
    private readonly Random networkRandom;

    private readonly List<Pending> queue = new List<Pending>(); // 시각 순(같으면 넣은 순)
    private long sequence;

    private readonly Dictionary<string, Record> records = new Dictionary<string, Record>();
    private readonly Queue<string> recordOrder = new Queue<string>();

    private readonly Subject<FakeServerCommit> committed = new Subject<FakeServerCommit>();

    private ServerStateData state; // 고장이면 null
    private FakeServerSaveRecord saveRecord; // 계정의 세이브(받은 적 없으면 빈 기록). 고장이면 null
    private NetworkSimulation network;

    // realtime: 단조 실제 시간(초, 앱은 Time.realtimeSinceStartupAsDouble). 보낸 시각과 Pump의 지금이 같은 원천이어야 한다.
    // clock: 서버 시각(무료 보석, 세이브를 받은 시각). seed: 뽑기·유실 난수(앱은 실행마다 무작위, 시험은 고정).
    // progressCheck: 세이브를 받기 전의 이상치 검사(서버의 데이터 + 서버 전용 규칙).
    public FakeGameServer(FakeServerDatabase database, EquipmentDatabase equipment, GachaDatabase products,
        FakeServerRules rules, ProgressCheck progressCheck, NetworkSimulation network, IClock clock, Func<double> realtime, int seed)
    {
        this.database = database ?? throw new ArgumentNullException(nameof(database));
        this.progressCheck = progressCheck ?? throw new ArgumentNullException(nameof(progressCheck));
        this.equipment = equipment ?? throw new ArgumentNullException(nameof(equipment));
        this.products = products ?? throw new ArgumentNullException(nameof(products));
        this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
        this.realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        this.rules = rules;
        Network = network;
        gachaRandom = new Random(seed);
        networkRandom = new Random(unchecked(seed * 486187739 + 1));

        LoadAccount();
    }

    // 고장(DB를 읽지 못함). 모든 요청이 Unavailable이다. 서버 초기화(백업 뒤)로만 벗어난다.
    public bool IsBroken => state == null;
    public string BrokenReason { get; private set; }

    // 통신 흉내. 바꾸면 그 뒤에 보내는 요청부터 따른다(이미 날아가는 요청의 시각은 그대로).
    public NetworkSimulation Network
    {
        get => network;
        set
        {
            var errors = new List<string>();
            value.CollectErrors(errors);
            if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(value));
            network = value;
        }
    }

    // 서버가 상태를 확정할 때마다(뽑기, 무료 보석, 관리 명령) 알린다. 시험의 불변식과 개발자 도구의 기록이 본다.
    public Observable<FakeServerCommit> Committed => committed;

    // 지금 서버 상태의 사본(고장이면 null). 관리용 읽기다. 클라이언트는 응답으로만 받는다.
    public ServerStateData CreateSnapshot() => state?.Clone();

    // 계정 세이브의 사본(고장이면 null). 관리용 읽기다(시험, 사본 플레이). 클라이언트는 계정 받기·세이브 올리기의 응답으로만 받는다.
    public FakeServerSaveRecord CreateSaveSnapshot() => saveRecord?.Clone();

    // 지금 보관한 세이브의 번호(없거나 고장이면 0). 개발자 도구의 상태 줄이 자주 읽어서 사본을 만들지 않는다.
    public long SavedNumber => saveRecord != null && saveRecord.hasSave ? saveRecord.saveNumber : 0;

    // ── 서버 접점 ──

    public void Send(ServerRequest request, Action<ServerResponse> onResponse, Action onFailed)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (onResponse == null) throw new ArgumentNullException(nameof(onResponse));
        if (onFailed == null) throw new ArgumentNullException(nameof(onFailed));

        double sentAt = realtime();
        ServerRequest copy = ServerMessage.Copy(request);

        // 흉내 난수는 보낼 때마다 같은 수만큼 쓴다(설정과 무관하게 같은 순서).
        bool requestLost = networkRandom.NextDouble() < network.RequestLossRate;
        bool responseLost = networkRandom.NextDouble() < network.ResponseLossRate;

        if (network.Offline)
        {
            Enqueue(new Pending(sentAt, PendingKind.Fail, copy, null, onFailed, 0d, false));
            return;
        }
        if (requestLost) return;

        double latency = network.LatencySeconds;
        Enqueue(new Pending(sentAt + latency * 0.5d, PendingKind.Arrive, copy, onResponse, onFailed, sentAt + latency, responseLost));
    }

    public void Pump() => Run(realtime());

    // 일시정지·종료 직전(8-20): 쌓인 것을 시각과 상관없이 모두 처리한다(도착 → 처리 → 응답 순서는 그대로, 사라질 응답은 사라진다).
    public void Flush() => Run(double.PositiveInfinity);

    private void Run(double until)
    {
        while (queue.Count > 0 && queue[0].Time <= until)
        {
            Pending next = queue[0];
            queue.RemoveAt(0);

            switch (next.Kind)
            {
                case PendingKind.Arrive:
                    ServerResponse response = Handle(next.Request);
                    // 응답은 보낼 때 시각을 찍는다(한 곳). 같은 요청 ID의 재전송도 지금 시각이다: 기록해 둔 처음 응답의 시각을 그대로 주면
                    // 클라이언트의 서버 시각 추정이 그만큼 뒤로 간다(docs/SERVER_DESIGN.md 8-22).
                    response.serverTime = clock.UtcNowMilliseconds;
                    if (!next.ResponseLost)
                        Enqueue(new Pending(next.DeliverAt, PendingKind.Deliver, next.Request, next.OnResponse, null, 0d, false, response));
                    break;
                case PendingKind.Deliver:
                    next.OnResponse(ServerMessage.Copy(next.Response));
                    break;
                case PendingKind.Fail:
                    next.OnFailed();
                    break;
            }
        }
    }

    // ── 관리 명령(개발자 도구) ──

    // 보석을 더한다(서버 쪽 일). 부른 쪽은 클라이언트가 상태 조회로 받게 한다.
    public bool TryGrantGems(long amount, out string error)
    {
        if (amount <= 0) { error = "보석은 1 이상 더합니다."; return false; }
        if (IsBroken) { error = $"서버가 고장 상태입니다: {BrokenReason}"; return false; }
        if (state.gems > long.MaxValue - amount) { error = "보석이 표현할 수 있는 범위를 넘습니다."; return false; }

        ServerStateData next = state.Clone();
        next.gems += amount;
        next.revision++;
        if (!TryCommit(next, null, null, out error)) return false;
        return true;
    }

    // 검사 기준을 지금 진행도까지 올린다(운영자가 진행도를 고친 것: 개발자 도구가 진행도를 바꾼 뒤 부른다, 8-18). 세이브는 보관하지 않는다
    // (뒤이어 클라이언트가 올린다). 기준은 올라가기만 하므로 그 사이 늦게 도착한 옛 세이브가 끌어내리지 않는다.
    public bool TryRaiseCheckBase(PlayerSaveData current, out string error)
    {
        if (current == null) { error = "진행도가 없습니다."; return false; }
        if (IsBroken) { error = $"서버가 고장 상태입니다: {BrokenReason}"; return false; }
        string range = progressCheck.FindRangeError(current);
        if (range != null) { error = $"데이터 범위 밖의 진행도입니다: {range}"; return false; }

        FakeServerSaveRecord next = saveRecord.Clone();
        next.checkBase = progressCheck.Raise(saveRecord.checkBase, current, clock.UtcNowMilliseconds);
        if (!database.TrySaveSave(next, out error)) return false;
        saveRecord = next;
        return true;
    }

    // 다른 기기가 올린 것처럼 이 진행도를 계정의 지금 세이브로 둔다(관리 명령, 개발자 도구의 "다른 기기 흉내", 8-19). 이 기기의 기준 번호는
    // 그대로라 다음 올리기가 SaveConflict를 받는다. 검사 기준도 올린다(다른 기기가 그만큼 진행했다).
    // checkRange = false: 데이터 범위를 보지 않는다. 새 버전 앱(스테이지가 더 있는 데이터)의 기기가 진행한 것을 흉내 낸다(8-21: 이 앱은 그 세이브를
    // 받지 못해 올리기를 멈추고 다시 접속을 묻는다). 세이브 형식은 언제나 본다(서버 DB가 읽을 수 있어야 한다).
    public bool TrySimulateOtherDevice(PlayerSaveData progress, out string error, bool checkRange = true)
    {
        if (progress == null) { error = "진행도가 없습니다."; return false; }
        if (IsBroken) { error = $"서버가 고장 상태입니다: {BrokenReason}"; return false; }
        string range = checkRange ? progressCheck.FindRangeError(progress) : null;
        if (range != null) { error = $"데이터 범위 밖의 진행도입니다: {range}"; return false; }
        if (!PlayerSaveFormat.TrySerialize(progress, prettyPrint: false, out string json, out error)) return false;

        long now = clock.UtcNowMilliseconds;
        FakeServerSaveRecord next = saveRecord.Accept(json, now);
        next.checkBase = progressCheck.Raise(saveRecord.checkBase, progress, now);
        if (!database.TrySaveSave(next, out error)) return false;
        saveRecord = next;
        return true;
    }

    // 보석·장비·무료 보석과 계정의 세이브를 처음 계정으로 되돌린다. 먼저 DB 파일 둘을 백업하고(계정 세이브는 backupPath에 .save를 붙인 자리),
    // 백업하지 못하면 바꾸지 않는다. 리비전과 세이브 번호는 이어서 센다. 고장 상태에서도 된다(고장 난 파일을 백업하고 새 계정으로 쓴다).
    // 클라이언트의 진행도는 그대로라, 다음에 올리는 세이브가 계정의 세이브가 된다.
    public bool TryResetAccount(string backupPath, out string error)
    {
        if (string.IsNullOrEmpty(backupPath)) { error = "백업 경로가 없습니다."; return false; }
        if (!database.TryBackup(backupPath, out error)) return false;

        // 계정 세이브부터 비운다. 상태 파일을 쓰지 못하면 초기화는 실패지만, 이미 쓴 계정 세이브는 메모리도 따라간다(메모리 = 파일).
        // 고장 상태였다면(state == null) 상태 파일을 쓰기 전까지 고장 그대로다.
        var clearedSave = new FakeServerSaveRecord { saveNumber = saveRecord != null ? saveRecord.saveNumber : 0 };
        if (!database.TrySaveSave(clearedSave, out error)) return false;
        if (state != null) saveRecord = clearedSave;
        ServerStateData next = NewAccount(state != null ? state.revision + 1 : 0);
        if (!database.TrySave(next, out error)) return false;

        state = next;
        saveRecord = clearedSave;
        BrokenReason = null;
        records.Clear();
        recordOrder.Clear();
        committed.OnNext(new FakeServerCommit(null, null, state.Clone()));
        return true;
    }

    // ── 판정 ──

    private ServerResponse Handle(ServerRequest request)
    {
        // 고장: 요청을 받지 않는다. 판정이 아니라 기록하지 않는다(이 앞에서 돌아가므로 Remember에 닿지 않는다).
        if (IsBroken) return Reject(request, ServerRejectReason.Unavailable, withState: false);
        if (string.IsNullOrEmpty(request.requestId)) return Reject(request, ServerRejectReason.RequestMismatch, withState: true);

        if (records.TryGetValue(request.requestId, out Record seen))
        {
            // 같은 ID: 다시 처리하지 않는다. 내용이 다르면 부르는 쪽의 코드 오류다.
            return seen.Request.SameContentAs(request) ? ServerMessage.Copy(seen.Response) : Reject(request, ServerRejectReason.RequestMismatch, withState: true);
        }

        ServerResponse response;
        switch (request.kind)
        {
            case ServerRequestKind.StateQuery:
                response = Accept(request, state);
                break;
            case ServerRequestKind.Gacha:
                response = HandleGacha(request);
                break;
            case ServerRequestKind.ClaimFreeGems:
                response = HandleFreeGems(request);
                break;
            case ServerRequestKind.UploadSave:
                response = HandleUploadSave(request);
                break;
            case ServerRequestKind.LoadAccount:
                // 계정 전부: 상태 + 지금 세이브(없으면 빈 글, 번호는 지금 번호: 초기화 뒤에도 이어 센다).
                response = Accept(request, state);
                ServerApi.LoadAccount.SetResponse(response, saveRecord.hasSave
                    ? CurrentSave()
                    : new AccountSaveBody { saveNumber = saveRecord.saveNumber });
                break;
            default:
                response = Reject(request, ServerRejectReason.RequestMismatch, withState: true);
                break;
        }

        // 판정이 아닌 거절(ServerError, Unavailable: 확정하지 못했다)은 기록하지 않는다: 같은 ID로 다시 보내면 다시 처리해 본다.
        if (IsDecision(response)) Remember(request, response);
        return response;
    }

    private ServerResponse HandleGacha(ServerRequest request)
    {
        GachaData product = products.GetById(ServerApi.Gacha.RequestOf(request).productId);
        if (product == null || product.PullCount < 1 || product.GemCost < 1) return Reject(request, ServerRejectReason.UnknownProduct, withState: true);
        if (state.gems < product.GemCost) return Reject(request, ServerRejectReason.NotEnoughGems, withState: true);

        GachaOdds odds;
        try
        {
            odds = new GachaOdds(equipment.Entries);
        }
        catch (ArgumentException e)
        {
            GameLog.Error($"[FakeGameServer] 뽑을 장비가 없어 뽑기를 처리하지 못했습니다: {e.Message}");
            return Reject(request, ServerRejectReason.ServerError, withState: true);
        }

        ServerStateData next = state.Clone();
        next.gems -= product.GemCost;
        var counts = new List<OwnedEquipmentData>(next.equipment);
        var pulls = new GachaPullData[product.PullCount];
        for (int i = 0; i < pulls.Length; i++)
        {
            EquipmentData picked = odds.Pick(NextRoll(gachaRandom, odds.TotalWeight));
            OwnedEquipmentData owned = counts.Find(o => o.id == picked.Id);
            bool isNew = owned == null;
            if (isNew)
            {
                owned = new OwnedEquipmentData(picked.Id, 0);
                counts.Add(owned);
            }
            owned.count++;
            pulls[i] = new GachaPullData(picked.Id, isNew);
        }
        next.equipment = counts.ToArray();
        next.revision++;

        ServerResponse response = Accept(request, next);
        ServerApi.Gacha.SetResponse(response, new GachaResponseBody { pulls = pulls });
        return TryCommit(next, request, response, out string error) ? response : CommitFailed(request, error);
    }

    private ServerResponse HandleFreeGems(ServerRequest request)
    {
        long now = clock.UtcNowMilliseconds;
        if (now < state.freeGemReadyAt) return Reject(request, ServerRejectReason.NotReady, withState: true);
        if (state.gems > long.MaxValue - state.freeGemAmount) return Reject(request, ServerRejectReason.ServerError, withState: true);

        ServerStateData next = state.Clone();
        long received = next.freeGemAmount;
        next.gems += received;
        next.freeGemAmount = rules.FreeGemAmount;
        next.freeGemReadyAt = now + rules.FreeGemIntervalMilliseconds;
        next.revision++;

        ServerResponse response = Accept(request, next);
        ServerApi.ClaimFreeGems.SetResponse(response, new FreeGemsResponseBody { gemsReceived = received });
        return TryCommit(next, request, response, out string error) ? response : CommitFailed(request, error);
    }

    // 계정의 세이브를 보관한다. 세이브 형식으로 읽을 수 없으면 받지 않는다(판정: 같은 것을 다시 보내면 같은 답). 쓰지 못하면 ServerError.
    // 받기 전에 기준 번호(8-19)와 이상치 검사(8-18)를 지난다. 통과하지 못하면 서버의 세이브를 돌려준다(클라이언트가 그것으로 정한다).
    private ServerResponse HandleUploadSave(ServerRequest request)
    {
        UploadSaveRequestBody upload = ServerApi.UploadSave.RequestOf(request);
        if (PlayerSaveFormat.TryRead(upload.saveJson, out PlayerSaveData save, out string readError) != SaveReadStatus.Ok)
        {
            GameLog.Warning($"[FakeGameServer] 읽을 수 없는 세이브라 받지 않았습니다: {readError}");
            return Reject(request, ServerRejectReason.InvalidSave, withState: true);
        }

        // 이 기기가 모르는 세이브가 서버에 있다(다른 기기가 올렸거나, 이 기기가 맞춘 적이 없다). 덮지 않는다. 보관한 세이브가 없으면 비교할 것이 없다.
        if (saveRecord.hasSave && upload.baseSaveNumber != saveRecord.saveNumber)
        {
            GameLog.Warning($"[FakeGameServer] 기준 번호 #{upload.baseSaveNumber}이(가) 지금 세이브 #{saveRecord.saveNumber}가 아니라 받지 않았습니다(충돌).");
            return WithServerSave(Reject(request, ServerRejectReason.SaveConflict, withState: true));
        }

        long now = clock.UtcNowMilliseconds;
        string rejection = progressCheck.FindRejection(saveRecord.checkBase, save, now);
        if (rejection != null)
        {
            GameLog.Warning($"[FakeGameServer] 진행도가 검사를 통과하지 못해 받지 않았습니다: {rejection}");
            // 받지 않은 세이브는 계정 기록에 남긴다(8-20: 문의 때 살릴 재료는 서버가 갖는다). 남기지 못하면 판정하지 않는다(ServerError, 다시 해 본다).
            FakeServerSaveRecord withRejected = saveRecord.Reject(upload.saveJson, upload.baseSaveNumber, now);
            if (!database.TrySaveSave(withRejected, out string rejectError))
            {
                GameLog.Error($"[FakeGameServer] 받지 않은 세이브를 남기지 못해 판정하지 않았습니다: {rejectError}");
                return CommitFailed(request, rejectError);
            }
            saveRecord = withRejected;
            if (!saveRecord.hasSave) return Reject(request, ServerRejectReason.InvalidSave, withState: true); // 되돌릴 세이브가 없다
            return WithServerSave(Reject(request, ServerRejectReason.ProgressRejected, withState: true));
        }

        FakeServerSaveRecord next = saveRecord.Accept(upload.saveJson, now);
        next.checkBase = progressCheck.Raise(saveRecord.checkBase, save, now);
        if (!database.TrySaveSave(next, out string error))
        {
            GameLog.Error($"[FakeGameServer] 계정 세이브를 저장하지 못해 받지 않았습니다: {error}");
            return CommitFailed(request, error);
        }
        saveRecord = next;

        ServerResponse response = Accept(request, state);
        ServerApi.UploadSave.SetResponse(response, new AccountSaveBody { saveNumber = next.saveNumber });
        return response;
    }

    // 세이브 올리기의 거절 응답에 서버가 지금 보관한 세이브(번호, 세이브, 받은 시각)를 싣는다.
    private ServerResponse WithServerSave(ServerResponse response)
    {
        ServerApi.UploadSave.SetResponse(response, CurrentSave());
        return response;
    }

    // 지금 보관한 계정의 세이브(응답 내용의 모양).
    private AccountSaveBody CurrentSave() => new AccountSaveBody
    {
        saveNumber = saveRecord.saveNumber,
        serverSaveJson = saveRecord.saveJson,
        serverSavedAt = saveRecord.savedAt,
    };

    // DB에 쓰고 나서 확정한다. 쓰지 못하면 상태는 그대로다.
    private bool TryCommit(ServerStateData next, ServerRequest request, ServerResponse response, out string error)
    {
        if (!database.TrySave(next, out error))
        {
            GameLog.Error($"[FakeGameServer] 상태를 저장하지 못해 바꾸지 않았습니다: {error}");
            return false;
        }
        state = next;
        committed.OnNext(new FakeServerCommit(request != null ? ServerMessage.Copy(request) : null, response != null ? ServerMessage.Copy(response) : null, state.Clone()));
        return true;
    }

    private ServerResponse CommitFailed(ServerRequest request, string error) => Reject(request, ServerRejectReason.ServerError, withState: true);

    private ServerResponse Accept(ServerRequest request, ServerStateData after) => new ServerResponse
    {
        requestId = request.requestId,
        accepted = true,
        reason = ServerRejectReason.None,
        hasState = true,
        state = after.Clone(),
    };

    private ServerResponse Reject(ServerRequest request, ServerRejectReason reason, bool withState) => new ServerResponse
    {
        requestId = request.requestId,
        accepted = false,
        reason = reason,
        hasState = withState && state != null,
        state = withState && state != null ? state.Clone() : new ServerStateData(),
    };

    // 서버가 결정한 결과인가(받음, 또는 판정으로 거절). ServerError·Unavailable은 결정하지 못한 것이다(ServerProtocol).
    private static bool IsDecision(ServerResponse response) =>
        response.accepted || (response.reason != ServerRejectReason.ServerError && response.reason != ServerRejectReason.Unavailable);

    private void Remember(ServerRequest request, ServerResponse response)
    {
        records[request.requestId] = new Record(ServerMessage.Copy(request), ServerMessage.Copy(response));
        recordOrder.Enqueue(request.requestId);
        while (recordOrder.Count > RequestLogCapacity) records.Remove(recordOrder.Dequeue());
    }

    // ── 계정 ──

    private void LoadAccount()
    {
        switch (database.Load(out ServerStateData loaded, out string error))
        {
            case FakeServerLoad.Ok:
                state = loaded;
                break;
            case FakeServerLoad.Missing:
                ServerStateData created = NewAccount(0);
                if (database.TrySave(created, out error)) state = created;
                else Break(error);
                break;
            default:
                Break(error);
                break;
        }
        if (state == null) return;

        // 계정의 세이브(표 둘째). 읽지 못하면 서버 전체가 고장이다(진짜 서버의 DB 하나처럼, 파일은 그대로).
        switch (database.LoadSave(out FakeServerSaveRecord record, out string saveError))
        {
            case FakeServerLoad.Ok:
                saveRecord = record;
                break;
            case FakeServerLoad.Missing:
                saveRecord = new FakeServerSaveRecord(); // 처음 받을 때 파일이 생긴다
                break;
            default:
                Break(saveError);
                break;
        }
    }

    private void Break(string reason)
    {
        state = null;
        saveRecord = null;
        BrokenReason = reason;
        GameLog.Error($"[FakeGameServer] 서버 DB를 쓸 수 없어 고장 상태로 시작합니다(파일은 그대로, 모든 요청을 Unavailable로 거절): {reason}");
    }

    // 처음 계정: 처음 지급 보석, 장비 없음, 무료 보석은 바로 받을 수 있다.
    private ServerStateData NewAccount(long revision) => new ServerStateData
    {
        revision = revision,
        gems = rules.InitialGems,
        equipment = new OwnedEquipmentData[0],
        freeGemAmount = rules.FreeGemAmount,
        freeGemReadyAt = clock.UtcNowMilliseconds,
    };

    // [0, total) 범위의 고른 정수. total이 int 범위면 Next(int) 하나, 넘으면 거절 표집(치우침 없음).
    private static long NextRoll(Random random, long total)
    {
        if (total <= int.MaxValue) return random.Next((int)total);

        ulong range = (ulong)total;
        ulong limit = ulong.MaxValue - (ulong.MaxValue % range);
        var bytes = new byte[8];
        while (true)
        {
            random.NextBytes(bytes);
            ulong value = BitConverter.ToUInt64(bytes, 0);
            if (value < limit) return (long)(value % range);
        }
    }

    private void Enqueue(Pending pending)
    {
        pending.Sequence = sequence++;
        int index = queue.Count;
        while (index > 0 && Later(queue[index - 1], pending)) index--;
        queue.Insert(index, pending);
    }

    private static bool Later(Pending a, Pending b) => a.Time > b.Time || (a.Time == b.Time && a.Sequence > b.Sequence);

    private enum PendingKind { Arrive, Deliver, Fail }

    private sealed class Pending
    {
        public readonly double Time;
        public readonly PendingKind Kind;
        public readonly ServerRequest Request;
        public readonly Action<ServerResponse> OnResponse;
        public readonly Action OnFailed;
        public readonly double DeliverAt;
        public readonly bool ResponseLost;
        public readonly ServerResponse Response;
        public long Sequence;

        public Pending(double time, PendingKind kind, ServerRequest request, Action<ServerResponse> onResponse, Action onFailed,
            double deliverAt, bool responseLost, ServerResponse response = null)
        {
            Time = time;
            Kind = kind;
            Request = request;
            OnResponse = onResponse;
            OnFailed = onFailed;
            DeliverAt = deliverAt;
            ResponseLost = responseLost;
            Response = response;
        }
    }

    private readonly struct Record
    {
        public readonly ServerRequest Request;
        public readonly ServerResponse Response;

        public Record(ServerRequest request, ServerResponse response)
        {
            Request = request;
            Response = response;
        }
    }
}

// 서버가 확정한 변경 하나. 클라이언트 요청이면 요청과 응답이 있고, 관리 명령(보석 지급, 초기화)이면 둘 다 null이다.
public readonly struct FakeServerCommit
{
    public readonly ServerRequest Request;
    public readonly ServerResponse Response;
    public readonly ServerStateData State; // 확정한 뒤의 상태(사본)

    public FakeServerCommit(ServerRequest request, ServerResponse response, ServerStateData state)
    {
        Request = request;
        Response = response;
        State = state;
    }
}
