using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 상점 탭 Presenter(docs/SERVER_DESIGN.md 8-9, 8-11): 진짜 명령 서비스 + 가짜 서버(가짜 시계) + 가짜 View.
// 버튼 모양(보석 부족·연결 끊김·데이터 없음), 미리 판정(보내지 않음), 뽑기 성공 → 결과 창, 무료 보석의 남은 시간, 확률, 버린 뒤.
[TestFixture]
public class ShopTabPresenterTests
{
    private sealed class FakeView : IShopTabView
    {
        public string Gems, Connection, FreeGemLabel;
        public bool FreeGemAvailable;
        public List<ShopProductRow> Products = new List<ShopProductRow>();
        public readonly Dictionary<int, bool> ProductAvailable = new Dictionary<int, bool>();
        public List<GachaOddsRow> Odds = new List<GachaOddsRow>();
        public string OddsTitle;

        public event Action FreeGemTapped;
        public event Action<int> ProductTapped;

        public void SetGems(string text) => Gems = text;
        public void SetConnection(string text) => Connection = text;
        public void SetFreeGem(string label, bool available) { FreeGemLabel = label; FreeGemAvailable = available; }
        public void SetProducts(IReadOnlyList<ShopProductRow> products) => Products = products.ToList();
        public void SetProductAvailable(int productId, bool available) => ProductAvailable[productId] = available;
        public void SetOdds(string title, IReadOnlyList<GachaOddsRow> odds) { OddsTitle = title; Odds = odds.ToList(); }

        public void TapProduct(int id) => ProductTapped?.Invoke(id);
        public void TapFreeGem() => FreeGemTapped?.Invoke();
        public bool HasListeners => FreeGemTapped != null || ProductTapped != null;
    }

    private TestServer kit;
    private FakeGameServer fake;
    private CountingServer sent;
    private ServerOwnedState state;
    private ServerCommandService service;
    private FakeView view;
    private FakeToasts toasts;
    private FakeDialogs dialogs;
    private FakeInputBlock block;
    private ShopTabPresenter presenter;
    private readonly List<IReadOnlyList<GachaPull>> results = new List<IReadOnlyList<GachaPull>>();
    private readonly UIText text = TestServer.Text();

    [SetUp]
    public void SetUp()
    {
        kit = new TestServer();
        results.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        presenter?.Dispose();
        kit.Dispose();
    }

    private void Create(long initialGems = 3000, bool refresh = true)
    {
        kit.Rules = new FakeServerRules(initialGems, 300, 3_600_000);
        fake = kit.NewServer(TestServer.Instant);
        sent = new CountingServer(fake);
        state = kit.NewState();
        service = kit.NewService(sent, state);
        view = new FakeView();
        toasts = new FakeToasts();
        dialogs = new FakeDialogs();
        block = new FakeInputBlock();
        presenter = new ShopTabPresenter(view, service, state, kit.Products, kit.Equipment,
            new ServerCommandFlow(service, block.Acquire, dialogs, toasts, text), toasts, results.Add, text);
        if (refresh)
        {
            service.RefreshState();
            service.Tick();
        }
    }

    [Test]
    public void WithoutData_GemsAreADash_AndEverythingCanBePressed()
    {
        Create(refresh: false);
        Assert.AreEqual(EquipmentText.NoDataGems, view.Gems);
        Assert.IsTrue(view.ProductAvailable[1]);
        Assert.IsTrue(view.ProductAvailable[2]);
        Assert.AreEqual("무료 보석", view.FreeGemLabel);
        Assert.IsTrue(view.FreeGemAvailable, "서버가 판정한다");

        view.TapProduct(2); // 데이터가 없으면 모른다: 보낸다
        Assert.AreEqual(1, sent.Sent.Count(r => r.kind == ServerRequestKind.Gacha));
    }

    [Test]
    public void Products_AreBuiltFromTheTable_AndOddsFromTheWeights()
    {
        Create();
        CollectionAssert.AreEqual(new[] { 1, 2 }, view.Products.Select(p => p.ProductId));
        Assert.AreEqual("보석 2,700", view.Products[1].Cost);
        CollectionAssert.AreEqual(new[] { "상품1", "상품2" }, view.Products.Select(p => p.Name), "이름은 화면 글 표(gacha.<id>.name)");
        Assert.AreEqual("확률", view.OddsTitle);

        CollectionAssert.AreEqual(new[] { "장비1", "장비2", "장비3" }, view.Odds.Select(o => o.Name), "가중치 0인 장비 4는 없다");
        CollectionAssert.AreEqual(new[] { "60.00%", "30.00%", "10.00%" }, view.Odds.Select(o => o.Percent));
    }

    [Test]
    public void NotEnoughGems_LooksUnavailable_AndTapIsJudgedHere_WithoutSending()
    {
        Create(initialGems: 1000);
        Assert.AreEqual("1,000", view.Gems);
        Assert.IsTrue(view.ProductAvailable[1]);
        Assert.IsFalse(view.ProductAvailable[2], "2700 > 1000");

        int before = sent.Sent.Count;
        view.TapProduct(2);
        Assert.AreEqual(before, sent.Sent.Count, "보내지 않는다");
        CollectionAssert.AreEqual(new[] { "보석이 부족합니다" }, toasts.Shown);
        Assert.AreEqual(0, block.Active);
    }

    [Test]
    public void Gacha_Success_OpensTheResult_GemsFollow_NoToast()
    {
        Create();
        view.TapProduct(2);
        Assert.AreEqual(1, block.Active, "응답까지 막는다");
        CollectionAssert.IsEmpty(results);

        service.Tick();

        Assert.AreEqual(0, block.Active);
        Assert.AreEqual(1, results.Count);
        Assert.AreEqual(10, results[0].Count);
        Assert.AreEqual("300", view.Gems);
        Assert.IsFalse(view.ProductAvailable[2]);
        CollectionAssert.IsEmpty(toasts.Shown);
    }

    [Test]
    public void Offline_LooksUnavailable_WithANote_ButTapStillSends()
    {
        Create();
        fake.Network = new NetworkSimulation(0d, 0d, 0d, true);
        service.RefreshState();
        kit.RunUntil(service, 1.0); // 조회가 두 번 다 연결 실패 → Offline
        Assert.AreEqual("연결 필요", view.Connection);
        Assert.IsFalse(view.ProductAvailable[1]);
        Assert.IsFalse(view.FreeGemAvailable);

        int before = sent.Sent.Count;
        view.TapProduct(1);
        Assert.Greater(sent.Sent.Count, before, "보내는 것이 곧 연결 확인이다");
        kit.RunUntil(service, 2.0);
        Assert.IsTrue(dialogs.IsOpen, "결과를 모른다 → 확인창");
        Assert.AreEqual("서버에 연결할 수 없습니다", dialogs.Asked[0].Title);

        fake.Network = TestServer.Instant;
        dialogs.Answer(true); // 다시 시도
        service.Tick();
        Assert.AreEqual(1, results.Count);
        Assert.AreEqual("", view.Connection);
        Assert.IsTrue(view.ProductAvailable[1]);
    }

    // 서버가 요청을 받지 않음(고장, 8-16): 안내 "서버 점검 중", 모양만 불가, 누르면 그대로 보내고 거절은 토스트(확인창 아님).
    // 서버가 돌아오면(초기화 뒤 조회) 안내가 사라지고 버튼이 돌아온다.
    [Test]
    public void Unavailable_LooksUnavailable_WithAMaintenanceNote_TapStillSends_AndRecovers()
    {
        Directory.CreateDirectory(kit.Folder);
        File.WriteAllText(kit.DatabasePath, "{ broken");
        LogAssert.Expect(LogType.Error, new Regex("고장 상태로 시작"));
        Create();

        Assert.AreEqual("서버 점검 중", view.Connection);
        Assert.AreEqual(EquipmentText.NoDataGems, view.Gems, "받지 않는 서버는 상태를 주지 않는다(받은 것이 없으면 \"-\")");
        Assert.IsFalse(view.ProductAvailable[1]);
        Assert.IsFalse(view.FreeGemAvailable);

        int before = sent.Sent.Count;
        view.TapProduct(1);
        Assert.Greater(sent.Sent.Count, before, "보내는 것이 곧 서버가 돌아왔는지 묻는 것이다");
        service.Tick();
        CollectionAssert.AreEqual(new[] { "서버 점검 중입니다. 잠시 후 다시 시도해 주세요" }, toasts.Shown);
        Assert.IsFalse(dialogs.IsOpen, "결과를 아는 거절이다");
        Assert.AreEqual(0, block.Active);
        CollectionAssert.IsEmpty(results);

        view.TapFreeGem();
        service.Tick();
        Assert.AreEqual(2, toasts.Shown.Count);
        Assert.AreEqual("서버 점검 중입니다. 잠시 후 다시 시도해 주세요", toasts.Shown[1]);

        Assert.IsTrue(fake.TryResetAccount(Path.Combine(kit.Folder, "backups", "broken.json"), out string error), error);
        service.RefreshState();
        service.Tick();
        Assert.AreEqual("", view.Connection);
        Assert.IsTrue(view.ProductAvailable[1]);
        Assert.AreEqual("3,000", view.Gems);
    }

    [Test]
    public void FreeGem_Ready_Claim_ThenCountsDown()
    {
        Create();
        Assert.IsTrue(view.FreeGemAvailable);
        Assert.AreEqual("무료 보석 +300", view.FreeGemLabel);

        view.TapFreeGem();
        service.Tick();
        Assert.AreEqual("3,300", view.Gems);
        Assert.IsFalse(view.FreeGemAvailable);
        Assert.AreEqual("무료 보석 1:00:00", view.FreeGemLabel);

        kit.Advance(1.0);
        presenter.Tick();
        Assert.AreEqual("무료 보석 59:59", view.FreeGemLabel, "초가 바뀌면 다시 그린다");

        int before = sent.Sent.Count;
        view.TapFreeGem();
        Assert.AreEqual(before, sent.Sent.Count, "아직이면 보내지 않는다");
        CollectionAssert.AreEqual(new[] { "아직 받을 수 없습니다" }, toasts.Shown);

        kit.RunUntil(service, 3600.0, step: 10);
        presenter.Tick();
        Assert.IsTrue(view.FreeGemAvailable, "그 시각을 지나면 받을 수 있다");
    }

    [Test]
    public void Disposed_WhileWaiting_ReleasesTheBlock_AndOpensNothing()
    {
        Create();
        view.TapProduct(1);
        presenter.Dispose();
        Assert.AreEqual(0, block.Active);
        Assert.IsFalse(view.HasListeners);

        service.Tick();
        CollectionAssert.IsEmpty(results, "버린 뒤에는 결과 창을 열지 않는다");
        Assert.AreEqual(2700, state.Gems.Value, "상태는 서버 응답으로 맞는다");
        presenter = null;
    }

    [Test]
    public void Formats()
    {
        Assert.AreEqual("무료 보석 0:05", ShopTabPresenter.FormatFreeGemWaiting(text, 5));
        Assert.AreEqual("무료 보석 2:00:00", ShopTabPresenter.FormatFreeGemWaiting(text, 7200));
        Assert.AreEqual("무료 보석 0:00", ShopTabPresenter.FormatFreeGemWaiting(text, -3));
        Assert.AreEqual("12.35%", ShopTabPresenter.FormatPercent(text, 0.123456));
        Assert.AreEqual("보석 2,700", ShopTabPresenter.FormatCost(text, 2700));
    }
}
