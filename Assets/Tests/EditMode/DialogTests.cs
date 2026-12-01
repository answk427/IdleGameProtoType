using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

// 확인창과 뒤로가기(docs/UI_DESIGN.md 6-3, 6-4, 10-6). 진짜 WindowManager + 가짜 로더.
// - DialogService: 창의 결과 다섯 가지 → "확인했는가" 하나. 확인만 true. 겹치면 줄을 선다(10-12), 묻는 쪽이 취소하면 거둔다.
// - ConfirmDialogPresenter: 확인 = true, 취소 = false로 닫는다.
// - BackNavigator: 입력 차단 중 무시 → 맨 위 창 → 창이 없으면 종료 확인창. 확인창이 떠 있으면 뒤로가기가 그것을 닫는다.
[TestFixture]
public class DialogTests
{
    private sealed class FakePresenter : IWindowPresenter
    {
        public void Tick() { }
        public void Dispose() { }
    }

    private sealed class FakeConfirmView : IConfirmDialogView
    {
        public string Title, Message, Confirm, Cancel;

        public event Action ConfirmTapped;
        public event Action CancelTapped;

        public void SetContent(string title, string message, string confirmLabel, string cancelLabel)
        {
            Title = title;
            Message = message;
            Confirm = confirmLabel;
            Cancel = cancelLabel;
        }

        public void TapConfirm() => ConfirmTapped?.Invoke();
        public void TapCancel() => CancelTapped?.Invoke();
        public bool HasListeners => ConfirmTapped != null || CancelTapped != null;
    }

    private sealed class FakeContext : IWindowContext<bool>
    {
        public readonly List<bool> Results = new List<bool>();
        public void Close(bool result) => Results.Add(result);
    }

    private const string ConfirmPrefabPath = "Assets/UI/Prefabs/Panels/ConfirmDialogWindow.prefab";

    private GameObject root;
    private readonly List<GameObject> prefabObjects = new List<GameObject>();
    private FakeWindowLoader loader;
    private WindowManager windows;
    private DialogService dialogs;
    private BackNavigator navigator;

    // 열린 확인창의 결과 통로(가짜 Presenter가 받는다). 열릴 때마다 바뀐다.
    private IWindowContext<bool> confirm;
    private ConfirmArgs lastArgs;
    private int confirmsOpened;
    private int quits;
    private bool blocked;

    [SetUp]
    public void SetUp()
    {
        root = new GameObject("UIRootForTest", typeof(RectTransform));
        root.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;

        loader = new FakeWindowLoader();
        // 확인창은 진짜 프리팹이다: View는 직렬화 참조가 있다고 믿고 쓴다(화면 참조 검사가 빈 칸을 막는다, UI_DESIGN 10-12).
        var confirmPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<ConfirmDialogWindow>(ConfirmPrefabPath);
        Assert.IsNotNull(confirmPrefab, ConfirmPrefabPath);
        loader.Add(confirmPrefab);
        AddPrefab<TestPopupAWindow>();
        AddPrefab<TestSystemWindow>();

        windows = new WindowManager(root.transform, loader, new InputBlocker(root.transform, TestUISettings.SpinnerDelaySeconds), TestUISettings.Create(), TestText.Empty);
        windows.Bind<ConfirmDialogWindow, ConfirmArgs, bool>((_, args, context) =>
        {
            confirm = context;
            lastArgs = args;
            confirmsOpened++;
            return new FakePresenter();
        });
        windows.Bind<TestPopupAWindow, TestPopupAArgs>((_, __, ___) => new FakePresenter());
        windows.Bind<TestSystemWindow, TestSystemArgs>((_, __, ___) => new FakePresenter());

        dialogs = new DialogService(windows);
        confirm = null;
        lastArgs = null;
        confirmsOpened = 0;
        quits = 0;
        blocked = false;
        navigator = new BackNavigator(() => blocked, windows.Back, dialogs, () => quits++, TestText.Real);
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
        prefab.SetActive(false);
        loader.Add(prefab.AddComponent<TWindow>());
        prefabObjects.Add(prefab);
    }

    private static bool IsDone(Awaitable<bool> answer) => answer.GetAwaiter().IsCompleted;

    private static bool AnswerOf(Awaitable<bool> answer)
    {
        var awaiter = answer.GetAwaiter();
        Assert.IsTrue(awaiter.IsCompleted, "확인창이 아직 닫히지 않았습니다.");
        return awaiter.GetResult();
    }

    // ── DialogService ──

    [Test]
    public void Confirm_TrueOnlyWhenConfirmed()
    {
        Awaitable<bool> yes = dialogs.Confirm(new ConfirmArgs("t", "m"));
        Assert.IsFalse(IsDone(yes), "닫히기 전에는 답이 없다");
        confirm.Close(true);
        Assert.IsTrue(AnswerOf(yes));

        Awaitable<bool> no = dialogs.Confirm(new ConfirmArgs("t", "m"));
        confirm.Close(false);
        Assert.IsFalse(AnswerOf(no));

        Awaitable<bool> back = dialogs.Confirm(new ConfirmArgs("t", "m"));
        Assert.IsTrue(windows.Back());
        Assert.IsFalse(AnswerOf(back), "뒤로가기(Dismissed)는 아니오");
    }

    // 확인창은 줄을 선다(docs/UI_DESIGN.md 10-12): 떠 있는 것이 닫힌 뒤에 다음 것이 뜬다.
    // 예전에는 나중 것이 false + 경고로 사라졌다(질문이 떠 있을 때 온 안내를 사용자가 보지 못했다).
    [Test]
    public void Confirm_WhileAnotherIsOpen_Waits_ThenShows_InOrder()
    {
        Awaitable<bool> first = dialogs.Confirm(new ConfirmArgs("1", "m"));
        Awaitable<bool> second = dialogs.Confirm(ConfirmArgs.Notice("2", "m"));
        Awaitable<bool> third = dialogs.Confirm(new ConfirmArgs("3", "m"));

        Assert.AreEqual(1, confirmsOpened, "한 번에 하나만 뜬다");
        Assert.AreEqual("1", lastArgs.Title);
        Assert.AreEqual(2, dialogs.WaitingCount);
        Assert.IsFalse(IsDone(first));
        Assert.IsFalse(IsDone(second));

        confirm.Close(true);
        Assert.IsTrue(AnswerOf(first));
        Assert.AreEqual(2, confirmsOpened, "앞의 것이 닫히자 다음 것이 떴다");
        Assert.AreEqual("2", lastArgs.Title);
        Assert.IsFalse(lastArgs.ShowCancel, "안내는 안내 모양 그대로");
        Assert.IsFalse(IsDone(second));

        Assert.IsTrue(windows.Back()); // 뒤로가기로 닫혀도(아니오) 다음 것이 뜬다
        Assert.IsFalse(AnswerOf(second));
        Assert.AreEqual("3", lastArgs.Title);
        confirm.Close(true);
        Assert.IsTrue(AnswerOf(third));
        Assert.AreEqual(3, confirmsOpened);
        Assert.AreEqual(0, dialogs.WaitingCount);
    }

    // 답을 받은 쪽이 그 자리에서 또 물으면 먼저 와서 기다리던 것 뒤에 선다(온 순서).
    [Test]
    public void Confirm_AskedFromAnAnswer_GoesBehindThoseAlreadyWaiting()
    {
        AskThen("1", () => AskThen("1b", null));
        AskThen("2", null);
        Assert.AreEqual("1", lastArgs.Title);

        confirm.Close(true);
        Assert.AreEqual("2", lastArgs.Title, "먼저 기다리던 것이 먼저 뜬다");
        Assert.AreEqual(1, dialogs.WaitingCount, "답을 받고 물은 것은 줄 끝에 섰다");

        confirm.Close(true);
        Assert.AreEqual("1b", lastArgs.Title);
        confirm.Close(true);
        Assert.AreEqual(3, confirmsOpened);
    }

    private async void AskThen(string title, Action then)
    {
        await dialogs.Confirm(new ConfirmArgs(title, "m"));
        then?.Invoke();
    }

    // 묻는 쪽이 사라지면 질문도 사라진다: 줄에 서 있던 것은 뜨지 않고, 떠 있던 것은 닫힌다. 어느 쪽이든 아니오.
    [Test]
    public void Confirm_Cancelled_WhileWaiting_NeverShows_AndWhileShowing_Closes()
    {
        using (var showingOwner = new CancellationTokenSource())
        using (var waitingOwner = new CancellationTokenSource())
        {
            Awaitable<bool> first = dialogs.Confirm(new ConfirmArgs("1", "m"), showingOwner.Token);
            Awaitable<bool> second = dialogs.Confirm(new ConfirmArgs("2", "m"), waitingOwner.Token);
            Awaitable<bool> third = dialogs.Confirm(new ConfirmArgs("3", "m"));

            waitingOwner.Cancel();
            Assert.IsFalse(AnswerOf(second), "줄에 서 있던 질문은 아니오로 끝난다");
            Assert.AreEqual(1, confirmsOpened);
            Assert.AreEqual(1, dialogs.WaitingCount);

            showingOwner.Cancel();
            Assert.IsFalse(AnswerOf(first), "떠 있던 질문은 닫힌다");
            Assert.AreEqual(2, confirmsOpened, "다음 것이 뜬다(취소된 2는 뜨지 않는다)");
            Assert.AreEqual("3", lastArgs.Title);

            confirm.Close(true);
            Assert.IsTrue(AnswerOf(third));
        }
    }

    [Test]
    public void Confirm_WithAnAlreadyCancelledToken_IsNo_WithoutShowing()
    {
        using (var gone = new CancellationTokenSource())
        {
            gone.Cancel();
            Assert.IsFalse(AnswerOf(dialogs.Confirm(new ConfirmArgs("t", "m"), gone.Token)));
            Assert.AreEqual(0, confirmsOpened);
            Assert.IsFalse(windows.Back(), "창이 뜨지 않았다");
        }
    }

    // 창 시스템이 끝나면(UIRoot 파괴) 떠 있던 것과 줄에 선 것 모두 아니오로 끝난다.
    [Test]
    public void Confirm_WhenTheWindowSystemEnds_EveryoneGetsNo()
    {
        Awaitable<bool> first = dialogs.Confirm(new ConfirmArgs("1", "m"));
        Awaitable<bool> second = dialogs.Confirm(new ConfirmArgs("2", "m"));
        Awaitable<bool> third = dialogs.Confirm(ConfirmArgs.Notice("3", "m"));

        windows.Dispose();

        Assert.IsFalse(AnswerOf(first));
        Assert.IsFalse(AnswerOf(second));
        Assert.IsFalse(AnswerOf(third));
        Assert.AreEqual(0, dialogs.WaitingCount);
        Assert.AreEqual(1, confirmsOpened, "끝난 뒤에는 뜨지 않는다");
    }

    // 서비스는 하나씩만 연다. 서비스를 거치지 않고 연 확인창이 떠 있으면(같은 창은 하나) 경고하고 아니오다.
    [Test]
    public void Confirm_WhenTheWindowWasOpenedOutsideTheService_IsNo_WithWarning()
    {
        windows.Open(new ConfirmArgs("밖에서 연 창", "m"));

        LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("이미 떠 있어"));
        Assert.IsFalse(AnswerOf(dialogs.Confirm(new ConfirmArgs("t", "m"))));
        Assert.AreEqual("밖에서 연 창", lastArgs.Title, "떠 있던 창은 그대로");
    }

    [Test]
    public void ToAnswer_MapsEveryStatus()
    {
        foreach (WindowStatus status in Enum.GetValues(typeof(WindowStatus)))
        {
            if (status == WindowStatus.AlreadyOpen) LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("이미 떠 있어"));

            bool expected = status == WindowStatus.Closed;
            Assert.AreEqual(expected, DialogService.ToAnswer(new WindowResult<bool>(status, true)), status.ToString());
        }

        Assert.IsFalse(DialogService.ToAnswer(new WindowResult<bool>(WindowStatus.Closed, false)));
    }

    [Test]
    public void Confirm_AfterWindowsDisposed_IsNo()
    {
        windows.Dispose();
        Assert.IsFalse(AnswerOf(dialogs.Confirm(new ConfirmArgs("t", "m"))));
    }

    // ── ConfirmDialogPresenter ──

    [Test]
    public void Presenter_ShowsTexts_DefaultsLabels_AndClosesWithAnswer()
    {
        var view = new FakeConfirmView();
        var context = new FakeContext();
        var presenter = new ConfirmDialogPresenter(view, new ConfirmArgs("제목", "본문"), context, TestText.Real);

        Assert.AreEqual("제목", view.Title);
        Assert.AreEqual("본문", view.Message);
        Assert.AreEqual("확인", view.Confirm, "버튼 글을 비우면 공용 글(common.confirm)");
        Assert.AreEqual("취소", view.Cancel);

        view.TapCancel();
        view.TapConfirm();
        CollectionAssert.AreEqual(new[] { false, true }, context.Results);

        presenter.Dispose();
        Assert.IsFalse(view.HasListeners);
    }

    [Test]
    public void Presenter_UsesGivenLabels()
    {
        var view = new FakeConfirmView();
        new ConfirmDialogPresenter(view, new ConfirmArgs("t", "m", "종료", "계속"), new FakeContext(), TestText.Real).Dispose();

        Assert.AreEqual("종료", view.Confirm);
        Assert.AreEqual("계속", view.Cancel);
    }

    // 안내(ConfirmArgs.Notice, 8-18 진행도 되돌림): 취소 버튼 없이(취소 글 null) 확인 하나. 확인은 true로 닫는다.
    [Test]
    public void Presenter_Notice_HasNoCancel()
    {
        Assert.IsTrue(new ConfirmArgs("t", "m").ShowCancel, "보통의 확인창은 취소가 있다");

        var view = new FakeConfirmView();
        var context = new FakeContext();
        new ConfirmDialogPresenter(view, ConfirmArgs.Notice("제목", "본문"), context, TestText.Real);

        Assert.AreEqual("제목", view.Title);
        Assert.AreEqual("확인", view.Confirm);
        Assert.IsNull(view.Cancel, "취소 버튼 없음");

        view.TapConfirm();
        CollectionAssert.AreEqual(new[] { true }, context.Results);
    }

    // 실제 프리팹: 안내는 취소 버튼을 끄고 확인 버튼을 두 버튼 자리의 가운데로 옮긴다(크기는 그대로). 다시 묻는 창이 되면 프리팹 자리로.
    [Test]
    public void Window_Notice_HidesCancel_AndCentersConfirm_ThenRestores()
    {
        var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<ConfirmDialogWindow>("Assets/UI/Prefabs/Panels/ConfirmDialogWindow.prefab");
        Assert.IsNotNull(prefab, "확인창 프리팹");
        ConfirmDialogWindow window = Object.Instantiate(prefab);
        try
        {
            typeof(UIWindow).GetMethod("NotifyInitialized", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(window, new object[] { null });
            var buttons = window.GetComponentsInChildren<UIButton>(true);
            RectTransform confirm = null, cancel = null;
            foreach (UIButton b in buttons)
            {
                if (b.name == "ConfirmButton") confirm = (RectTransform)b.transform;
                if (b.name == "CancelButton") cancel = (RectTransform)b.transform;
            }
            Assert.IsNotNull(confirm);
            Assert.IsNotNull(cancel);
            Vector2 pairedMin = confirm.anchorMin, pairedMax = confirm.anchorMax;
            float left = Mathf.Min(cancel.anchorMin.x, pairedMin.x), right = Mathf.Max(cancel.anchorMax.x, pairedMax.x);

            window.SetContent("t", "m", "확인", null);
            Assert.IsFalse(cancel.gameObject.activeSelf, "취소 버튼을 끈다");
            Assert.AreEqual((left + right) / 2f, (confirm.anchorMin.x + confirm.anchorMax.x) / 2f, 1e-6f, "두 버튼 바깥 끝 사이의 가운데");
            Assert.AreEqual(pairedMax.x - pairedMin.x, confirm.anchorMax.x - confirm.anchorMin.x, 1e-6f, "크기는 그대로");
            Assert.AreEqual(pairedMin.y, confirm.anchorMin.y);
            Assert.AreEqual(pairedMax.y, confirm.anchorMax.y);

            window.SetContent("t", "m", "확인", "취소");
            Assert.IsTrue(cancel.gameObject.activeSelf);
            Assert.AreEqual(pairedMin, confirm.anchorMin, "다시 두 버튼이면 프리팹 자리");
            Assert.AreEqual(pairedMax, confirm.anchorMax);
        }
        finally
        {
            Object.DestroyImmediate(window.gameObject);
        }
    }

    // ── BackNavigator ──

    [Test]
    public void EmptyStack_Back_AsksToQuit_AndQuitsOnlyWhenConfirmed()
    {
        navigator.HandleBack();
        Assert.AreEqual(1, confirmsOpened, "창이 없으면 종료 확인창");
        Assert.AreEqual("게임 종료", lastArgs.Title);
        Assert.AreEqual("게임을 종료할까요?", lastArgs.Message);
        Assert.AreEqual("종료", lastArgs.ConfirmLabel);
        Assert.AreEqual("취소", lastArgs.CancelLabel);

        confirm.Close(false);
        Assert.AreEqual(0, quits, "취소하면 종료하지 않는다");

        navigator.HandleBack();
        confirm.Close(true);
        Assert.AreEqual(1, quits);
    }

    [Test]
    public void Back_WhileQuitConfirmIsOpen_ClosesIt_WithoutQuitting()
    {
        navigator.HandleBack();
        navigator.HandleBack();

        Assert.AreEqual(1, confirmsOpened, "두 번째 뒤로가기는 확인창을 닫는다(새로 열지 않는다)");
        Assert.AreEqual(0, quits);
        Assert.IsFalse(windows.Back(), "확인창이 닫혀 스택이 비었다");

        navigator.HandleBack();
        Assert.AreEqual(2, confirmsOpened, "다시 누르면 다시 묻는다");
    }

    // 로드가 늦어도(Addressables) 연타로 확인창이 둘 뜨지 않는다: 여는 중인 창이 뒤로가기를 먹는다.
    [Test]
    public void BackSpam_WhileQuitConfirmIsLoading_OpensOne()
    {
        loader.Defer<ConfirmDialogWindow>();
        navigator.HandleBack();
        navigator.HandleBack();
        navigator.HandleBack();

        loader.Finish<ConfirmDialogWindow>();
        Assert.AreEqual(1, confirmsOpened);
        confirm.Close(true);
        Assert.AreEqual(1, quits);
    }

    [Test]
    public void Back_WithAWindowOpen_ClosesTheWindow_NotAskingToQuit()
    {
        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());

        navigator.HandleBack();

        Assert.IsTrue(popup.Closed.GetAwaiter().IsCompleted);
        Assert.AreEqual(0, confirmsOpened);
    }

    // 세이브 오류 창처럼 뒤로가기로 닫히지 않는 System 창이 있으면 그 창이 먹는다. 종료 확인창이 그 위로 뜨지 않는다.
    [Test]
    public void Back_UnderNonClosableSystemWindow_IsEaten()
    {
        windows.Open<TestSystemWindow>(new TestSystemArgs());

        navigator.HandleBack();
        navigator.HandleBack();

        Assert.AreEqual(0, confirmsOpened);
        Assert.AreEqual(0, quits);
    }

    [Test]
    public void Back_WhileInputBlocked_DoesNothing()
    {
        blocked = true;
        navigator.HandleBack();
        Assert.AreEqual(0, confirmsOpened);

        WindowHandle popup = windows.Open<TestPopupAWindow>(new TestPopupAArgs());
        navigator.HandleBack();
        Assert.IsFalse(popup.Closed.GetAwaiter().IsCompleted, "차단 중에는 창도 닫지 않는다");
    }
}
