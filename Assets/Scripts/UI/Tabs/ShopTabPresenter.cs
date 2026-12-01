using System;
using System.Collections.Generic;
using System.Globalization;

// 상점 탭의 로직(docs/SERVER_DESIGN.md 8-9). uGUI를 모른다. 서버 소유 상태와 명령 서비스의 상태를 구독해서 그리고,
// 버튼은 서버 명령으로 바꾼다. 명령의 UI 규칙(입력 차단, 거절 토스트, 응답 없음 확인창)은 ServerCommandFlow 한 곳이다.
//
// 버튼 모양(10-6 UIButton.Available, 모양만 불가):
// - 보석 부족 → 모양만 불가. 누르면 서버에 보내지 않고 토스트(클라이언트 미리 판정, 서버와 같은 규칙. 최종 판정은 서버).
//   무료 보석도 같다: 서버 시각 추정으로 아직이면 보내지 않고 토스트.
// - 연결 끊김(Offline) → 모양만 불가 + "연결 필요". 누르면 그대로 보낸다(보내는 것이 곧 연결 확인).
// - 서버가 요청을 받지 않음(Unavailable: 점검, 고장) → 모양만 불가 + "서버 점검 중". 누르면 그대로 보낸다: 서버가 돌아왔는지
//   알 길은 물어보는 것뿐이고(보내지 않으면 앱을 다시 켤 때까지 갇힌다), 받지 않는 서버는 상태를 바꾸지 않고 거절한다.
//   거절은 ServerCommandFlow의 토스트다(docs/SERVER_DESIGN.md 8-16).
// - 데이터 없음(서버 소유 상태를 받기 전. 앱에서는 계정을 받은 뒤에 시작하므로 없다) → 보석 수 "-", 버튼은 누를 수 있다(서버가 판정).
// 뽑기에 성공하면 결과 창을 연다(성공은 토스트로 알리지 않는다). 무료 보석은 보석 수가 바뀌는 것으로 끝난다.
public sealed class ShopTabPresenter : IWindowPresenter
{
    private readonly IShopTabView view;
    private readonly IServerCommands commands;
    private readonly ServerOwnedState server;
    private readonly GachaDatabase products;
    private readonly ServerCommandFlow flow;
    private readonly IToastService toasts;
    private readonly Action<IReadOnlyList<GachaPull>> showResult;
    private readonly UIText text;
    private readonly CompositeDisposable disposables = new CompositeDisposable();

    private long shownSeconds = long.MinValue; // 무료 보석 남은 시간을 마지막으로 그린 값(초가 바뀔 때만 다시 그린다)
    private bool disposed;

    // flow: 이 Presenter의 서버 명령 흐름(Dispose를 같이 한다). showResult: 뽑은 장비로 결과 창을 연다. text: 화면 글.
    public ShopTabPresenter(IShopTabView view, IServerCommands commands, ServerOwnedState server, GachaDatabase products,
        EquipmentDatabase equipment, ServerCommandFlow flow, IToastService toasts, Action<IReadOnlyList<GachaPull>> showResult, UIText text)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        this.commands = commands ?? throw new ArgumentNullException(nameof(commands));
        this.server = server ?? throw new ArgumentNullException(nameof(server));
        this.products = products ?? throw new ArgumentNullException(nameof(products));
        this.flow = flow ?? throw new ArgumentNullException(nameof(flow));
        this.toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        this.showResult = showResult ?? throw new ArgumentNullException(nameof(showResult));
        this.text = text ?? throw new ArgumentNullException(nameof(text));

        // 상품 이름은 뽑기 행이 아니라 화면 글 표에 있다(gacha.<id>.name).
        var rows = new List<ShopProductRow>();
        foreach (GachaData product in products.Entries)
        {
            if (product != null)
                rows.Add(new ShopProductRow(product.Id, text.Get(DataTextKeys.GachaProductName(product.Id)), FormatCost(text, product.GemCost)));
        }
        view.SetProducts(rows);
        view.SetOdds(text.Get(TextKeys.Shop.OddsTitle), BuildOdds(equipment, text));

        server.HasData.Subscribe(_ => RenderGems()).AddTo(disposables);
        server.Gems.Subscribe(_ => RenderGems()).AddTo(disposables);
        commands.Connection.Subscribe(_ => RenderConnection()).AddTo(disposables);
        server.FreeGem.Subscribe(_ => RenderFreeGem()).AddTo(disposables);
        commands.FreeGemReady.Subscribe(_ => RenderFreeGem()).AddTo(disposables);

        view.FreeGemTapped += HandleFreeGemTapped;
        view.ProductTapped += HandleProductTapped;
    }

    // 무료 보석의 남은 시간(초가 바뀔 때만 다시 그린다).
    public void Tick()
    {
        if (RemainingSeconds() != shownSeconds) RenderFreeGem();
    }

    public void Dispose()
    {
        disposed = true;
        view.FreeGemTapped -= HandleFreeGemTapped;
        view.ProductTapped -= HandleProductTapped;
        disposables.Dispose();
        flow.Dispose();
    }

    // ── 표시 문자열(글은 화면 글 표 docs/UI_DESIGN.md 10-11, 숫자·시각 표기는 코드) ──

    public static string FormatCost(UIText text, int gemCost) => text.Format(TextKeys.Shop.Cost, EquipmentText.Gems(gemCost));

    public static string FormatPercent(UIText text, double probability) =>
        text.Format(TextKeys.Common.Percent, (probability * 100d).ToString("0.00", CultureInfo.InvariantCulture));

    public static string FormatFreeGemReady(UIText text, long amount) => text.Format(TextKeys.Shop.FreeGemReady, EquipmentText.Gems(amount));

    // 남은 시간(올림한 초). 한 시간이 넘으면 시:분:초.
    public static string FormatFreeGemWaiting(UIText text, long seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        string clock = time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes}:{time.Seconds:00}";
        return text.Format(TextKeys.Shop.FreeGemWaiting, clock);
    }

    // ── 그리기 ──

    private void RenderGems()
    {
        view.SetGems(server.HasData.Value ? EquipmentText.Gems(server.Gems.Value) : EquipmentText.NoDataGems);
        RenderProducts();
    }

    // 연결 안내 한 줄. 서버에 닿지 않거나 서버가 받지 않으면 안내가 있고 버튼은 모양만 불가다.
    public static string FormatConnection(UIText text, ServerConnection connection)
    {
        switch (connection)
        {
            case ServerConnection.Offline: return text.Get(TextKeys.Shop.Offline);
            case ServerConnection.Unavailable: return text.Get(TextKeys.Shop.Unavailable);
            default: return ""; // Unknown(첫 응답 전), Online
        }
    }

    private void RenderConnection()
    {
        view.SetConnection(FormatConnection(text, commands.Connection.Value));
        RenderProducts();
        RenderFreeGem();
    }

    // 버튼이 "될 것 같은" 모양인가: 서버에 닿고 서버가 받는 상태(또는 아직 모른다).
    private bool CanReachServer
    {
        get
        {
            ServerConnection connection = commands.Connection.Value;
            return connection != ServerConnection.Offline && connection != ServerConnection.Unavailable;
        }
    }

    private void RenderProducts()
    {
        bool reachable = CanReachServer;
        foreach (GachaData product in products.Entries)
        {
            if (product == null) continue;
            view.SetProductAvailable(product.Id, reachable && !KnownShortOf(product.GemCost));
        }
    }

    private void RenderFreeGem()
    {
        shownSeconds = RemainingSeconds();
        bool reachable = CanReachServer;
        if (commands.FreeGemReady.Value)
            view.SetFreeGem(FormatFreeGemReady(text, server.FreeGem.Value.Amount), reachable);
        else if (shownSeconds < 0)
            view.SetFreeGem(text.Get(TextKeys.Shop.FreeGem), reachable); // 서버 시각이나 데이터를 모른다: 서버가 판정한다
        else
            view.SetFreeGem(FormatFreeGemWaiting(text, shownSeconds), false);
    }

    // 무료 보석까지 남은 초(올림). 받을 수 있으면 0, 모르면 -1.
    private long RemainingSeconds()
    {
        if (commands.FreeGemReady.Value) return 0;
        if (!server.HasData.Value || !commands.Clock.IsKnown) return -1;
        return (long)Math.Ceiling(commands.Clock.SecondsUntil(server.FreeGem.Value.ReadyAtMilliseconds));
    }

    // 데이터가 있고 보석이 모자란 것을 안다(데이터가 없으면 모른다: 서버가 판정한다).
    private bool KnownShortOf(long cost) => server.HasData.Value && server.Gems.Value < cost;

    private static IReadOnlyList<GachaOddsRow> BuildOdds(EquipmentDatabase equipment, UIText text)
    {
        var rows = new List<GachaOddsRow>();
        if (equipment == null) return rows;

        GachaOdds odds;
        try
        {
            odds = new GachaOdds(equipment.Entries);
        }
        catch (ArgumentException)
        {
            return rows; // 뽑을 장비가 없다: 데이터 검사가 에디터·빌드에서 막는다
        }

        foreach (EquipmentData e in odds.Pool)
            rows.Add(new GachaOddsRow(EquipmentText.Name(text, e.Id), e.Grade, FormatPercent(text, odds.Probability(e.Id))));
        return rows;
    }

    // ── 입력 ──

    private async void HandleProductTapped(int productId)
    {
        GachaData product = products.GetById(productId);
        if (product == null)
        {
            toasts.Show(ServerCommandFlow.FormatRejection(text, ServerRejectReason.UnknownProduct));
            return;
        }
        if (KnownShortOf(product.GemCost))
        {
            toasts.Show(ServerCommandFlow.FormatRejection(text, ServerRejectReason.NotEnoughGems));
            return;
        }

        CommandResult<GachaReward> result = await flow.Run("Gacha", () => commands.Gacha(productId));
        if (result.IsSuccess && !disposed) showResult(result.Value.Pulls);
    }

    private async void HandleFreeGemTapped()
    {
        if (!commands.FreeGemReady.Value && RemainingSeconds() > 0)
        {
            toasts.Show(ServerCommandFlow.FormatRejection(text, ServerRejectReason.NotReady));
            return;
        }

        await flow.Run("FreeGems", commands.ClaimFreeGems);
    }
}
