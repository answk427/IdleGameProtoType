using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

// 서버 시험 도구(docs/SERVER_DESIGN.md 8-11): 가짜 실제 시간(Now, 초)과 가짜 서버 시각(Clock), 장비·상품 표, 임시 폴더의 가짜 서버 DB.
// 실제 시간과 서버 시각은 따로 흐른다(진짜도 그렇다): Advance는 둘 다 같은 만큼 민다.
public sealed class TestServer : IDisposable
{
    public const long StartUtc = 1_800_000_000_000L;

    public double Now;
    public readonly TestClock Clock = new TestClock { UtcNowMilliseconds = StartUtc };
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "IdleGameServerTests_" + Guid.NewGuid().ToString("N"));
    public readonly EquipmentDatabase Equipment;
    public readonly GachaDatabase Products;
    public FakeServerRules Rules = new FakeServerRules(initialGems: 3000, freeGemAmount: 300, freeGemIntervalMilliseconds: 3_600_000);
    // 진행도 검사(8-18)의 규칙 값: 엑셀의 지금 값(초당 처치 10, 여유 30초). 검사의 표는 실제 데이터 한 벌이다(Data).
    public ProgressCheckRules CheckRules = new ProgressCheckRules(maxKillsPerSecond: 10d, slackSeconds: 30d);

    private GameData data;

    private int nextId;

    // 기본 표: 장비 1(공격력 10, 가중치 60), 2(최대 HP 100, 30), 3(공격력 5, 10), 4(최대 HP 1000, 가중치 0 = 뽑기에 안 나옴).
    // 상품 1 = 1회 300, 상품 2 = 10회 2700.
    public TestServer(EquipmentData[] equipment = null, GachaData[] products = null)
    {
        Equipment = ScriptableObject.CreateInstance<EquipmentDatabase>();
        Equipment.ReplaceRows(equipment ?? DefaultEquipment());
        Products = ScriptableObject.CreateInstance<GachaDatabase>();
        Products.ReplaceRows(products ?? new[] { Product(1, 1, 300), Product(2, 10, 2700) });
    }

    public static EquipmentData[] DefaultEquipment() => new[]
    {
        Equip(1, weight: 60, value: 10, stat: EquipmentStat.Attack),
        Equip(2, weight: 30, value: 100, stat: EquipmentStat.MaxHp),
        Equip(3, weight: 10, value: 5, stat: EquipmentStat.Attack),
        Equip(4, weight: 0, value: 1000, stat: EquipmentStat.MaxHp),
    };

    // 시험 장비·상품의 이름("장비N", "상품N"): 이름은 행이 아니라 화면 글 표에 있으므로(DataTextKeys) 실제 표에 시험용 이름을 덧씌운다.
    public static UIText Text(int equipmentCount = 4, int productCount = 2)
    {
        var names = new System.Collections.Generic.List<(string, string)>();
        for (int id = 1; id <= equipmentCount; id++) names.Add((DataTextKeys.EquipmentName(id), "장비" + id));
        for (int id = 1; id <= productCount; id++) names.Add((DataTextKeys.GachaProductName(id), "상품" + id));
        return TestText.With(names.ToArray());
    }

    public static EquipmentData Equip(int id, int weight, int value, EquipmentStat stat) =>
        JsonConvert.DeserializeObject<EquipmentData>(
            $"{{\"id\":{id},\"grade\":1,\"statType\":{(int)stat},\"statValue\":{value},\"gachaWeight\":{weight}}}");

    public static GachaData Product(int id, int pulls, int cost) =>
        JsonConvert.DeserializeObject<GachaData>($"{{\"id\":{id},\"pullCount\":{pulls},\"gemCost\":{cost}}}");

    public string DatabasePath => Path.Combine(Folder, FakeServerDatabase.FileName);
    public FakeServerDatabase Database() => new FakeServerDatabase(() => Folder);

    public static NetworkSimulation Instant => new NetworkSimulation(0d, 0d, 0d, false);
    public static NetworkSimulation Latency(double seconds) => new NetworkSimulation(seconds, 0d, 0d, false);

    public FakeGameServer NewServer(NetworkSimulation? network = null, int seed = 1) =>
        new FakeGameServer(Database(), Equipment, Products, Rules, new ProgressCheck(Data, CheckRules), network ?? Instant, Clock, () => Now, seed);

    // 실제 데이터 한 벌(업그레이드 비용, 필요 경험치, 처치 보상, 스테이지). 진행도 검사가 본다.
    public GameData Data => data ?? (data = RealData());

    public static GameData RealData()
    {
        var errors = new List<string>();
        GameTables tables = HeadlessGame.Load<GameDataAssets>().Prepare(errors);
        if (tables == null) throw new InvalidOperationException(string.Join("\n", errors));
        return new GameData(tables);
    }

    public ServerOwnedState NewState() => new ServerOwnedState(Equipment);

    // 요청 ID는 "r1", "r2", …(시험이 예측할 수 있게).
    public ServerCommandService NewService(IGameServer server, ServerOwnedState state, ServerCommandSettings? settings = null) =>
        new ServerCommandService(server, state, settings ?? ServerCommandSettings.Default, () => Now, () => "r" + (++nextId));

    // 실제 시간과 서버 시각을 같이 민다.
    public void Advance(double seconds)
    {
        Now += seconds;
        Clock.UtcNowMilliseconds += (long)Math.Round(seconds * 1000d);
    }

    // step 간격으로 Tick하며 until(실제 시간)까지 간다. 마지막 Tick은 정확히 until.
    public void RunUntil(ServerCommandService service, double until, double step = 0.02)
    {
        while (Now < until)
        {
            double next = Math.Min(until, Now + step);
            Advance(next - Now);
            Now = next; // 더하기의 반올림 없이 정확히 그 시각
            service.Tick();
        }
    }

    // 요청 하나를 보내고 지연만큼 민 뒤 Pump해서 받은 것(응답 또는 실패)을 돌려준다.
    public (ServerResponse response, bool failed) Call(FakeGameServer server, ServerRequest request)
    {
        ServerResponse received = null;
        bool failed = false;
        server.Send(request, r => received = r, () => failed = true);
        Advance(server.Network.LatencySeconds);
        server.Pump();
        return (received, failed);
    }

    public void Dispose()
    {
        UnityEngine.Object.DestroyImmediate(Equipment);
        UnityEngine.Object.DestroyImmediate(Products);
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
    }
}

public sealed class TestClock : IClock
{
    public long UtcNowMilliseconds { get; set; }
}

// 보낸 요청을 세는 서버 감싸개(시도 수, 요청 ID).
public sealed class CountingServer : IGameServer
{
    private readonly IGameServer inner;
    public readonly List<ServerRequest> Sent = new List<ServerRequest>();

    public CountingServer(IGameServer inner)
    {
        this.inner = inner;
    }

    public void Send(ServerRequest request, Action<ServerResponse> onResponse, Action onFailed)
    {
        Sent.Add(ServerMessage.Copy(request));
        inner.Send(request, onResponse, onFailed);
    }

    public void Pump() => inner.Pump();

    public void Flush() => inner.Flush();
}

// 시험이 응답을 손으로 내는 서버(순서가 바뀐 응답 등). 받은 요청과 콜백을 쥐고 있다가 Deliver로 낸다.
public sealed class ScriptedServer : IGameServer
{
    public readonly List<(ServerRequest request, Action<ServerResponse> onResponse, Action onFailed)> Pending =
        new List<(ServerRequest, Action<ServerResponse>, Action)>();
    private readonly List<Action> due = new List<Action>();

    public void Send(ServerRequest request, Action<ServerResponse> onResponse, Action onFailed) =>
        Pending.Add((ServerMessage.Copy(request), onResponse, onFailed));

    // 다음 Pump에 이 응답을 낸다.
    public void Deliver(int index, ServerResponse response)
    {
        var p = Pending[index];
        response.requestId = p.request.requestId;
        due.Add(() => p.onResponse(ServerMessage.Copy(response)));
    }

    public void Pump()
    {
        Action[] now = due.ToArray();
        due.Clear();
        foreach (Action a in now) a();
    }

    // 손으로 내는 서버라 닿게 할 것이 없다(낼 응답은 Deliver가 정한다). 이미 정한 것은 낸다.
    public void Flush() => Pump();

    public static ServerResponse StateResponse(long revision, long gems, params (int id, long count)[] equipment)
    {
        var owned = new OwnedEquipmentData[equipment.Length];
        for (int i = 0; i < owned.Length; i++) owned[i] = new OwnedEquipmentData(equipment[i].id, equipment[i].count);
        return new ServerResponse
        {
            accepted = true,
            hasState = true,
            state = new ServerStateData { revision = revision, gems = gems, equipment = owned },
            serverTime = TestServer.StartUtc,
        };
    }
}
