using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints; // AllocatingGCMemory(할당 0 시험)
using UnityEngine.UI;
using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

// WindowManager의 스택 규칙(docs/UI_DESIGN.md 6-4): 스택 = [로드된 창: 구분 순, 같은 구분은 열린 순] + [로드 중인 창].
// 스택 맨 위가 화면 맨 위다. System 창은 그 위로 열린 Popup에게 뒤로가기를 넘기지 않고, 탭 전환(CloseBelow)으로 닫히지 않는다.
// 로드 중인 창은 구분을 모르므로 맨 위에서 뒤로가기를 먹기만 하고, 로드가 끝나면 자기 자리로 가며,
// 로드 중에 받은 닫기 기준은 로드가 끝날 때 적용된다(구분을 처음부터 알았던 것과 결과가 같다).
//
// 로더는 가짜다(FakeWindowLoader): 창마다 로드 완료를 늦출 수 있다.
[TestFixture]
public class WindowManagerTests
{
    private const int PopupBand = (int)UISortBand.Popup;
    private const int SystemBand = (int)UISortBand.System;
    private const int WindowBand = (int)UISortBand.Window;

    private sealed class FakePresenter : IWindowPresenter
    {
        public int Ticks;
        public bool Throws;

        public void Tick()
        {
            Ticks++;
            if (Throws) throw new InvalidOperationException("presenter tick failed");
        }

        public void Dispose() { }
    }

    private GameObject root;
    private readonly List<GameObject> prefabObjects = new List<GameObject>();
    private FakeWindowLoader loader;
    private InputBlocker inputBlocker;
    private WindowManager windows;
    private Dictionary<Type, UIWindow> views;
    private readonly Dictionary<Type, FakePresenter> presenters = new Dictionary<Type, FakePresenter>();
    private int presentersCreated;

    // 화면 시간과 창 영역(시험이 바꾼다). 기본은 0초, 화면 전체.
    private float now;
    private Rect safeRegion;
    private Rect tabRegion;

    [SetUp]
    public void SetUp()
    {
        // UIRoot처럼 루트 Canvas 밑에 창마다 중첩 Canvas가 생긴다.
        root = new GameObject("UIRootForTest", typeof(RectTransform));
        root.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

        loader = new FakeWindowLoader();
        AddPrefab<TestPopupAWindow>();
        AddPrefab<TestPopupBWindow>();
        AddPrefab<TestPanelWindow>();
        AddPrefab<TestSystemWindow>();
        AddPrefab<TestTabAWindow>();
        AddPrefab<TestTabBWindow>();

        now = 0f;
        safeRegion = new Rect(0f, 0f, 1f, 1f);
        tabRegion = new Rect(0f, 0f, 1f, 1f);
        inputBlocker = new InputBlocker(root.transform, TestUISettings.SpinnerDelaySeconds);
        windows = new WindowManager(root.transform, loader, inputBlocker, TestUISettings.Create(), TestText.Empty, () => now,
            region => region == WindowRegion.TabContent ? tabRegion : safeRegion);
        views = new Dictionary<Type, UIWindow>();
        presenters.Clear();
        presentersCreated = 0;

        windows.Bind<TestPopupAWindow, TestPopupAArgs>((view, _, __) => Present(view));
        windows.Bind<TestPopupBWindow, TestPopupBArgs>((view, _, __) => Present(view));
        windows.Bind<TestPanelWindow, TestPanelArgs>((view, _, __) => Present(view));
        windows.Bind<TestSystemWindow, TestSystemArgs>((view, _, __) => Present(view));
        windows.Bind<TestTabAWindow, TestTabAArgs>((view, _, __) => Present(view));
        windows.Bind<TestTabBWindow, TestTabBArgs>((view, _, __) => Present(view));
    }

    [TearDown]
    public void TearDown()
    {
        windows.Dispose();
        Object.DestroyImmediate(root);
        foreach (GameObject prefab in prefabObjects) Object.DestroyImmediate(prefab);
        prefabObjects.Clear();
    }

    private void AddPrefab<TWindow>() where TWindow : UIWindow
    {
        var prefab = new GameObject(typeof(TWindow).Name, typeof(RectTransform));
        prefab.SetActive(false); // 프리팹처럼 꺼 둔다. WindowHost가 복제본을 켠다.
        loader.Add(prefab.AddComponent<TWindow>());
        prefabObjects.Add(prefab);
    }

    private IWindowPresenter Present(UIWindow view)
    {
        views[view.GetType()] = view;
        presentersCreated++;
        var presenter = new FakePresenter();
        presenters[view.GetType()] = presenter;
        return presenter;
    }

    // 창의 Canvas(WindowHost가 붙인 것)
    private Canvas CanvasOf<TWindow>() where TWindow : UIWindow =>
        root.transform.Find(typeof(TWindow).Name).GetComponent<Canvas>();

    private int OrderOf<TWindow>() where TWindow : UIWindow => CanvasOf<TWindow>().sortingOrder;

    private Canvas Dim => root.transform.Find("Dim").GetComponent<Canvas>();

    private static bool IsClosed(WindowHandle handle) => handle.Closed.GetAwaiter().IsCompleted;

    private static WindowStatus StatusOf(WindowHandle handle)
    {
        var awaiter = handle.Closed.GetAwaiter();
        Assert.IsTrue(awaiter.IsCompleted, "창이 아직 닫히지 않았습니다.");
        return awaiter.GetResult();
    }

    // ── 구분 순서 삽입 ─────────────────────────────────────

    [Test]
    public void PopupOpenedAboveSystem_GoesBelowIt_AndBackDoesNotClosePopup()
    {
        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        Assert.AreEqual(SystemBand, OrderOf<TestSystemWindow>());
        Assert.AreEqual(PopupBand, OrderOf<TestPopupAWindow>(), "구분 안의 깊이는 0부터(밑의 System 창과 무관)");

        Assert.IsTrue(windows.Back(), "맨 위(System 창)가 뒤로가기를 먹는다");
        Assert.IsFalse(IsClosed(popup), "열린 순서로는 맨 위인 Popup이 닫히면 안 된다");
        Assert.IsFalse(IsClosed(system));
    }

    [Test]
    public void SameBand_KeepsOpenOrder_AndDepthOrders()
    {
        WindowHandle panel = windows.Open<TestPanelWindow>(new TestPanelArgs());
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        WindowHandle b = windows.Open<TestPopupBWindow>(new TestPopupBArgs());

        Assert.AreEqual(WindowBand, OrderOf<TestPanelWindow>());
        Assert.AreEqual(PopupBand + 0, OrderOf<TestPopupAWindow>());
        Assert.AreEqual(PopupBand + 10, OrderOf<TestPopupBWindow>(), "같은 구분은 열린 순, 창 하나가 10칸");

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(b), "같은 구분에서는 나중에 연 창이 위");
        Assert.IsFalse(IsClosed(a));
        Assert.AreEqual(PopupBand + 0, OrderOf<TestPopupAWindow>());

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(a));

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(panel));
        Assert.IsFalse(windows.Back(), "창이 없으면 처리하지 않는다");
    }

    [Test]
    public void LowerBandOpenedLater_GoesBelowHigherBand()
    {
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        WindowHandle panel = windows.Open<TestPanelWindow>(new TestPanelArgs());

        Assert.AreEqual(WindowBand, OrderOf<TestPanelWindow>());
        Assert.AreEqual(PopupBand, OrderOf<TestPopupAWindow>());

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(a), "뒤로가기는 화면 맨 위(Popup)부터");
        Assert.IsFalse(IsClosed(panel));
    }

    // ── Tick ────────────────────────────────────────────────

    // 구조 점검 C4: 한 창의 Presenter가 Tick에서 예외를 내도 그 프레임의 나머지 창은 돌고, 예외를 낸 창은 열린 채 다음 프레임에도 Tick을 받는다.
    [Test]
    public void PresenterTickThrows_OtherWindowsStillTick_AndItStaysOpen()
    {
        WindowHandle panel = windows.Open<TestPanelWindow>(new TestPanelArgs());
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        FakePresenter top = presenters[typeof(TestPopupAWindow)];
        FakePresenter below = presenters[typeof(TestPanelWindow)];
        top.Throws = true; // 맨 위 창이 먼저 Tick을 받는다
        int belowTicks = below.Ticks;
        int topTicks = top.Ticks;

        for (int frame = 1; frame <= 2; frame++)
        {
            LogAssert.Expect(LogType.Exception, new Regex("presenter tick failed"));
            windows.Tick();

            Assert.AreEqual(belowTicks + frame, below.Ticks, "밑의 창은 위 창의 예외와 무관하게 돈다");
            Assert.AreEqual(topTicks + frame, top.Ticks, "예외를 낸 창도 다음 프레임에 다시 Tick을 받는다");
        }

        Assert.IsFalse(IsClosed(popup), "예외를 낸 창을 닫지 않는다");
        Assert.IsFalse(IsClosed(panel));
    }

    // ── 로드 중인 창 ───────────────────────────────────────

    // 창의 구분은 창 형식의 [Window]라 요청받은 순간에 안다(10-12). 로드 중인 창도 처음부터 자기 구분 자리에 있다.
    [Test]
    public void LoadingWindow_SitsInItsBandFromTheStart()
    {
        WindowHandle b = windows.Open<TestPopupBWindow>(new TestPopupBArgs());

        loader.Defer<TestSystemWindow>();
        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());
        Assert.IsTrue(inputBlocker.IsBlocked.Value, "로드 중에는 입력을 막는다");

        Assert.IsTrue(windows.Back(), "맨 위(System 구분)의 창이 로드 중이면 뒤로가기를 먹기만 한다");
        Assert.IsFalse(IsClosed(b), "로드 중인 System 창 밑의 Popup이 닫히면 안 된다");

        loader.Finish<TestSystemWindow>();
        Assert.IsFalse(inputBlocker.IsBlocked.Value);
        Assert.AreEqual(SystemBand, OrderOf<TestSystemWindow>());

        // System 창이 떠 있을 때 요청한 Popup은 로드 중에도 System 밑이다: 뒤로가기는 맨 위의 System 창이 받는다(로드 중인 팝업이 가로채지 않는다).
        loader.Defer<TestPopupAWindow>();
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Assert.IsTrue(windows.Back());
        Assert.IsFalse(IsClosed(a) || IsClosed(b) || IsClosed(system), "System 창은 뒤로가기로 닫히지 않고, 밑의 창으로 넘기지도 않는다");

        loader.Finish<TestPopupAWindow>();
        Assert.AreEqual(PopupBand + 0, OrderOf<TestPopupBWindow>());
        Assert.AreEqual(PopupBand + 10, OrderOf<TestPopupAWindow>(), "같은 구분에서는 나중에 요청한 창이 위");
        Assert.AreEqual(SystemBand, OrderOf<TestSystemWindow>());

        windows.Back();
        Assert.IsFalse(IsClosed(a) || IsClosed(b) || IsClosed(system), "맨 위는 여전히 뒤로가기로 닫히지 않는 System 창");
    }

    // 같은 구분 안의 순서는 요청한 순서다. 로드가 끝난 순서와 무관하다.
    [Test]
    public void LoadsFinishingOutOfOrder_StackKeepsRequestOrder()
    {
        loader.Defer<TestPopupAWindow>();
        loader.Defer<TestPopupBWindow>();
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        WindowHandle b = windows.Open<TestPopupBWindow>(new TestPopupBArgs());

        loader.Finish<TestPopupBWindow>();
        Assert.AreEqual(PopupBand, OrderOf<TestPopupBWindow>(), "A는 아직 그림이 없어 깊이를 차지하지 않는다");

        loader.Finish<TestPopupAWindow>();
        Assert.AreEqual(PopupBand, OrderOf<TestPopupAWindow>(), "먼저 요청한 A가 밑");
        Assert.AreEqual(PopupBand + 10, OrderOf<TestPopupBWindow>(), "나중에 요청한 B가 위(먼저 로드됐어도)");

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(b), "화면 맨 위가 먼저 닫힌다");
        Assert.IsFalse(IsClosed(a));
    }

    // 보이는 맨 위 창이 뒤로가기를 받는다. 그 밑에서 로드 중인 창이 가로채지 않는다.
    [Test]
    public void Back_GoesToTheTopWindow_NotToOneStillLoadingBelowIt()
    {
        loader.Defer<TestPopupAWindow>();
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());   // 먼저 요청, 아직 로드 중
        WindowHandle b = windows.Open<TestPopupBWindow>(new TestPopupBArgs());   // 나중에 요청, 바로 뜬다

        Assert.IsTrue(windows.Back());
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(b), "보이는 맨 위 창이 닫힌다");
        Assert.IsFalse(IsClosed(a));

        Assert.IsTrue(windows.Back(), "이제 맨 위는 로드 중인 A: 먹기만 한다");
        Assert.IsFalse(IsClosed(a));

        loader.Finish<TestPopupAWindow>();
        Assert.AreEqual(PopupBand, OrderOf<TestPopupAWindow>());
        Assert.IsFalse(IsClosed(a));
    }

    // ── 닫기 기준(Exclusive, 탭 전환) ──────────────────────

    [Test]
    public void CloseBelowSystem_ClosesLowerBands_KeepsSystemWindow()
    {
        WindowHandle panel = windows.Open<TestPanelWindow>(new TestPanelArgs());
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());

        windows.CloseBelow(UISortBand.System);

        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(panel));
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(a));
        Assert.IsFalse(IsClosed(system));
        Assert.AreEqual(SystemBand, OrderOf<TestSystemWindow>());
        Assert.AreEqual(SystemBand - 1, Dim.sortingOrder);
    }

    // 로드 중인 창도 구분을 아니까 같은 규칙으로 그 자리에서 닫는다(예전에는 기준을 기억했다가 로드가 끝날 때 닫았다).
    [Test]
    public void CloseBelow_ClosesLoadingWindowsOfLowerBands_AtOnce()
    {
        loader.Defer<TestPopupAWindow>();
        loader.Defer<TestSystemWindow>();
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());

        windows.CloseBelow(UISortBand.System);
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(a), "Popup은 기준(System)보다 낮다: 로드 중이어도 바로 닫힌다");
        Assert.IsFalse(IsClosed(system), "System 창은 기준보다 낮지 않아 남는다");

        // 닫은 뒤에 요청한 창은 그대로 열린다.
        loader.Defer<TestPopupBWindow>();
        WindowHandle b = windows.Open<TestPopupBWindow>(new TestPopupBArgs());

        loader.Finish<TestPopupAWindow>(); // 닫힌 창의 프리팹이 늦게 왔다: 쓰지 않는다
        Assert.IsFalse(views.ContainsKey(typeof(TestPopupAWindow)), "닫힌 창의 Presenter는 만들지 않는다");
        Assert.IsNull(root.transform.Find(nameof(TestPopupAWindow)), "늦게 온 프리팹으로 창을 만들지 않는다");

        loader.Finish<TestSystemWindow>();
        Assert.IsFalse(IsClosed(system));

        loader.Finish<TestPopupBWindow>();
        Assert.IsFalse(IsClosed(b));

        Assert.AreEqual(2, presentersCreated);
        Assert.IsFalse(inputBlocker.IsBlocked.Value, "닫힌 창의 입력 차단도 풀린다");
        Assert.AreEqual(SystemBand, OrderOf<TestSystemWindow>());
        Assert.AreEqual(PopupBand, OrderOf<TestPopupBWindow>());
    }

    [Test]
    public void CloseBelow_LeavesLoadingWindowsAtOrAboveTheThreshold()
    {
        loader.Defer<TestPanelWindow>();
        WindowHandle panel = windows.Open<TestPanelWindow>(new TestPanelArgs()); // Window 구분, 로드 중

        windows.CloseBelow(UISortBand.Fx);
        windows.CloseBelow(UISortBand.Window);
        Assert.IsFalse(IsClosed(panel), "기준과 같거나 높은 구분의 창은 로드 중이어도 남는다");

        windows.CloseBelow(UISortBand.Popup);
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(panel));

        int before = presentersCreated;
        loader.Finish<TestPanelWindow>();
        Assert.AreEqual(before, presentersCreated);
    }

    // ── Exclusive(탭) ──────────────────────────────────────
    // 열릴 때 System 밑을 닫는다. 새 탭이 보이는 순간(로드가 끝난 순간), 먼저 요청된 창에만 적용한다.

    [Test]
    public void Exclusive_ClosesEarlierWindowsBelowSystem_KeepsSystem()
    {
        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());
        WindowHandle tabA = windows.Open<TestTabAWindow>(new TestTabAArgs());
        WindowHandle panel = windows.Open<TestPanelWindow>(new TestPanelArgs());
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        WindowHandle tabB = windows.Open<TestTabBWindow>(new TestTabBArgs());

        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(tabA), "이전 탭");
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(panel), "같은 구분의 다른 창");
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(popup), "위 구분이어도 System 밑이면 닫힌다");
        Assert.IsFalse(IsClosed(system), "System 창은 화면 이동과 상관없이 남는다");
        Assert.IsFalse(IsClosed(tabB));
        Assert.AreEqual(WindowBand, OrderOf<TestTabBWindow>(), "새 탭이 Window 구분의 바닥(깊이 0)");
    }

    [Test]
    public void Exclusive_KeepsWindowsRequestedAfterIt()
    {
        WindowHandle tabA = windows.Open<TestTabAWindow>(new TestTabAArgs());

        loader.Defer<TestTabBWindow>();
        WindowHandle tabB = windows.Open<TestTabBWindow>(new TestTabBArgs());
        Assert.IsFalse(IsClosed(tabA), "새 탭이 보이기 전까지 이전 탭은 그대로");

        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs()); // 새 탭을 요청한 뒤에 연 팝업
        loader.Finish<TestTabBWindow>();

        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(tabA));
        Assert.IsFalse(IsClosed(popup), "나중에 요청한 팝업은 새 탭 위에 남는다");
        Assert.IsFalse(IsClosed(tabB));
        Assert.AreEqual(WindowBand, OrderOf<TestTabBWindow>());
        Assert.AreEqual(PopupBand, OrderOf<TestPopupAWindow>());

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(popup), "뒤로가기는 화면 맨 위(팝업)부터");
        Assert.IsFalse(IsClosed(tabB));
        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(tabB), "탭도 뒤로가기로 닫힌다");
    }

    [Test]
    public void Exclusive_EarlierWindowStillLoading_IsDismissedAtOnce()
    {
        loader.Defer<TestPopupAWindow>();
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        WindowHandle tab = windows.Open<TestTabAWindow>(new TestTabAArgs());
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(popup), "탭보다 먼저 요청된 팝업은 로드 중이어도 닫힌다(새 탭 위에 뜨지 않는다)");

        int before = presentersCreated;
        loader.Finish<TestPopupAWindow>();

        Assert.AreEqual(before, presentersCreated, "Presenter를 만들지 않는다");
        Assert.IsFalse(IsClosed(tab));
    }

    [Test]
    public void Exclusive_EarlierSystemWindowStillLoading_Stays()
    {
        loader.Defer<TestSystemWindow>();
        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());

        windows.Open<TestTabAWindow>(new TestTabAArgs());
        loader.Finish<TestSystemWindow>();

        Assert.IsFalse(IsClosed(system));
        Assert.AreEqual(SystemBand, OrderOf<TestSystemWindow>());
    }

    [Test]
    public void Exclusive_LaterRequestWins_WhenLoadsFinishOutOfOrder()
    {
        loader.Defer<TestTabAWindow>();
        WindowHandle tabA = windows.Open<TestTabAWindow>(new TestTabAArgs());
        WindowHandle tabB = windows.Open<TestTabBWindow>(new TestTabBArgs()); // 나중에 요청했지만 먼저 로드가 끝난다
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(tabA), "나중에 요청한 탭이 보이는 순간, 먼저 요청한 탭은 로드 중이어도 닫힌다");

        int before = presentersCreated;
        loader.Finish<TestTabAWindow>();

        Assert.AreEqual(before, presentersCreated, "먼저 요청한 탭은 늦게 로드돼도 뜨지 않는다");
        Assert.IsFalse(IsClosed(tabB));
    }

    [Test]
    public void Exclusive_LoadFailure_KeepsPreviousWindows()
    {
        WindowHandle tabA = windows.Open<TestTabAWindow>(new TestTabAArgs());
        WindowHandle popup = windows.Open<TestPopupBWindow>(new TestPopupBArgs());

        loader.Defer<TestTabBWindow>();
        WindowHandle tabB = windows.Open<TestTabBWindow>(new TestTabBArgs());

        LogAssert.Expect(LogType.Error, new Regex("TestTabBWindow 프리팹이 없습니다"));
        loader.FinishMissing<TestTabBWindow>();

        Assert.AreEqual(WindowStatus.Failed, StatusOf(tabB));
        Assert.IsFalse(IsClosed(tabA), "새 탭을 열지 못하면 화면이 바뀌지 않는다");
        Assert.IsFalse(IsClosed(popup));
    }

    [Test]
    public void Exclusive_ReopeningSameTab_IsAlreadyOpen_AndClosesNothing()
    {
        WindowHandle tab = windows.Open<TestTabAWindow>(new TestTabAArgs());
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        WindowHandle again = windows.Open<TestTabAWindow>(new TestTabAArgs());

        Assert.AreEqual(WindowStatus.AlreadyOpen, StatusOf(again));
        Assert.IsFalse(IsClosed(tab));
        Assert.IsFalse(IsClosed(popup), "열지 않았으니 아무것도 닫지 않는다");
    }

    // ── 화면 설정 ──────────────────────────────────────────

    // 창(View)은 화면 설정을 초기화 때 받는다(정적 조회 없이 WindowManager가 넣는다). OnInitialize에서 이미 쓸 수 있다.
    [Test]
    public void Windows_ReceiveTheScreenSettings_BeforeTheyInitialize()
    {
        UISettings settings = TestUISettings.Create(doubleTapIntervalSeconds: 0.25f);
        var manager = new WindowManager(root.transform, loader, inputBlocker, settings, TestText.Empty);
        manager.Bind<TestPopupAWindow, TestPopupAArgs>((view, _, __) => Present(view));

        manager.Open<TestPopupAWindow>(new TestPopupAArgs());

        var popup = (TestPopupAWindow)views[typeof(TestPopupAWindow)];
        Assert.AreSame(settings, popup.ReceivedSettings);
        Assert.IsTrue(popup.SettingsSeenAtInitialize);
        manager.Dispose();
    }

    [Test]
    public void WindowManager_RequiresScreenSettingsAndText()
    {
        Assert.Throws<ArgumentNullException>(() => new WindowManager(root.transform, loader, inputBlocker, null, TestText.Empty));
        Assert.Throws<ArgumentNullException>(() => new WindowManager(root.transform, loader, inputBlocker, TestUISettings.Create(), null));
    }

    // ── 바깥 터치의 유예 (팝업 더블탭) ─────────────────────

    private void TouchOutside() => Dim.GetComponentInChildren<Button>().onClick.Invoke();

    // 팝업을 여는 버튼을 빠르게 두 번 누르면 둘째 탭이 방금 뜬 딤에 떨어진다. 보인 뒤 유예 시간 안의 바깥 터치는 딤이 먹기만 한다.
    [Test]
    public void OutsideTouch_RightAfterOpening_IsEaten_ThenClosesAtTheGuard()
    {
        now = 5f;
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        now = 5f + TestUISettings.DoubleTapIntervalSeconds * 0.9f;
        TouchOutside();
        Assert.IsFalse(IsClosed(popup), "더블탭의 둘째 탭");
        Assert.IsTrue(windows.HasModal.Value);

        now = 5f + TestUISettings.DoubleTapIntervalSeconds;
        TouchOutside();
        Assert.IsTrue(IsClosed(popup), "유예가 지나면 바깥 터치로 닫힌다");
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(popup));
    }

    // 유예는 맨 위 모달이 보인 때부터 센다(밑의 팝업이 오래 떠 있었어도 새 팝업은 보호된다).
    [Test]
    public void OutsideGuard_CountsFromTheTopModalsOwnOpening()
    {
        now = 0f;
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        now = 10f;
        WindowHandle b = windows.Open<TestPopupBWindow>(new TestPopupBArgs());

        now = 10f + TestUISettings.DoubleTapIntervalSeconds * 0.5f;
        TouchOutside();
        Assert.IsFalse(IsClosed(b));

        now = 10f + TestUISettings.DoubleTapIntervalSeconds;
        TouchOutside();
        Assert.IsTrue(IsClosed(b));
        Assert.IsFalse(IsClosed(a), "한 번에 맨 위 하나만 닫는다");
    }

    // ── 창의 영역 (SafeArea, 하단 UI) ──────────────────────

    private static RectTransform ContentOf(UIWindow view) => (RectTransform)view.transform.parent;

    [Test]
    public void Windows_ArePlacedInTheirRegion_AndFollowWhenItChanges()
    {
        safeRegion = new Rect(0.05f, 0.03f, 0.9f, 0.9f);
        tabRegion = new Rect(0f, 0.12f, 1f, 0.25f);

        windows.Open<TestTabAWindow>(new TestTabAArgs());
        windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        RectTransform tab = ContentOf(views[typeof(TestTabAWindow)]);
        RectTransform popup = ContentOf(views[typeof(TestPopupAWindow)]);

        Assert.AreEqual(tabRegion.min, tab.anchorMin, "탭 창 = HUD의 탭 내용 영역");
        Assert.AreEqual(tabRegion.max, tab.anchorMax);
        Assert.AreEqual(safeRegion.min, popup.anchorMin, "팝업 = 안전 영역");
        Assert.AreEqual(safeRegion.max, popup.anchorMax);
        Assert.AreEqual(Vector2.zero, popup.offsetMin);
        Assert.AreEqual(Vector2.zero, popup.offsetMax);

        safeRegion = new Rect(0f, 0.08f, 1f, 0.85f);
        tabRegion = new Rect(0f, 0.2f, 1f, 0.3f);
        windows.RefreshRegions();
        Assert.AreEqual(tabRegion.min, tab.anchorMin, "안전 영역이 바뀌면 다시 맞춘다");
        Assert.AreEqual(safeRegion.max, popup.anchorMax);
    }

    [Test]
    public void Layout_NormalizeClampsToTheScreen_AndStretchUsesAnchorsOnly()
    {
        Rect r = UILayout.Normalize(new Rect(-10f, 100f, 1100f, 1720f), new Vector2(1080f, 1920f));
        Assert.AreEqual(0f, r.xMin, 1e-6);
        Assert.AreEqual(100f / 1920f, r.yMin, 1e-6);
        Assert.AreEqual(1f, r.xMax, 1e-6, "화면 밖은 자른다");
        Assert.AreEqual(1820f / 1920f, r.yMax, 1e-6);
        Assert.AreEqual(new Rect(0f, 0f, 1f, 1f), UILayout.Normalize(new Rect(0f, 0f, 5f, 5f), Vector2.zero), "화면 크기를 모르면 전체");

        var go = new GameObject("StretchTest", typeof(RectTransform));
        try
        {
            var rect = (RectTransform)go.transform;
            rect.offsetMin = new Vector2(3f, 4f);
            UILayout.Stretch(rect, new Rect(0.1f, 0.2f, 0.5f, 0.6f));
            Assert.AreEqual(0.1f, rect.anchorMin.x, 1e-6);
            Assert.AreEqual(0.2f, rect.anchorMin.y, 1e-6);
            Assert.AreEqual(0.6f, rect.anchorMax.x, 1e-6);
            Assert.AreEqual(0.8f, rect.anchorMax.y, 1e-6);
            Assert.AreEqual(Vector2.zero, rect.offsetMin);
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    // ── 닫히지 않는 창 ─────────────────────────────────────

    [Test]
    public void WindowThatRefusesBackAndOutside_StaysOpen()
    {
        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());

        for (int i = 0; i < 3; i++) Assert.IsTrue(windows.Back(), "뒤로가기는 먹는다(밑의 UI로 넘어가지 않는다)");
        Dim.GetComponentInChildren<Button>().onClick.Invoke(); // 딤(바깥) 터치

        Assert.IsFalse(IsClosed(system));
        Assert.IsTrue(windows.HasModal.Value);
    }

    // ── 딤 ─────────────────────────────────────────────────

    [Test]
    public void Dim_SitsJustBelowTopModal()
    {
        Assert.IsFalse(Dim.enabled, "모달이 없으면 딤도 없다");

        windows.Open<TestPanelWindow>(new TestPanelArgs());
        Assert.IsFalse(Dim.enabled, "모달이 아닌 창은 딤을 띄우지 않는다");

        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Assert.IsTrue(Dim.enabled);
        Assert.AreEqual(PopupBand - 1, Dim.sortingOrder);

        WindowHandle system = windows.Open<TestSystemWindow>(new TestSystemArgs());
        Assert.AreEqual(SystemBand - 1, Dim.sortingOrder, "딤은 맨 위 모달(System) 바로 밑, Popup은 딤 아래");

        windows.Open<TestPopupBWindow>(new TestPopupBArgs()); // System 밑에 들어간다
        Assert.AreEqual(SystemBand - 1, Dim.sortingOrder);

        system.Close();
        Assert.AreEqual(PopupBand + 10 - 1, Dim.sortingOrder, "System이 닫히면 남은 맨 위 모달(B) 밑으로");

        a.Close();
        Assert.AreEqual(PopupBand - 1, Dim.sortingOrder, "B가 깊이 0으로 내려온다");
    }

    // ── 전환 연출 (docs/UI_DESIGN.md 10-9) ──────────────────
    // 논리 상태(열림, 결과, 스택, 입력)는 즉시, 그림만 보임 진행을 따라 화면 시간으로 움직인다. 연출이 없는 창은 전과 같다.

    private const float DefaultDimAlpha = 0.6f; // UIWindow의 딤 색 기본값

    private WindowTransition AddTransition<TWindow>(float openSeconds, float closeSeconds, float hiddenScale = 0.5f, float hiddenAlpha = 0f)
        where TWindow : UIWindow
    {
        GameObject prefab = prefabObjects.Find(p => p.name == typeof(TWindow).Name);
        var transition = prefab.AddComponent<WindowTransition>();
        var serialized = new UnityEditor.SerializedObject(transition);
        serialized.FindProperty("openSeconds").floatValue = openSeconds;
        serialized.FindProperty("closeSeconds").floatValue = closeSeconds;
        serialized.FindProperty("hiddenScale").floatValue = hiddenScale;
        serialized.FindProperty("hiddenAlpha").floatValue = hiddenAlpha;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return transition;
    }

    private TWindow ViewOf<TWindow>() where TWindow : UIWindow => CanvasOf<TWindow>().GetComponentInChildren<TWindow>(true);
    private float AlphaOf<TWindow>() where TWindow : UIWindow => ViewOf<TWindow>().GetComponent<CanvasGroup>().alpha;
    private float ScaleOf<TWindow>() where TWindow : UIWindow => ViewOf<TWindow>().transform.localScale.x;
    private bool IsDrawn<TWindow>() where TWindow : UIWindow => CanvasOf<TWindow>().enabled;
    private bool TakesInput<TWindow>() where TWindow : UIWindow => CanvasOf<TWindow>().GetComponent<GraphicRaycaster>().enabled;
    private bool DimTakesInput => Dim.GetComponent<GraphicRaycaster>().enabled;
    private float DimAlpha => Dim.GetComponentInChildren<Image>(true).color.a;

    // 한 프레임: 화면 시간을 밀고 Tick.
    private void Frame(float seconds)
    {
        now += seconds;
        windows.Tick();
    }

    [Test]
    public void Transition_Open_IsOpenAtOnce_PictureFollowsScreenTime()
    {
        AddTransition<TestPopupAWindow>(openSeconds: 0.2f, closeSeconds: 0.1f, hiddenScale: 0.5f, hiddenAlpha: 0f);
        WindowHandle handle = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        Assert.AreEqual(1, presentersCreated, "열기는 바로 끝난다(Presenter가 있다)");
        Assert.IsTrue(TakesInput<TestPopupAWindow>(), "입력은 바로 받는다");
        Assert.IsTrue(IsDrawn<TestPopupAWindow>());
        Assert.AreEqual(0f, AlphaOf<TestPopupAWindow>(), 1e-6, "숨은 자리에서 시작한다(한 프레임도 다 보인 채로 그리지 않는다)");
        Assert.AreEqual(0.5f, ScaleOf<TestPopupAWindow>(), 1e-6);

        Frame(0.1f);
        float half = AlphaOf<TestPopupAWindow>();
        Assert.That(half, Is.GreaterThan(0.5f).And.LessThan(1f), "감속 곡선: 시간의 절반에 절반보다 많이 보인다");

        Frame(0.1f);
        Assert.AreEqual(1f, AlphaOf<TestPopupAWindow>(), 1e-6);
        Assert.AreEqual(1f, ScaleOf<TestPopupAWindow>(), 1e-6, "다 보이면 원래 크기");
        Assert.IsFalse(IsClosed(handle));
    }

    [Test]
    public void Transition_Close_ResultAndStackAtOnce_AfterimageTakesNoInput_ThenHides()
    {
        AddTransition<TestPopupAWindow>(openSeconds: 0.2f, closeSeconds: 0.1f);
        WindowHandle panel = windows.Open<TestPanelWindow>(new TestPanelArgs());
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Frame(0.2f);

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(popup), "결과는 닫기 요청 때 바로 온다");
        Assert.IsFalse(windows.HasModal.Value, "스택에서 바로 빠졌다");
        Assert.IsFalse(TakesInput<TestPopupAWindow>(), "잔상은 입력을 받지 않는다");
        Assert.IsTrue(IsDrawn<TestPopupAWindow>(), "그림은 아직 남아 있다");

        windows.Back();
        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(panel), "잔상은 뒤로가기를 받지 않는다: 다음 창이 받는다");

        Frame(0.05f);
        Assert.IsTrue(IsDrawn<TestPopupAWindow>());
        Assert.That(AlphaOf<TestPopupAWindow>(), Is.GreaterThan(0f).And.LessThan(1f));
        Frame(0.05f);
        Assert.IsFalse(IsDrawn<TestPopupAWindow>(), "진행이 0에 닿으면 그림을 끈다");
    }

    [Test]
    public void Transition_ReopenWhileClosing_ContinuesFromWhereItWas()
    {
        AddTransition<TestPopupAWindow>(openSeconds: 0.2f, closeSeconds: 0.2f);
        WindowHandle first = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Frame(0.2f);
        first.Close();
        Frame(0.1f); // 진행 0.5
        float during = AlphaOf<TestPopupAWindow>();

        WindowHandle second = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        Assert.IsFalse(IsClosed(second));
        Assert.AreEqual(2, presentersCreated, "다시 연 것은 새 열기다(새 Presenter)");
        Assert.IsTrue(TakesInput<TestPopupAWindow>());
        Assert.AreEqual(during, AlphaOf<TestPopupAWindow>(), 1e-6, "그 자리의 진행에서 방향만 바뀐다(튀지 않는다)");
        Frame(0.1f);
        Assert.AreEqual(1f, AlphaOf<TestPopupAWindow>(), 1e-6, "남은 거리(0.5)만큼만 걸린다");
    }

    [Test]
    public void WindowWithoutTransition_ShowsAndHidesAtOnce_AsBefore()
    {
        WindowHandle popup = windows.Open<TestPopupBWindow>(new TestPopupBArgs());
        Assert.IsTrue(IsDrawn<TestPopupBWindow>());
        Assert.IsTrue(TakesInput<TestPopupBWindow>());

        windows.Back();

        Assert.AreEqual(WindowStatus.Dismissed, StatusOf(popup));
        Assert.IsFalse(IsDrawn<TestPopupBWindow>(), "연출이 없으면 바로 숨는다");
        Assert.IsFalse(TakesInput<TestPopupBWindow>());
        Assert.IsFalse(Dim.enabled);
    }

    [Test]
    public void Transition_Dim_InputFollowsTheStack_PictureFollowsTheOwnersProgress()
    {
        AddTransition<TestPopupAWindow>(openSeconds: 0.2f, closeSeconds: 0.2f);

        windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Assert.IsTrue(DimTakesInput, "모달이 열리면 딤이 바로 밑을 막는다");
        Assert.AreEqual(0f, DimAlpha, 1e-6, "그림은 창과 함께 나타난다");
        Frame(0.2f);
        Assert.AreEqual(DefaultDimAlpha, DimAlpha, 1e-5);

        windows.Back();
        Assert.IsFalse(DimTakesInput, "닫으면 입력은 바로 푼다(잔상 밑이 눌린다)");
        Assert.IsTrue(Dim.enabled, "그림은 잔상과 함께 옅어진다");
        Frame(0.1f);
        Assert.That(DimAlpha, Is.GreaterThan(0f).And.LessThan(DefaultDimAlpha));
        Assert.AreEqual(DefaultDimAlpha * AlphaOf<TestPopupAWindow>(), DimAlpha, 1e-5, "딤은 창의 그림과 같은 곡선으로 옅어진다(숨은 투명도 0인 창)");
        Frame(0.1f);
        Assert.IsFalse(Dim.enabled, "잔상이 다 사라지면 딤도 숨는다");
    }

    [Test]
    public void Transition_TopModalCloses_DimMovesToTheModalBelowAtOnce()
    {
        AddTransition<TestPopupAWindow>(openSeconds: 0.2f, closeSeconds: 0.2f);
        windows.Open<TestPopupBWindow>(new TestPopupBArgs());
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Frame(0.2f);

        a.Close();

        Assert.AreEqual(UISort.DimOrder(OrderOf<TestPopupBWindow>()), Dim.sortingOrder, "딤은 밑의 모달 바로 아래로 옮겨 간다");
        Assert.IsTrue(DimTakesInput);
        Assert.AreEqual(DefaultDimAlpha, DimAlpha, 1e-5, "밑의 모달은 다 보인 채라 딤도 그대로 진하다");
        Assert.IsTrue(IsDrawn<TestPopupAWindow>(), "닫힌 창의 잔상은 위에서 사라지는 중");
    }

    [Test]
    public void Transition_DisposeWhileClosing_HidesAtOnce()
    {
        AddTransition<TestPopupAWindow>(openSeconds: 0.2f, closeSeconds: 0.2f);
        WindowHandle a = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Frame(0.2f);
        a.Close();
        Assert.IsTrue(IsDrawn<TestPopupAWindow>());

        WindowHandle b = windows.Open<TestPopupBWindow>(new TestPopupBArgs());
        windows.Dispose();

        Assert.AreEqual(WindowStatus.Cancelled, StatusOf(b));
        Assert.IsFalse(IsDrawn<TestPopupAWindow>(), "잔상도 남기지 않는다");
        Assert.IsFalse(IsDrawn<TestPopupBWindow>());
    }

    // 움직이는 동안의 Tick은 할당이 없다(매 프레임 도는 길).
    [Test]
    public void Transition_TickWhileMoving_AllocatesNothing()
    {
        AddTransition<TestPopupAWindow>(openSeconds: 1f, closeSeconds: 1f);
        windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        Frame(0.01f); // 처음 한 번은 뺀다

        Assert.That(() =>
        {
            for (int i = 0; i < 30; i++) Frame(0.01f);
        }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());
        Assert.That(AlphaOf<TestPopupAWindow>(), Is.GreaterThan(0f).And.LessThan(1f), "아직 움직이는 중에 쟀다");
    }

    // 창 목록 검사: 연출 값(시간 0 이상, 크기 > 0, 투명도 0~1)과 탭(Exclusive)에는 연출을 두지 않는 규칙. 빌드를 막는 검사다.
    // ── 창 옵션: 클래스의 [Window] (10-12) ─────────────────

    [Window(WindowPreset.ModalPopup, CloseOnOutside = false)]
    private sealed class PresetWithOneAxisChanged { }

    [Window(Band = UISortBand.System, Modal = true)]
    private sealed class NoPreset { }

    [Window]
    private sealed class NoBand { }

    private sealed class NoAttribute { }

    private sealed class Inherits : PresetBase { }

    [Window(WindowPreset.Tab)]
    private class PresetBase { }

    [Test]
    public void WindowAttribute_IsAPreset_WithNamedAxesChangedOnTop()
    {
        Assert.IsTrue(WindowOptions.TryRead(typeof(PresetWithOneAxisChanged), out WindowOptions changed));
        Assert.AreEqual(UISortBand.Popup, changed.Band);
        Assert.IsTrue(changed.Modal);
        Assert.IsTrue(changed.CloseOnBack);
        Assert.IsFalse(changed.CloseOnOutside, "이름 붙인 인자가 프리셋을 고친다");

        Assert.IsTrue(WindowOptions.TryRead(typeof(NoPreset), out WindowOptions bare));
        Assert.AreEqual(UISortBand.System, bare.Band);
        Assert.IsTrue(bare.Modal);
        Assert.AreEqual(WindowStackMode.Overlay, bare.Stack);
        Assert.IsFalse(bare.CloseOnBack || bare.CloseOnOutside, "적지 않은 축은 기본값");
        Assert.AreEqual(WindowRegion.SafeArea, bare.Region);

        Assert.IsTrue(WindowOptions.TryRead(typeof(PresetBase), out WindowOptions tab));
        Assert.AreEqual(WindowStackMode.Exclusive, tab.Stack);
        Assert.AreEqual(WindowRegion.TabContent, tab.Region);
    }

    [Test]
    public void WindowOptions_MissingOrWithoutAWindowBand_AreErrors()
    {
        var errors = new List<string>();
        Assert.IsFalse(WindowOptions.TryRead(typeof(NoAttribute), out _));
        WindowOptions.CollectErrors(typeof(NoAttribute), errors);
        Assert.AreEqual(1, errors.Count);
        StringAssert.Contains("[Window]가 없습니다", errors[0]);

        Assert.IsFalse(WindowOptions.TryRead(typeof(NoBand), out _), "구분을 정하지 않으면 Fx(0)라 창의 구분이 아니다");
        WindowOptions.CollectErrors(typeof(NoBand), errors);
        Assert.AreEqual(2, errors.Count);
        StringAssert.Contains("창의 구분이 아닙니다", errors[1]);

        Assert.IsFalse(WindowOptions.TryRead(typeof(Inherits), out _), "상속되지 않는다: 창마다 자기 것을 적는다");

        errors.Clear();
        WindowOptions.CollectErrors(typeof(PresetWithOneAxisChanged), errors);
        CollectionAssert.IsEmpty(errors);
    }

    // 게임의 창 전부가 옵션을 적었고, 지금 창들의 성격이 그대로다(가상 프로퍼티에서 속성으로 옮기며 바뀌지 않았다).
    [Test]
    public void EveryGameWindow_DeclaresItsOptions()
    {
        var errors = new List<string>();
        int count = 0;
        foreach (Type type in UIRoot.WindowTypes())
        {
            count++;
            WindowOptions.CollectErrors(type, errors);
        }
        Assert.Greater(count, 5);
        CollectionAssert.IsEmpty(errors, string.Join("\n", errors));

        foreach (Type tabType in new[] { typeof(CharacterTabWindow), typeof(SkillTabWindow), typeof(ShopTabWindow), typeof(EquipmentTabWindow) })
        {
            Assert.IsTrue(WindowOptions.TryRead(tabType, out WindowOptions tab));
            Assert.AreEqual(UISortBand.Window, tab.Band, tabType.Name);
            Assert.AreEqual(WindowStackMode.Exclusive, tab.Stack, tabType.Name);
            Assert.IsFalse(tab.Modal, tabType.Name);
            Assert.IsTrue(tab.CloseOnBack, tabType.Name);
            Assert.AreEqual(WindowRegion.TabContent, tab.Region, tabType.Name);
        }
        foreach (Type popupType in new[] { typeof(SkillManageWindow), typeof(GachaResultWindow), typeof(ConfirmDialogWindow) })
        {
            Assert.IsTrue(WindowOptions.TryRead(popupType, out WindowOptions popup));
            Assert.AreEqual(UISortBand.Popup, popup.Band, popupType.Name);
            Assert.AreEqual(WindowStackMode.Overlay, popup.Stack, popupType.Name);
            Assert.IsTrue(popup.Modal && popup.CloseOnOutside && popup.CloseOnBack, popupType.Name);
            Assert.AreEqual(WindowRegion.SafeArea, popup.Region, popupType.Name);
        }
        Assert.IsTrue(WindowOptions.TryRead(typeof(SaveErrorWindow), out WindowOptions error));
        Assert.AreEqual(UISortBand.System, error.Band);
        Assert.IsTrue(error.Modal);
        Assert.IsFalse(error.CloseOnOutside || error.CloseOnBack, "치명 안내는 바깥 터치·뒤로가기로 닫히지 않는다");
    }

    // 옵션이 없는 창을 Bind하면 그 자리에서 알린다(창 목록 검사가 먼저 막지만, 시험이 자기 창을 Bind할 때도 드러나게).
    [Test]
    public void Bind_WithoutOptions_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => windows.Bind<TestNoOptionsWindow, TestNoOptionsArgs>((_, __, ___) => new FakePresenter()));
    }

    [Test]
    public void Registry_RejectsBadTransitions_AndTransitionsOnTabs()
    {
        AddTransition<TestTabAWindow>(openSeconds: 0.1f, closeSeconds: 0.1f);
        AddTransition<TestPopupAWindow>(openSeconds: -1f, closeSeconds: float.PositiveInfinity, hiddenScale: 0f, hiddenAlpha: 2f);
        AddTransition<TestPopupBWindow>(openSeconds: 0f, closeSeconds: 0.1f);
        var registry = ScriptableObject.CreateInstance<WindowRegistry>();
        try
        {
            var serialized = new UnityEditor.SerializedObject(registry);
            UnityEditor.SerializedProperty list = serialized.FindProperty("prefabs");
            Type[] types = { typeof(TestTabAWindow), typeof(TestPopupAWindow), typeof(TestPopupBWindow) };
            list.arraySize = types.Length;
            for (int i = 0; i < types.Length; i++)
            {
                Type type = types[i];
                list.GetArrayElementAtIndex(i).objectReferenceValue = prefabObjects.Find(p => p.name == type.Name).GetComponent(type);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var errors = new List<string>();
            registry.CollectErrors(types, errors);

            Assert.AreEqual(5, errors.Count, string.Join("\n", errors));
            Assert.AreEqual(1, errors.FindAll(e => e.Contains("TestTabAWindow") && e.Contains("탭(Exclusive)")).Count);
            Assert.AreEqual(4, errors.FindAll(e => e.Contains("TestPopupAWindow")).Count, "여는 시간, 닫는 시간, 크기, 투명도");
            Assert.IsFalse(errors.Exists(e => e.Contains("TestPopupBWindow")), "0초는 '즉시'라 맞는 값이다");
        }
        finally
        {
            Object.DestroyImmediate(registry);
        }
    }
}
