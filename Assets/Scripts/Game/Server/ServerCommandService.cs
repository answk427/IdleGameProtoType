using System;
using System.Collections.Generic;

// 연결 상태 = 서버에 마지막으로 닿은 결과(docs/SERVER_DESIGN.md 8-16). 응답이 오는 쪽(Online·Unavailable)은 마지막 응답이 정하고,
// 시도가 연결 실패·시간 초과로 끝나면 Offline이다. 바깥(상점, 개발자 도구)은 이 값 하나를 구독한다.
public enum ServerConnection
{
    Unknown,     // 시작(아직 시도가 끝난 적 없음)
    Online,      // 마지막으로 응답을 받았다
    Offline,     // 마지막 시도가 연결 실패·시간 초과로 끝났다
    Unavailable, // 마지막 응답이 "요청을 받지 않는다"(Unavailable 거절: 점검, 고장)였다. 다음 응답이 Unavailable이 아니면 Online
}

// 서버 명령의 접점(Presenter 시험용, docs/SERVER_DESIGN.md 8-10). 구현은 ServerCommandService 하나다.
public interface IServerCommands
{
    IReadOnlyReactiveProperty<ServerConnection> Connection { get; }
    // 무료 보석을 받을 수 있다(서버 시각 추정 기준. 레드닷 조건). 서버 시각을 모르면 false.
    IReadOnlyReactiveProperty<bool> FreeGemReady { get; }
    ServerClock Clock { get; }
    // 명령(뽑기, 무료 보석)이 진행 중이다. 새 명령은 Busy로 끝난다.
    bool IsBusy { get; }

    ServerCall<GachaReward> Gacha(int productId);
    ServerCall<long> ClaimFreeGems();          // 값 = 받은 보석
    ServerCall<long> RefreshState();           // 값 = 받은 상태의 리비전. 진행 중인 조회가 있으면 그것을 준다
    // 결과를 모르는 채 끝난 마지막 명령을 같은 요청 ID로 다시 보낸다. 그 명령이 더는 그것이 아니면(그 사이 다른 명령이 포기시켰다) false.
    bool TryRetry<T>(ServerCall<T> unknown, out ServerCall<T> retried);
    bool Abandon<T>(ServerCall<T> unknown);
}

// 세이브 올리기의 접점(docs/SERVER_DESIGN.md 8-17). 쓰는 쪽은 앱의 세이브 저장소(ServerSaveStorage) 하나다. 화면(IServerCommands)에는 없다.
public interface ISaveUploads
{
    // 세이브 형식의 JSON을 계정의 세이브로 보관한다. 값 = 서버가 보관한 세이브의 번호. 진행 중인 올리기가 있으면 바로 Busy.
    // baseSaveNumber: 이 세이브가 이어진 서버 세이브의 번호(서버의 지금 번호와 다르면 SaveConflict, 8-19).
    // 서버가 받지 않으면(ProgressRejected 8-18, SaveConflict 8-19) 거절에도 값이 실린다: 서버의 세이브.
    // 입력을 막지 않고 뒤에서 돈다(명령과 따로 하나까지: 뽑기가 진행 중이어도 보낸다). 결과를 모르고 끝나도 다시 시도할 명령으로 남기지 않는다
    // (부르는 쪽이 다음 간격에 그때의 세이브를 새로 보낸다).
    ServerCall<SaveUploadResult> UploadSave(string saveJson, long baseSaveNumber);

    // 보낸 요청을 지금 서버에 닿게 하고 도착한 결과를 처리한다(일시정지·종료 직전, IGameServer.Flush, 8-20).
    void Flush();
}

// 계정 받기(LoadAccount, docs/SERVER_DESIGN.md 8-20)의 결과 값. 서버 소유 상태는 응답 처리가 상태에 바로 넣는다(여기에는 없다).
public readonly struct AccountSnapshot
{
    public readonly long SaveNumber;       // 서버의 지금 세이브 번호(세이브가 없어도 이어 센 번호일 수 있다)
    public readonly string ServerSaveJson; // 계정의 세이브(세이브 형식 JSON). 없으면 null
    public readonly long ServerSavedAt;    // 그 세이브를 서버가 받은 시각(UTC, Unix 밀리초). 없으면 0

    public AccountSnapshot(long saveNumber, string serverSaveJson, long serverSavedAt)
    {
        SaveNumber = saveNumber;
        ServerSaveJson = string.IsNullOrEmpty(serverSaveJson) ? null : serverSaveJson;
        ServerSavedAt = ServerSaveJson != null ? serverSavedAt : 0;
    }

    public bool HasSave => ServerSaveJson != null;
}

// 세이브 올리기의 결과 값.
public readonly struct SaveUploadResult
{
    public readonly long SaveNumber;       // 받았으면 새 번호, 거절이면 서버가 지금 보관한 번호
    public readonly string ServerSaveJson; // ProgressRejected·SaveConflict면 서버가 지금 보관한 세이브, 아니면 null
    public readonly long ServerSavedAt;    // 그 세이브를 서버가 받은 시각(UTC, Unix 밀리초). 없으면 0

    public SaveUploadResult(long saveNumber, string serverSaveJson, long serverSavedAt = 0)
    {
        SaveNumber = saveNumber;
        ServerSaveJson = string.IsNullOrEmpty(serverSaveJson) ? null : serverSaveJson;
        ServerSavedAt = ServerSaveJson != null ? serverSavedAt : 0;
    }
}

// 서버 명령 서비스(docs/SERVER_DESIGN.md 3장, 8-6). 요청 ID, 시간 제한, 자동 재시도, 응답 적용을 한 곳에서 한다.
// 응답으로 서버 소유 상태(ServerOwnedState)를 바꾸는 유일한 길이다(적용 함수가 internal이라 같은 어셈블리에 둔다).
// 만드는 쪽은 조립 지점(App) 하나다(구조 테스트가 본다: 서버를 고르는 것은 조립 지점의 일이다).
//
// - 동시에: 명령(뽑기, 무료 보석)은 한 번에 하나, 진행 중에 또 오면 바로 Busy. 상태 조회는 따로 하나까지이고 겹치면 진행 중인 것을 준다.
//   세이브 올리기도 따로 하나까지다(겹치면 Busy: 내용이 다르다, 8-17). 계정 받기(시작할 때, 8-20)도 따로 하나까지이고 겹치면 진행 중인 것을 준다.
// - 요청 ID: 명령 하나에 하나. 자동 재시도와 사용자의 "다시 시도"(TryRetry)가 같은 ID를 쓴다. 새 ID는 새 명령을 부를 때만.
// - 내용: 명령마다 요청·응답 내용 형식이 있고(ServerApi), 여기서 그 정의로 요청을 만들고 응답을 읽는다(8-22).
// - 시간: 실제 시간(단조, 주입). 배속·게임 정지와 무관하다. 시도마다 제한 시간이 있고 넘으면 간격 뒤 같은 ID로 다시 보낸다.
//   명령 하나의 최대 대기 = ServerCommandSettings.MaxWaitSeconds(입력 차단 경고보다 짧다).
// - 결과를 모르는 명령(NetworkError/Timeout으로 끝남): TryRetry(같은 ID로 다시) 또는 Abandon(상태 조회로 맞춘다). 둘 중 무엇도 하지 않고
//   새 명령을 부르면 앞 명령을 포기한 것으로 보고 상태를 조회한 뒤 새 명령을 받는다(화면이 사라져도 서비스가 Busy에 갇히지 않게).
// - 늦은 응답: 그 명령이 아직 진행 중이면(재시도 중) 그 응답으로 끝난다(먼저 온 것이 이긴다). 이미 끝났으면 상태만 적용하고 결과는 버린다.
//   상태는 리비전 순서 규칙(ServerOwnedState)을 지나므로 늦게 온 옛 상태가 새 상태를 되돌리지 않는다.
//   서버 시각 추정(ServerClock)도 이미 끝난 요청의 응답으로는 맞추지 않는다(추정이 늦는 최대 = 요청 하나의 최대 대기, 8-22).
// - Tick 순서: 서버 Pump(도착한 결과를 받아 둔다) → 도착한 응답·실패 처리 → 시간 초과 → 다시 보내기. 같은 Tick이면 도착이 시간 초과보다
//   먼저다(제한 시각에 딱 맞춰 온 응답은 받는다). 응답 하나의 처리는 상태 적용 → 서버 시각·연결 상태 → 결과 완료 순서다.
//   콜백은 Pump 안에서 받아 두기만 하고 Pump가 끝난 뒤 처리한다: 결과를 기다리던 코드가 새 명령을 보내도 서버의 Pump와 겹치지 않는다.
public sealed class ServerCommandService : IServerCommands, ISaveUploads, IDisposable
{
    private readonly IGameServer server;
    private readonly ServerOwnedState state;
    private readonly ServerCommandSettings settings;
    private readonly Func<double> realtime;
    private readonly Func<string> newRequestId;

    private readonly ReactiveProperty<ServerConnection> connection = new ReactiveProperty<ServerConnection>(ServerConnection.Unknown);
    private readonly ReactiveProperty<bool> freeGemReady = new ReactiveProperty<bool>(false);
    private readonly IDisposable freeGemSubscription;

    private readonly List<Arrival> inbox = new List<Arrival>();
    private readonly List<Arrival> processing = new List<Arrival>();

    // 줄: 종류마다 진행 중인 요청이 하나까지 있다. 줄끼리는 서로 기다리지 않는다(뽑기가 진행 중이어도 세이브를 올린다).
    private enum Lane
    {
        Command,    // 사용자가 누른 명령(뽑기, 무료 보석). 결과를 모르면 다시 시도하거나 포기한다
        StateQuery, // 상태 조회
        Upload,     // 세이브 올리기
        Account,    // 계정 받기(시작할 때)
    }

    private static readonly int LaneCount = Enum.GetValues(typeof(Lane)).Length;

    // 줄마다 진행 중인 요청(없으면 null). 시간 초과·다시 보내기·끝내기가 줄을 하나씩 나열하지 않는다(줄을 더하면 enum에 값 하나).
    private readonly Operation[] inFlight = new Operation[LaneCount];
    private Operation unresolved; // 결과를 모르는 채 끝난 마지막 명령(TryRetry/Abandon 대기)
    private bool disposed;

    // realtime: 단조 실제 시간(초). 앱은 Time.realtimeSinceStartupAsDouble, 시험은 가짜 시계.
    // newRequestId: 요청 ID(앱은 Guid). 시험이 주입한다.
    public ServerCommandService(IGameServer server, ServerOwnedState state, ServerCommandSettings settings, Func<double> realtime,
        Func<string> newRequestId = null)
    {
        this.server = server ?? throw new ArgumentNullException(nameof(server));
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        this.realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
        this.newRequestId = newRequestId ?? (() => Guid.NewGuid().ToString("N"));

        var errors = new List<string>();
        settings.CollectErrors(errors, double.PositiveInfinity);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(settings));
        this.settings = settings;

        Clock = new ServerClock(realtime);
        freeGemSubscription = state.FreeGem.SubscribeChange(UpdateFreeGemReady);
    }

    public IReadOnlyReactiveProperty<ServerConnection> Connection => connection;
    public IReadOnlyReactiveProperty<bool> FreeGemReady => freeGemReady;
    public ServerClock Clock { get; }
    public ServerCommandSettings Settings => settings;
    public bool IsBusy => InFlight(Lane.Command) != null;
    // 결과를 모르는 채 끝난 명령이 남아 있다(TryRetry 또는 Abandon을 기다린다).
    public bool HasUnresolved => unresolved != null;

    // ── 명령 ──

    public ServerCall<GachaReward> Gacha(int productId) =>
        StartCommand(ServerApi.Gacha.NewRequest(newRequestId(), new GachaRequestBody { productId = productId }),
            r => new GachaReward(productId, PullsOf(ServerApi.Gacha.ResponseOf(r))));

    public ServerCall<long> ClaimFreeGems() =>
        StartCommand(ServerApi.ClaimFreeGems.NewRequest(newRequestId()), r => ServerApi.ClaimFreeGems.ResponseOf(r).gemsReceived);

    public ServerCall<long> RefreshState()
    {
        if (disposed) return Finished<long>(CommandStatus.NetworkError);
        if (InFlight(Lane.StateQuery) is Operation<long> running) return running.Call;

        var operation = new Operation<long>(Lane.StateQuery, ServerApi.StateQuery.NewRequest(newRequestId()), r => r.hasState ? r.state.revision : 0);
        Begin(operation);
        return operation.Call;
    }

    public ServerCall<SaveUploadResult> UploadSave(string saveJson, long baseSaveNumber)
    {
        if (string.IsNullOrEmpty(saveJson)) throw new ArgumentException("올릴 세이브가 비어 있습니다.", nameof(saveJson));
        if (disposed) return Finished<SaveUploadResult>(CommandStatus.NetworkError);
        if (InFlight(Lane.Upload) != null) return Finished<SaveUploadResult>(CommandStatus.Busy);

        if (baseSaveNumber < 0) throw new ArgumentOutOfRangeException(nameof(baseSaveNumber), baseSaveNumber, "기준 번호는 0 이상입니다.");

        // 거절(ProgressRejected, SaveConflict)에도 값을 싣는다: 서버의 세이브.
        Func<ServerResponse, SaveUploadResult> convert = r =>
        {
            AccountSaveBody save = ServerApi.UploadSave.ResponseOf(r);
            return new SaveUploadResult(save.saveNumber, save.serverSaveJson, save.serverSavedAt);
        };
        ServerRequest request = ServerApi.UploadSave.NewRequest(newRequestId(),
            new UploadSaveRequestBody { saveJson = saveJson, baseSaveNumber = baseSaveNumber });
        var operation = new Operation<SaveUploadResult>(Lane.Upload, request, convert, convert);
        Begin(operation);
        return operation.Call;
    }

    // 계정 전부를 받는다(시작할 때 게임을 만들기 전에, docs/SERVER_DESIGN.md 8-20). 서버 소유 상태는 응답이 상태에 넣고, 값은 계정의 세이브다.
    // 다른 줄과 따로 하나까지이고 겹치면 진행 중인 것을 준다. 시간 제한·자동 재시도는 다른 요청과 같다. 결과를 모르고 끝나면 부르는 쪽이
    // 새로 부른다(다시 시도할 명령으로 남기지 않는다: 읽기라 처리됐어도 바뀐 것이 없다).
    public ServerCall<AccountSnapshot> LoadAccount()
    {
        if (disposed) return Finished<AccountSnapshot>(CommandStatus.NetworkError);
        if (InFlight(Lane.Account) is Operation<AccountSnapshot> running) return running.Call;

        var operation = new Operation<AccountSnapshot>(Lane.Account, ServerApi.LoadAccount.NewRequest(newRequestId()), r =>
        {
            AccountSaveBody save = ServerApi.LoadAccount.ResponseOf(r);
            return new AccountSnapshot(save.saveNumber, save.serverSaveJson, save.serverSavedAt);
        });
        Begin(operation);
        return operation.Call;
    }

    // 결과를 모르는 마지막 명령을 같은 요청 ID로 다시 보낸다(자동 재시도도 다시 센다). 다른 명령이 진행 중이면 Busy로 끝난 호출을 준다.
    // 다시 보낼 수 있는 것은 결과를 모르는 채 끝난 마지막 명령뿐이다. 그것이 아니면 false다(예외가 아니다: 확인창이 떠 있는 사이
    // 다른 명령이 이 명령을 포기시키는 것은 있을 수 있는 순서이고, 서비스가 상태를 이미 조회했다).
    public bool TryRetry<T>(ServerCall<T> unknown, out ServerCall<T> retried)
    {
        if (unknown == null) throw new ArgumentNullException(nameof(unknown));
        retried = null;
        if (disposed)
        {
            retried = Finished<T>(CommandStatus.NetworkError);
            return true;
        }
        if (!(unresolved is Operation<T> last) || last.Call != unknown) return false;
        if (InFlight(Lane.Command) != null)
        {
            retried = Finished<T>(CommandStatus.Busy);
            return true;
        }

        unresolved = null;
        var operation = new Operation<T>(Lane.Command, last.Call.Request, last.Convert, last.ConvertRejected);
        Begin(operation);
        retried = operation.Call;
        return true;
    }

    // 결과를 모르는 마지막 명령을 포기한다: 상태를 다시 조회해서(입력 차단 없이) 처리됐다면 보석·장비를 맞춘다. 그 명령이 아니면 false.
    public bool Abandon<T>(ServerCall<T> unknown)
    {
        if (unknown == null || !(unresolved is Operation<T> last) || last.Call != unknown) return false;
        unresolved = null;
        RefreshState();
        return true;
    }

    // ── 진행(앱의 실행기가 프레임마다, 게임을 진행하기 전에 부른다) ──

    public void Tick()
    {
        if (disposed) return;

        server.Pump();
        double now = realtime();
        ProcessArrivals(now);

        // 시간 초과(도착보다 뒤). 그 다음 다시 보내기. 줄 순서대로 본다(끝난 요청을 기다리던 코드가 그 자리에서 새 요청을 넣어도 된다).
        for (int lane = 0; lane < inFlight.Length; lane++) CheckTimeout(inFlight[lane], now);
        for (int lane = 0; lane < inFlight.Length; lane++) ResendIfDue(inFlight[lane], now);

        UpdateFreeGemReady();
    }

    // 일시정지·종료 직전: 보낸 요청을 서버에 닿게 하고(가짜 서버는 처리하고 응답도 바로 낸다) 도착한 것을 처리한다.
    // 시간 초과·다시 보내기는 하지 않는다(시간이 흐른 것이 아니다).
    public void Flush()
    {
        if (disposed) return;
        server.Flush();
        ProcessArrivals(realtime());
        UpdateFreeGemReady();
    }

    // 도착한 응답·실패. 처리 중에 들어오는 것(결과를 기다리던 코드가 보낸 새 명령의 콜백은 다음 Pump라 없다)은 다음 Tick이다.
    private void ProcessArrivals(double now)
    {
        processing.Clear();
        processing.AddRange(inbox);
        inbox.Clear();
        foreach (Arrival arrival in processing)
        {
            if (arrival.Response != null) HandleResponse(arrival.Operation, arrival.Response, now);
            else HandleAttemptFailed(arrival.Operation, arrival.Attempt, now, CommandStatus.NetworkError);
        }
        processing.Clear();
    }

    // 끝낸 뒤로는 결과를 받지 않고 보내지 않는다(진행 중인 명령은 끝나지 않는다: 앱이 끝날 때 부른다).
    public void Dispose()
    {
        disposed = true;
        freeGemSubscription.Dispose();
        inbox.Clear();
    }

    // ── 안 ──

    private ServerCall<T> StartCommand<T>(ServerRequest request, Func<ServerResponse, T> convert)
    {
        if (disposed) return Finished<T>(CommandStatus.NetworkError);
        if (InFlight(Lane.Command) != null) return Finished<T>(CommandStatus.Busy);

        // 결과를 모르는 명령을 두고 새 명령을 눌렀다: 앞 명령은 포기한 것으로 본다(처리됐을 수 있으니 상태를 맞춘다).
        if (unresolved != null)
        {
            unresolved = null;
            RefreshState();
        }

        var operation = new Operation<T>(Lane.Command, request, convert);
        Begin(operation);
        return operation.Call;
    }

    private void SendAttempt(Operation operation)
    {
        double sentAt = realtime();
        operation.Attempt++;
        operation.Waiting = true;
        operation.Deadline = sentAt + settings.AttemptTimeoutSeconds;
        operation.ResendAt = double.NaN;

        int attempt = operation.Attempt;
        server.Send(operation.Request,
            response => { if (!disposed) inbox.Add(new Arrival(operation, response, attempt)); },
            () => { if (!disposed) inbox.Add(new Arrival(operation, null, attempt)); });
    }

    private void HandleResponse(Operation operation, ServerResponse response, double now)
    {
        if (response.requestId != operation.Request.requestId)
        {
            GameLog.Error($"[ServerCommandService] 요청 ID가 다른 응답을 버립니다(요청 {operation.Request}, 응답 {response}).");
            return;
        }

        // 1. 상태(리비전 순서 규칙). 2. 연결 상태, 서버 시각. 3. 결과(아직 진행 중일 때만: 먼저 온 것이 이긴다).
        // 서버 시각은 진행 중인 요청을 끝내는 응답으로만 맞춘다(docs/SERVER_DESIGN.md 8-22). 이미 끝난 요청의 늦은 응답은 얼마나 묵었는지
        // 알 수 없어서 그것으로 맞추면 추정이 그만큼 뒤로 간다. 진행 중인 요청의 응답은 많아야 그 요청의 최대 대기만큼 묵었다.
        bool active = IsActive(operation);
        if (response.hasState) state.ApplyResponse(response.state);
        connection.Value = ConnectionAfter(response);
        if (active) Clock.Sync(response.serverTime, now);
        UpdateFreeGemReady();

        if (!active) return; // 이미 끝났다(늦은 응답): 상태와 연결 상태만 반영하고 결과는 버린다
        Finish(operation);
        operation.CompleteWith(response);
    }

    private void HandleAttemptFailed(Operation operation, int attempt, double failedAt, CommandStatus status)
    {
        // 지금 시도의 실패만 센다(앞 시도의 늦은 실패는 버린다).
        if (!IsActive(operation) || !operation.Waiting || operation.Attempt != attempt) return;

        connection.Value = ServerConnection.Offline;
        operation.Waiting = false;
        if (operation.Attempt <= settings.AutoRetries)
        {
            operation.ResendAt = failedAt + settings.RetryIntervalSeconds;
            return;
        }

        Finish(operation);
        if (operation.Lane == Lane.Command) unresolved = operation; // 조회·올리기·계정 받기는 다시 시도할 명령으로 남기지 않는다
        operation.CompleteUnknown(status);
    }

    private void CheckTimeout(Operation operation, double now)
    {
        if (operation == null || !operation.Waiting || now < operation.Deadline) return;
        HandleAttemptFailed(operation, operation.Attempt, operation.Deadline, CommandStatus.Timeout);
    }

    private void ResendIfDue(Operation operation, double now)
    {
        if (operation == null || operation.Waiting || !IsActive(operation) || double.IsNaN(operation.ResendAt) || now < operation.ResendAt) return;
        SendAttempt(operation);
    }

    private Operation InFlight(Lane lane) => inFlight[(int)lane];

    // 그 줄의 진행 중인 요청으로 두고 첫 시도를 보낸다(줄이 비어 있는지는 부르는 쪽이 먼저 본다).
    private void Begin(Operation operation)
    {
        inFlight[(int)operation.Lane] = operation;
        SendAttempt(operation);
    }

    private bool IsActive(Operation operation) => inFlight[(int)operation.Lane] == operation;

    // 응답이 왔다: 서버가 요청을 받지 않는다고 했으면 Unavailable, 아니면(받음이든 판정으로 거절이든) Online.
    private static ServerConnection ConnectionAfter(ServerResponse response) =>
        !response.accepted && response.reason == ServerRejectReason.Unavailable ? ServerConnection.Unavailable : ServerConnection.Online;

    private void Finish(Operation operation)
    {
        if (IsActive(operation)) inFlight[(int)operation.Lane] = null;
    }

    private void UpdateFreeGemReady()
    {
        bool ready = state.HasData.Value && Clock.IsKnown && Clock.EstimateNowMilliseconds() >= state.FreeGem.Value.ReadyAtMilliseconds;
        freeGemReady.Value = ready;
    }

    private static IReadOnlyList<GachaPull> PullsOf(GachaResponseBody body)
    {
        GachaPullData[] pulls = body.pulls ?? new GachaPullData[0];
        var result = new GachaPull[pulls.Length];
        for (int i = 0; i < pulls.Length; i++) result[i] = new GachaPull(pulls[i].equipmentId, pulls[i].isNew);
        return Array.AsReadOnly(result);
    }

    private static ServerCall<T> Finished<T>(CommandStatus status)
    {
        var call = new ServerCall<T>(null);
        call.Complete(CommandResult<T>.Failed(status));
        return call;
    }

    private readonly struct Arrival
    {
        public readonly Operation Operation;
        public readonly ServerResponse Response; // null이면 연결 실패
        public readonly int Attempt;

        public Arrival(Operation operation, ServerResponse response, int attempt)
        {
            Operation = operation;
            Response = response;
            Attempt = attempt;
        }
    }

    // 요청 하나의 시도들(첫 시도 + 자동 재시도). 같은 요청(ID)을 쓴다.
    private abstract class Operation
    {
        protected Operation(Lane lane, ServerRequest request)
        {
            Lane = lane;
            Request = request;
        }

        public Lane Lane { get; }
        public ServerRequest Request { get; }
        public int Attempt;         // 보낸 시도 수
        public bool Waiting;        // 지금 시도의 응답을 기다린다
        public double Deadline;     // 지금 시도의 제한 시각(보낸 시각 + 제한 시간, 한 번 계산해 둔다)
        public double ResendAt;     // 다시 보낼 시각(기다리지 않을 때), 없으면 NaN

        public abstract void CompleteWith(ServerResponse response);
        public abstract void CompleteUnknown(CommandStatus status);
    }

    private sealed class Operation<T> : Operation
    {
        // convertRejected: 거절에도 값을 싣는 명령(세이브 올리기). 없으면 거절은 이유만.
        public Operation(Lane lane, ServerRequest request, Func<ServerResponse, T> convert, Func<ServerResponse, T> convertRejected = null)
            : base(lane, request)
        {
            Convert = convert;
            ConvertRejected = convertRejected;
            Call = new ServerCall<T>(request);
        }

        public Func<ServerResponse, T> Convert { get; }
        public Func<ServerResponse, T> ConvertRejected { get; }
        public ServerCall<T> Call { get; }

        public override void CompleteWith(ServerResponse response)
        {
            if (response.accepted) Call.Complete(CommandResult<T>.Success(Convert(response)));
            else if (ConvertRejected != null) Call.Complete(CommandResult<T>.Rejected(response.reason, ConvertRejected(response)));
            else Call.Complete(CommandResult<T>.Rejected(response.reason));
        }

        public override void CompleteUnknown(CommandStatus status) => Call.Complete(CommandResult<T>.Failed(status));
    }
}
