using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// 시작 오류 창(세이브 오류 창, docs/UI_DESIGN.md 10-4, 10-8, docs/SERVER_DESIGN.md 8-20): 경우별 제목·문구와 버튼, 고른 것을 결과로 한 번만
// 돌려줌, 뒤로가기는 먹기만 함, 닫히지 않는 창 옵션, 프리팹의 고정 버튼 자리. 세이브는 서버에만 있어 기기에서 고칠 것(백업, 새로 시작)이 없다.
[TestFixture]
public class SaveErrorPresenterTests
{
    private const string PrefabPath = "Assets/UI/Prefabs/Panels/SaveErrorWindow.prefab";
    private const int Right = SaveErrorPresenter.RightSlot;

    private sealed class FakeView : ISaveErrorView
    {
        public string Title, Body, Reason;
        public readonly string[] Labels = new string[SaveErrorPresenter.ButtonSlots];
        public event Action<int> ButtonTapped;
        public event Action BackPressed;

        public void SetMessage(string title, string body, string reason)
        {
            Title = title;
            Body = body;
            Reason = reason;
        }

        public void SetButton(int slot, string label) => Labels[slot] = label;

        public void Tap(int slot) => ButtonTapped?.Invoke(slot);
        public void Back() => BackPressed?.Invoke();
        public int SlotOf(string label) => Array.IndexOf(Labels, label);
    }

    private sealed class FakeWindow : IWindowContext<SaveRecovery>
    {
        public readonly List<SaveRecovery> Closed = new List<SaveRecovery>();
        public void Close(SaveRecovery result) => Closed.Add(result);
    }

    private FakeView view;
    private FakeWindow window;
    private int quitCalls;

    [SetUp]
    public void SetUp()
    {
        view = new FakeView();
        window = new FakeWindow();
        quitCalls = 0;
    }

    private SaveErrorPresenter Bind(SaveErrorArgs args) => new SaveErrorPresenter(view, args, window, () => quitCalls++, TestText.Real);

    private static SaveErrorArgs Failed(SaveProblem problem, string detail, params SaveRecovery[] recoveries) =>
        SaveErrorArgs.LoadFailed(problem, detail, recoveries);

    private void AssertLabels(params string[] expected) => CollectionAssert.AreEqual(expected, view.Labels);

    // ── 경우별 문구와 버튼 ─────────────────────────────────────

    [TestCase(SaveProblem.ServerOffline, "서버에 연결하지 못해 게임을 시작하지 않았습니다.", "연결 실패")]
    [TestCase(SaveProblem.ServerTimeout, "서버에 연결하지 못해 게임을 시작하지 않았습니다.", "서버 응답 없음")]
    [TestCase(SaveProblem.ServerUnavailable, "서버 점검 중이라 게임을 시작하지 않았습니다.", "서버 점검 중")]
    public void TheServerCannotBeReached_OffersRetryQuit_UnderTheServerTitle(SaveProblem problem, string what, string reason)
    {
        Bind(Failed(problem, null, SaveRecovery.Retry));

        Assert.AreEqual("서버에 연결할 수 없습니다", view.Title);
        Assert.AreEqual(what + " 다시 시도해 보세요. 저장된 진행도는 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual(reason, view.Reason);
        AssertLabels(null, "다시 시도", "게임 종료");
    }

    [Test]
    public void Corrupt_OffersRetryQuit_AndShowsTheCheckersMessage()
    {
        Bind(Failed(SaveProblem.Corrupt, "stats.level: 없거나 1 이상의 정수가 아님", SaveRecovery.Retry));

        Assert.AreEqual("진행도를 불러오지 못했습니다", view.Title);
        Assert.AreEqual("서버에 저장된 진행도를 읽을 수 없어 게임을 시작하지 않았습니다. 다시 시도해 보세요. 저장된 진행도는 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual("저장된 진행도가 손상되었습니다: stats.level: 없거나 1 이상의 정수가 아님", view.Reason);
        AssertLabels(null, "다시 시도", "게임 종료");
    }

    [Test]
    public void TooNew_OnlyQuit_AsksToUpdate()
    {
        const string detail = "더 새로운 형식입니다 (세이브 형식 3, 이 게임 2)";
        Bind(Failed(SaveProblem.TooNew, detail));

        Assert.AreEqual("더 새로운 버전의 게임에서 저장된 진행도라 게임을 시작하지 않았습니다. 앱을 업데이트한 뒤 다시 실행해 주세요. 저장된 진행도는 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual(detail, view.Reason);
        AssertLabels(null, null, "게임 종료");
    }

    [Test]
    public void ReadFailed_OnTheOldSaveFile_OffersRetry_ReasonIsTheTypeName()
    {
        Bind(Failed(SaveProblem.ReadFailed, "IOException", SaveRecovery.Retry));

        Assert.AreEqual("기기에 남은 옛 세이브 파일을 읽는 중 오류가 나서 게임을 시작하지 않았습니다. 다시 시도해 보세요. 저장된 진행도는 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual("읽기 오류 (IOException)", view.Reason);
        AssertLabels(null, "다시 시도", "게임 종료");
    }

    [Test]
    public void StageMissing_OnlyQuit_ReasonNamesStage()
    {
        Bind(SaveErrorArgs.StageMissing(999));

        Assert.AreEqual("진행도를 불러오지 못했습니다", view.Title);
        StringAssert.Contains("앱을 업데이트한 뒤 다시 실행해 주세요", view.Body);
        StringAssert.EndsWith("저장된 진행도는 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual("저장된 스테이지가 게임 데이터에 없음 (스테이지 999)", view.Reason);
        AssertLabels(null, null, "게임 종료");
    }

    // ── 실행 중(8-21) ──

    [TestCase(SaveProblem.ServerOffline, "서버 연결이 끊겨 게임을 멈췄습니다.")]
    [TestCase(SaveProblem.ServerTimeout, "서버 연결이 끊겨 게임을 멈췄습니다.")]
    [TestCase(SaveProblem.ServerUnavailable, "서버 점검 중이라 게임을 멈췄습니다.")]
    public void WhileRunning_TheServerCannotBeReached_SaysTheGameIsPaused_AndSavingResumes(SaveProblem problem, string what)
    {
        Bind(SaveErrorArgs.Running(problem, null, new[] { SaveRecovery.Retry }));

        Assert.AreEqual("서버에 연결할 수 없습니다", view.Title);
        Assert.AreEqual(what + " 다시 시도해 보세요. 다시 연결되면 이어서 저장합니다.", view.Body);
        AssertLabels(null, "다시 시도", "게임 종료");
    }

    [Test]
    public void SyncStopped_OffersReconnect_AndSaysWhatIsLost()
    {
        Bind(SaveErrorArgs.Running(SaveProblem.SyncStopped, "서버의 세이브를 읽지 못했습니다", new[] { SaveRecovery.Reconnect }));

        Assert.AreEqual("진행도를 맞추지 못했습니다", view.Title);
        Assert.AreEqual("서버와 진행도를 맞추지 못해 게임을 멈췄습니다. 다시 접속하면 서버에 저장된 진행도로 다시 시작합니다. " +
                        "서버에 저장되지 않은 이 기기의 진행도는 사라집니다.", view.Body);
        Assert.AreEqual("올리기 멈춤: 서버의 세이브를 읽지 못했습니다", view.Reason);
        AssertLabels(null, "다시 접속", "게임 종료");

        view.Tap(view.SlotOf("다시 접속"));
        view.Tap(view.SlotOf("다시 접속"));
        CollectionAssert.AreEqual(new[] { SaveRecovery.Reconnect }, window.Closed, "한 번만");
    }

    [Test]
    public void Args_KeepThePhase_AndRefuseProblemsOfTheOtherPhase()
    {
        Assert.AreEqual(SaveErrorPhase.Start, Failed(SaveProblem.ServerOffline, null, SaveRecovery.Retry).Phase);
        Assert.AreEqual(SaveErrorPhase.Running, SaveErrorArgs.Running(SaveProblem.ServerOffline, null, new[] { SaveRecovery.Retry }).Phase);
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.SyncStopped, null), "올리기 멈춤은 실행 중에만");
        foreach (SaveProblem startOnly in new[] { SaveProblem.Corrupt, SaveProblem.TooNew, SaveProblem.ReadFailed, SaveProblem.StageMissing })
            Assert.Throws<ArgumentException>(() => SaveErrorArgs.Running(startOnly, null, new SaveRecovery[0]), startOnly.ToString());
    }

    // 모든 이유가 제목·본문·이유 줄을 화면 글로 만든다(키가 그대로 보이지 않는다).
    [Test]
    public void EveryProblem_HasTextForEveryLine()
    {
        foreach (SaveProblem problem in Enum.GetValues(typeof(SaveProblem)))
        {
            SaveErrorArgs args = problem == SaveProblem.StageMissing ? SaveErrorArgs.StageMissing(3)
                : problem == SaveProblem.SyncStopped ? SaveErrorArgs.Running(problem, null, new[] { SaveRecovery.Reconnect })
                : Failed(problem, null, SaveRecovery.Retry);
            SetUp();
            Bind(args);
            foreach (string line in new[] { view.Title, view.Body, view.Reason })
            {
                Assert.IsFalse(string.IsNullOrEmpty(line), problem.ToString());
                StringAssert.DoesNotContain("save_error.", line, $"{problem}: 키가 보인다");
            }
        }
    }

    // ── 고르기 ──────────────────────────────────────────────

    [Test]
    public void ChoosingRetry_ClosesWithIt_Once()
    {
        Bind(Failed(SaveProblem.ServerOffline, null, SaveRecovery.Retry));
        int slot = view.SlotOf("다시 시도");

        view.Tap(slot);
        view.Tap(slot);
        view.Tap(Right);

        CollectionAssert.AreEqual(new[] { SaveRecovery.Retry }, window.Closed);
        Assert.AreEqual(0, quitCalls, "고른 뒤에는 더 받지 않는다");
    }

    [Test]
    public void BackKey_DoesNothing()
    {
        Bind(Failed(SaveProblem.ServerOffline, null, SaveRecovery.Retry));
        string[] choices = (string[])view.Labels.Clone();

        view.Back();

        CollectionAssert.AreEqual(choices, view.Labels);
        CollectionAssert.IsEmpty(window.Closed);
        Assert.AreEqual(0, quitCalls);
    }

    [Test]
    public void Quit_CallsQuitOnce_AndNothingElseAfterwards()
    {
        Bind(Failed(SaveProblem.ServerOffline, null, SaveRecovery.Retry));

        view.Tap(Right);
        view.Tap(Right);
        view.Tap(view.SlotOf("다시 시도"));

        Assert.AreEqual(1, quitCalls);
        CollectionAssert.IsEmpty(window.Closed);
    }

    [Test]
    public void HiddenOrOutOfRangeSlots_DoNothing()
    {
        Bind(SaveErrorArgs.StageMissing(5));

        view.Tap(0);
        view.Tap(1);
        view.Tap(-1);
        view.Tap(SaveErrorPresenter.ButtonSlots);

        CollectionAssert.IsEmpty(window.Closed);
        Assert.AreEqual(0, quitCalls);
    }

    [Test]
    public void Dispose_StopsListening()
    {
        Bind(Failed(SaveProblem.ServerOffline, null, SaveRecovery.Retry)).Dispose();

        view.Tap(1);
        view.Tap(Right);

        CollectionAssert.IsEmpty(window.Closed);
        Assert.AreEqual(0, quitCalls);
    }

    // ── 인자 ──────────────────────────────────────────────

    [Test]
    public void Args_RejectWhatTheWindowCannotShow()
    {
        Assert.Throws<ArgumentNullException>(() => SaveErrorArgs.LoadFailed(SaveProblem.Corrupt, null, null));
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.StageMissing, null), "스테이지 없음은 번호로 만든다");
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.Corrupt, null, SaveRecovery.Retry, SaveRecovery.Retry));
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.Corrupt, null, (SaveRecovery)99));
    }

    [Test]
    public void Args_CopyTheRecoveries()
    {
        var recoveries = new[] { SaveRecovery.Retry };
        SaveErrorArgs args = SaveErrorArgs.LoadFailed(SaveProblem.Corrupt, null, recoveries);

        recoveries[0] = (SaveRecovery)99;

        CollectionAssert.AreEqual(new[] { SaveRecovery.Retry }, args.Recoveries);
    }

    // ── 창과 프리팹 ─────────────────────────────────────────

    [Test]
    public void Window_IsSystemModal_ClosedNeitherByBackNorOutside_AndEatsBack()
    {
        var host = new GameObject("SaveErrorWindowForTest");
        try
        {
            var saveErrorWindow = host.AddComponent<SaveErrorWindow>();
            WindowOptions options = saveErrorWindow.Options;

            Assert.AreEqual(UISortBand.System, options.Band);
            Assert.IsTrue(options.Modal, "모달 딤이 밑의 HUD·탭바 터치를 막는다");
            Assert.IsFalse(options.CloseOnOutside);
            Assert.IsFalse(options.CloseOnBack);

            int backs = 0;
            saveErrorWindow.BackPressed += () => backs++;
            Assert.IsTrue(saveErrorWindow.OnBack(), "뒤로가기는 이 창이 먹는다");
            Assert.AreEqual(1, backs);
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    // 버튼 자리는 고정이고 서로 겹치지 않는다(숨긴 자리 때문에 버튼이 움직이지 않는다).
    [Test]
    public void Prefab_HasFixedNonOverlappingButtonSlots_LeftToRight()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<SaveErrorWindow>(PrefabPath);
        Assert.IsNotNull(prefab, PrefabPath);

        var serialized = new SerializedObject(prefab);
        SerializedProperty buttons = serialized.FindProperty("buttons");
        SerializedProperty labels = serialized.FindProperty("buttonLabels");
        Assert.AreEqual(SaveErrorPresenter.ButtonSlots, buttons.arraySize);
        Assert.AreEqual(SaveErrorPresenter.ButtonSlots, labels.arraySize);

        Transform row = null;
        float previousRight = float.NegativeInfinity;
        for (int i = 0; i < SaveErrorPresenter.ButtonSlots; i++)
        {
            var button = buttons.GetArrayElementAtIndex(i).objectReferenceValue as UIButton;
            var label = labels.GetArrayElementAtIndex(i).objectReferenceValue as Component;
            Assert.IsNotNull(button, $"버튼 자리 {i}");
            Assert.IsNotNull(label, $"글 자리 {i}");
            Assert.IsTrue(label.transform.IsChildOf(button.transform), $"자리 {i}의 글은 그 버튼 안에 있다");

            Assert.IsNull(button.GetComponentInParent<LayoutGroup>(true), "레이아웃 그룹이 숨긴 자리를 메우면 버튼이 움직인다");
            var rect = (RectTransform)button.transform;
            if (row == null) row = rect.parent;
            Assert.AreSame(row, rect.parent, $"자리 {i}는 같은 줄(같은 부모)에 있다");
            Assert.GreaterOrEqual(rect.anchorMin.x, previousRight, $"자리 {i}가 앞 자리와 겹친다");
            Assert.Greater(rect.anchorMax.x, rect.anchorMin.x);
            Assert.AreEqual(Vector2.zero, rect.sizeDelta, $"자리 {i}는 앵커로만 정한다(크기 보정 없음)");
            previousRight = rect.anchorMax.x;
        }
    }
}
