using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// 클라이언트 설정 한 벌(docs/CONFIG_DESIGN.md 2단계): 칸별 검사, 층을 넘는 관계, 더블탭 판정.
// 지금 값이 아니라 경계(0, 경고 시간, 알파 0)와 빠짐(등급 행, 빈 설정)을 본다. 실제 에셋은 씬 구성 검사(DataSetTests.BuildScenes_AreComplete)가 본다.
[TestFixture]
public class ClientSettingsTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    private static List<string> Errors(UITimingSettings timings)
    {
        var errors = new List<string>();
        timings.CollectErrors(errors);
        return errors;
    }

    private static List<string> Errors(UIStyleSettings style)
    {
        var errors = new List<string>();
        style.CollectErrors(errors);
        return errors;
    }

    // ── 화면 시간 규칙 ──

    [Test]
    public void Timings_AcceptTheBounds()
    {
        CollectionAssert.IsEmpty(Errors(new UITimingSettings(0.3f, 0.3f)));
        CollectionAssert.IsEmpty(Errors(new UITimingSettings(0f, float.Epsilon)), "스피너 0 = 바로 보임");
        CollectionAssert.IsEmpty(Errors(new UITimingSettings(InputBlocker.WarningSeconds - 0.001f, 1000f)), "경고 직전");
    }

    [TestCase(-0.1f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void Timings_RejectAnUnusableSpinnerDelay(float seconds)
    {
        List<string> errors = Errors(new UITimingSettings(seconds, 0.3f));
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("스피너", errors[0]);
    }

    // 경고가 스피너보다 먼저 나오면 스피너 없이 멈춘 화면이 된다.
    [Test]
    public void Timings_TheSpinnerAppearsBeforeTheWarning()
    {
        List<string> errors = Errors(new UITimingSettings(InputBlocker.WarningSeconds, 0.3f));
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("입력 차단 경고", errors[0]);
    }

    // 0이면 더블탭이 인식되지 않는다. 필드 이름을 바꿔 값이 0으로 돌아간 경우(직렬화 함정)도 여기서 잡힌다.
    [TestCase(0f)]
    [TestCase(-0.3f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void Timings_RejectAnUnusableDoubleTapInterval(float seconds)
    {
        List<string> errors = Errors(new UITimingSettings(0.3f, seconds));
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("더블탭", errors[0]);
    }

    [Test]
    public void Timings_AllZero_IsRefused()
    {
        CollectionAssert.IsNotEmpty(Errors(default(UITimingSettings)));
    }

    // ── 스타일 ──

    [Test]
    public void Style_WithEveryGrade_PassesAndLooksUpEachGrade()
    {
        UIStyleSettings style = TestUISettings.Style();
        CollectionAssert.IsEmpty(Errors(style));
        Assert.AreEqual(Color.white, style.GradeColor(EquipmentGrade.Common));
        Assert.AreEqual(Color.blue, style.GradeColor(EquipmentGrade.Rare));
        Assert.AreEqual(Color.magenta, style.GradeColor(EquipmentGrade.Epic));
        Assert.AreEqual(Color.gray, style.GradeColor(0), "장비 표에 없는 장비(등급 0)는 알 수 없는 장비의 색");
    }

    [Test]
    public void Style_ReportsAMissingGrade_ADuplicate_AndAnUndefinedGrade()
    {
        var missing = new UIStyleSettings(new[]
        {
            new GradeColorEntry(EquipmentGrade.Common, Color.white),
            new GradeColorEntry(EquipmentGrade.Rare, Color.blue),
        }, Color.gray);
        List<string> errors = Errors(missing);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("Epic의 행이 없습니다", errors[0]);

        var duplicate = new UIStyleSettings(new[]
        {
            new GradeColorEntry(EquipmentGrade.Common, Color.white),
            new GradeColorEntry(EquipmentGrade.Rare, Color.blue),
            new GradeColorEntry(EquipmentGrade.Epic, Color.magenta),
            new GradeColorEntry(EquipmentGrade.Rare, Color.cyan),
            new GradeColorEntry((EquipmentGrade)99, Color.cyan),
        }, Color.gray);
        errors = Errors(duplicate);
        Assert.AreEqual(2, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("Rare의 행이 두 번", errors[0]);
        StringAssert.Contains("정의되지 않은 등급 99", errors[1]);
    }

    // 알파 0이면 글자가 사라진다. 빈 색(직렬화 함정으로 비면 (0, 0, 0, 0))을 잡는다.
    [Test]
    public void Style_RejectsInvisibleColors()
    {
        var style = new UIStyleSettings(new[]
        {
            new GradeColorEntry(EquipmentGrade.Common, default(Color)),
            new GradeColorEntry(EquipmentGrade.Rare, Color.blue),
            new GradeColorEntry(EquipmentGrade.Epic, Color.magenta),
        }, new Color(0.5f, 0.5f, 0.5f, 0f));
        List<string> errors = Errors(style);
        Assert.AreEqual(2, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("Common의 색이 보이지 않습니다", errors[0]);
        StringAssert.Contains("알 수 없는 장비의 색", errors[1]);
    }

    [Test]
    public void Style_Empty_ReportsEveryGrade()
    {
        List<string> errors = Errors(new UIStyleSettings());
        int grades = Enum.GetValues(typeof(EquipmentGrade)).Length;
        Assert.AreEqual(grades + 1, errors.Count, string.Join("\n", errors)); // 등급마다 행 없음 + 알 수 없는 장비의 색
    }

    // ── 한 벌 ──

    [Test]
    public void ScreenSettings_CollectBothSections()
    {
        var errors = new List<string>();
        TestUISettings.Create().CollectErrors(errors);
        CollectionAssert.IsEmpty(errors);

        new UISettings(new UITimingSettings(0.3f, 0f), new UIStyleSettings()).CollectErrors(errors);
        Assert.AreEqual(1 + Enum.GetValues(typeof(EquipmentGrade)).Length + 1, errors.Count, string.Join("\n", errors));
        Assert.Throws<ArgumentNullException>(() => new UISettings(new UITimingSettings(0.3f, 0.3f), null));
    }

    // 층을 넘는 관계: 게임 층의 통신 설정은 UI의 입력 차단 경고를 모른다. 클라이언트 설정이 둘을 같이 본다.
    [Test]
    public void ClientSettings_CheckTheNetworkAgainstTheInputBlockerWarning()
    {
        var settings = ScriptableObject.CreateInstance<ClientSettings>();
        created.Add(settings);
        Write(settings, 0.3f, 0.3f, attemptTimeout: 3d, retries: 1, interval: 0.5d);
        var errors = new List<string>();
        settings.CollectErrors(errors);
        Assert.AreEqual(Enum.GetValues(typeof(EquipmentGrade)).Length + 1, errors.Count, "스타일만 비었다: " + string.Join("\n", errors));

        errors.Clear();
        Write(settings, 0.3f, 0.3f, attemptTimeout: 5d, retries: 1, interval: 0d); // 최대 대기 10초 = 경고
        settings.CollectErrors(errors);
        Assert.IsTrue(errors.Exists(e => e.Contains("입력 차단 경고")), string.Join("\n", errors));
    }

    // 새로 만든(빈) 설정 에셋은 쓸 수 없다: 코드에 기본값을 두지 않아서 빈 칸마다 검사가 알린다.
    [Test]
    public void ClientSettings_New_IsRefused()
    {
        var settings = ScriptableObject.CreateInstance<ClientSettings>();
        created.Add(settings);
        var errors = new List<string>();
        settings.CollectErrors(errors);
        Assert.IsTrue(errors.Exists(e => e.Contains("더블탭")), string.Join("\n", errors));
        Assert.IsTrue(errors.Exists(e => e.Contains("시도 제한 시간")), string.Join("\n", errors));
        Assert.IsTrue(errors.Exists(e => e.Contains("목표 프레임률")), string.Join("\n", errors));
        Assert.IsTrue(errors.Exists(e => e.Contains("세이브 올리기")), string.Join("\n", errors));
    }

    // 목표 프레임률: 0(빈 값)과 -1(플랫폼 기본값)은 거부한다. 정한 값을 명시한다.
    [TestCase(60, true)]
    [TestCase(1, true)]
    [TestCase(0, false)]
    [TestCase(-1, false)]
    public void Display_RequiresAnExplicitFrameRate(int fps, bool ok)
    {
        var errors = new List<string>();
        new DisplaySettings(fps).CollectErrors(errors);
        Assert.AreEqual(ok, errors.Count == 0, string.Join("\n", errors));
    }

    private static void Write(ClientSettings settings, float spinner, float doubleTap, double attemptTimeout, int retries, double interval)
    {
        var so = new SerializedObject(settings);
        so.FindProperty("ui.timings.spinnerDelaySeconds").floatValue = spinner;
        so.FindProperty("ui.timings.doubleTapIntervalSeconds").floatValue = doubleTap;
        so.FindProperty("network.attemptTimeoutSeconds").doubleValue = attemptTimeout;
        so.FindProperty("network.autoRetries").intValue = retries;
        so.FindProperty("network.retryIntervalSeconds").doubleValue = interval;
        so.FindProperty("display.targetFrameRate").intValue = 60;
        so.FindProperty("saveUpload.intervalSeconds").doubleValue = 30d;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    // ── 더블탭 판정 ──

    [Test]
    public void DoubleTap_SameTargetWithinTheInterval_IncludingTheBoundary()
    {
        var gesture = new DoubleTapGesture(0.3f);
        Assert.IsFalse(gesture.Tap(7, 1f));
        Assert.IsTrue(gesture.Tap(7, 1.3f), "경계 포함");

        Assert.IsFalse(gesture.Tap(7, 2f));
        Assert.IsFalse(gesture.Tap(7, 2.31f), "간격을 넘으면 단일 탭");
    }

    [Test]
    public void DoubleTap_NeedsTheSameTarget_AndTheThirdTapIsSingle()
    {
        var gesture = new DoubleTapGesture(0.3f);
        Assert.IsFalse(gesture.Tap(1, 0f));
        Assert.IsFalse(gesture.Tap(2, 0.1f), "A → B");
        Assert.IsFalse(gesture.Tap(1, 0.2f), "A → B → A는 더블탭이 아니다");
        Assert.IsTrue(gesture.Tap(1, 0.3f));
        Assert.IsFalse(gesture.Tap(1, 0.35f), "더블탭 뒤의 세 번째 탭은 다시 단일 탭");
        Assert.IsTrue(gesture.Tap(1, 0.4f));
    }

    [Test]
    public void DoubleTap_ResetForgetsTheLastTap_AndTheIntervalMustBeUsable()
    {
        var gesture = new DoubleTapGesture(0.3f);
        gesture.Tap(1, 0f);
        gesture.Reset();
        Assert.IsFalse(gesture.Tap(1, 0.1f), "창이 다시 열리면 지난 탭을 잊는다");

        Assert.Throws<ArgumentOutOfRangeException>(() => new DoubleTapGesture(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DoubleTapGesture(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DoubleTapGesture(float.PositiveInfinity));
    }

    // ── 세이브 올리기(docs/SERVER_DESIGN.md 8-17) ──

    [TestCase(0.001d)]
    [TestCase(30d)]
    [TestCase(1e9d)]
    public void SaveUpload_AcceptsAnyPositiveFiniteInterval(double seconds)
    {
        var errors = new List<string>();
        new SaveUploadSettings(seconds).CollectErrors(errors);
        CollectionAssert.IsEmpty(errors);
    }

    // 0이면 저장할 때마다 보낸다. 필드 이름을 바꿔 값이 0으로 돌아간 경우(직렬화 함정)도 여기서 잡힌다.
    [TestCase(0d)]
    [TestCase(-1d)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void SaveUpload_RejectsAnUnusableInterval(double seconds)
    {
        var errors = new List<string>();
        new SaveUploadSettings(seconds).CollectErrors(errors);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("세이브 올리기", errors[0]);
    }
}
