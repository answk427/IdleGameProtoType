using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// 세이브 오류 창(docs/UI_DESIGN.md 10-4, 10-8): 경우별 문구와 버튼, 고른 복구를 결과로 한 번만 돌려줌, 새로 시작은 창 안의 확인을
// 거쳐야만, 확인 단계의 확정 버튼은 그 단계를 연 버튼의 자리에 오지 않음(더블탭), 닫히지 않는 창 옵션, 프리팹의 고정 버튼 자리.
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

    private static SaveErrorArgs CorruptWithBackup() =>
        Failed(SaveProblem.Corrupt, "stats.level: 없거나 1 이상의 정수가 아님", SaveRecovery.RestoreBackup, SaveRecovery.StartFresh);

    private void AssertLabels(params string[] expected) => CollectionAssert.AreEqual(expected, view.Labels);

    // ── 경우별 문구와 버튼 ─────────────────────────────────────

    [Test]
    public void Corrupt_WithBackup_OffersRestoreFreshQuit_AndSaysTheSaveIsKept()
    {
        Bind(CorruptWithBackup());

        Assert.AreEqual("진행도를 불러오지 못했습니다", view.Title);
        Assert.AreEqual("세이브 파일을 읽을 수 없어 게임을 시작하지 않았습니다. 직전 백업으로 되돌리거나 새로 시작할 수 있습니다. 어느 쪽이든 지금 세이브는 지우지 않고 보관해 둡니다.", view.Body);
        Assert.AreEqual("세이브 파일이 손상되었습니다: stats.level: 없거나 1 이상의 정수가 아님", view.Reason);
        AssertLabels("백업으로 복구", "새로 시작", "게임 종료");
    }

    [Test]
    public void Corrupt_WithoutBackup_OffersFreshQuit_PinnedToTheRight()
    {
        Bind(Failed(SaveProblem.Corrupt, "x", SaveRecovery.StartFresh));

        StringAssert.Contains("쓸 수 있는 백업이 없습니다. 새로 시작할 수 있습니다.", view.Body);
        StringAssert.Contains("지금 세이브는 지우지 않고 보관해 둡니다", view.Body);
        AssertLabels(null, "새로 시작", "게임 종료");
    }

    [Test]
    public void BackupOnly_NamesTheInterruptedSave()
    {
        Bind(Failed(SaveProblem.BackupOnly, null, SaveRecovery.RestoreBackup, SaveRecovery.StartFresh));

        Assert.AreEqual("세이브 파일이 없고 직전 백업만 남아 있습니다(저장하는 도중 끊겼을 수 있습니다)", view.Reason);
        AssertLabels("백업으로 복구", "새로 시작", "게임 종료");
    }

    [Test]
    public void TooNew_OnlyQuit_AsksToUpdate()
    {
        const string detail = "더 새로운 버전의 게임에서 저장된 세이브입니다 (세이브 형식 2, 이 게임 1)";
        Bind(Failed(SaveProblem.TooNew, detail));

        Assert.AreEqual("더 새로운 버전의 게임에서 저장된 세이브라 게임을 시작하지 않았습니다. 앱을 업데이트한 뒤 다시 실행해 주세요. 세이브 파일은 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual(detail, view.Reason);
        AssertLabels(null, null, "게임 종료");
    }

    [Test]
    public void ReadFailed_OffersRetry_ReasonIsTheTypeName()
    {
        Bind(Failed(SaveProblem.ReadFailed, "IOException", SaveRecovery.Retry));

        Assert.AreEqual("세이브 파일을 읽는 중 오류가 나서 게임을 시작하지 않았습니다. 다시 시도해 보세요. 세이브 파일은 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual("읽기 오류 (IOException)", view.Reason);
        AssertLabels(null, "다시 시도", "게임 종료");
    }

    [Test]
    public void StageMissing_OnlyQuit_ReasonNamesStage()
    {
        Bind(SaveErrorArgs.StageMissing(999));

        Assert.AreEqual("진행도를 불러오지 못했습니다", view.Title);
        StringAssert.Contains("앱을 업데이트한 뒤 다시 실행해 주세요", view.Body);
        StringAssert.EndsWith("세이브 파일은 바꾸지 않았습니다.", view.Body);
        Assert.AreEqual("저장된 스테이지가 게임 데이터에 없음 (스테이지 999)", view.Reason);
        AssertLabels(null, null, "게임 종료");
    }

    [Test]
    public void FailedRecovery_IsAddedToTheReason()
    {
        Bind(CorruptWithBackup().WithRecoveryError("지금 세이브를 보관하지 못해 아무것도 바꾸지 않았습니다 (IOException)"));

        StringAssert.StartsWith("세이브 파일이 손상되었습니다", view.Reason);
        StringAssert.EndsWith(" / 복구 실패: 지금 세이브를 보관하지 못해 아무것도 바꾸지 않았습니다 (IOException)", view.Reason);
        AssertLabels("백업으로 복구", "새로 시작", "게임 종료");
    }

    // ── 고르기 ──────────────────────────────────────────────

    [TestCase(SaveRecovery.RestoreBackup, "백업으로 복구")]
    [TestCase(SaveRecovery.Retry, "다시 시도")]
    public void ChoosingRestoreOrRetry_ClosesWithIt_Once(SaveRecovery recovery, string label)
    {
        Bind(Failed(SaveProblem.Corrupt, null, recovery, SaveRecovery.StartFresh));
        int slot = view.SlotOf(label);

        view.Tap(slot);
        view.Tap(slot);
        view.Tap(Right);

        CollectionAssert.AreEqual(new[] { recovery }, window.Closed);
        Assert.AreEqual(0, quitCalls, "고른 뒤에는 더 받지 않는다");
    }

    [Test]
    public void StartFresh_NeedsTheConfirmStep()
    {
        Bind(CorruptWithBackup());

        view.Tap(view.SlotOf("새로 시작"));

        CollectionAssert.IsEmpty(window.Closed, "확인 전에는 결과가 없다");
        Assert.AreEqual("새로 시작할까요?", view.Title);
        StringAssert.Contains("처음부터", view.Body);
        StringAssert.Contains("보관해 둡니다", view.Body);
        StringAssert.Contains("서버에 저장된 진행도가 있으면 그것으로 이어집니다", view.Body, "새로 시작하면 서버의 진행도를 받는다(SERVER_DESIGN 8-19)");
        StringAssert.Contains("보석과 장비는 서버에 있어 그대로", view.Body);

        view.Tap(Right);

        CollectionAssert.AreEqual(new[] { SaveRecovery.StartFresh }, window.Closed);
    }

    // "새로 시작"을 빠르게 두 번 누르면 둘째 탭은 같은 자리에 떨어진다. 그 자리는 돌아가기다(확정은 오른쪽 끝).
    [TestCase(true)]
    [TestCase(false)]
    public void DoubleTapOnStartFresh_LandsOnBack_NotOnConfirm(bool withBackup)
    {
        Bind(withBackup ? CorruptWithBackup() : Failed(SaveProblem.Corrupt, null, SaveRecovery.StartFresh));
        int asked = view.SlotOf("새로 시작");
        Assert.AreNotEqual(Right, asked);

        view.Tap(asked);
        Assert.AreEqual("돌아가기", view.Labels[asked]);
        Assert.AreEqual("새로 시작", view.Labels[Right]);
        Assert.AreEqual(2, Array.FindAll(view.Labels, label => label != null).Length, "확인 단계에는 돌아가기와 확정뿐이다");

        view.Tap(asked);

        CollectionAssert.IsEmpty(window.Closed);
        Assert.AreEqual("진행도를 불러오지 못했습니다", view.Title, "선택으로 돌아왔다");
        Assert.AreEqual("새로 시작", view.Labels[asked]);
        Assert.AreEqual("게임 종료", view.Labels[Right]);
    }

    [Test]
    public void BackKey_InConfirm_GoesBack_InChoices_DoesNothing()
    {
        Bind(CorruptWithBackup());
        string[] choices = (string[])view.Labels.Clone();

        view.Back();
        CollectionAssert.AreEqual(choices, view.Labels);

        view.Tap(view.SlotOf("새로 시작"));
        view.Back();

        Assert.AreEqual("진행도를 불러오지 못했습니다", view.Title);
        CollectionAssert.AreEqual(choices, view.Labels);
        CollectionAssert.IsEmpty(window.Closed);
        Assert.AreEqual(0, quitCalls);
    }

    [Test]
    public void Quit_CallsQuitOnce_AndNothingElseAfterwards()
    {
        Bind(CorruptWithBackup());

        view.Tap(Right);
        view.Tap(Right);
        view.Tap(0);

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
        Bind(CorruptWithBackup()).Dispose();

        view.Tap(0);
        view.Tap(Right);
        view.Back();

        CollectionAssert.IsEmpty(window.Closed);
        Assert.AreEqual(0, quitCalls);
    }

    // ── 인자 ──────────────────────────────────────────────

    [Test]
    public void Args_RejectWhatTheWindowCannotShow()
    {
        Assert.Throws<ArgumentNullException>(() => SaveErrorArgs.LoadFailed(SaveProblem.Corrupt, null, null));
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.StageMissing, null), "스테이지 없음은 번호로 만든다");
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.Corrupt, null, SaveRecovery.StartFresh, SaveRecovery.StartFresh));
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.Corrupt, null, SaveRecovery.RestoreBackup, SaveRecovery.StartFresh, SaveRecovery.Retry),
            "버튼 자리 하나는 게임 종료다");
        Assert.Throws<ArgumentException>(() => Failed(SaveProblem.Corrupt, null, (SaveRecovery)99));
    }

    [Test]
    public void Args_CopyTheRecoveries()
    {
        var recoveries = new[] { SaveRecovery.RestoreBackup, SaveRecovery.StartFresh };
        SaveErrorArgs args = SaveErrorArgs.LoadFailed(SaveProblem.Corrupt, null, recoveries);

        recoveries[0] = SaveRecovery.Retry;

        CollectionAssert.AreEqual(new[] { SaveRecovery.RestoreBackup, SaveRecovery.StartFresh }, args.Recoveries);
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

    // 확인 단계의 자리 규칙은 버튼 위치가 고정이고 서로 겹치지 않는다는 데 기댄다.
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
