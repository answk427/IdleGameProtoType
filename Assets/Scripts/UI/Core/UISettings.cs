using System;
using System.Collections.Generic;
using UnityEngine;

// 화면(UI)의 설정 한 벌(docs/CONFIG_DESIGN.md "클라이언트 설정"): 화면 시간 규칙과 스타일. 값의 원천은 앱의 클라이언트 설정 에셋
// (ClientSettings)이고, 조립 지점이 UIRoot.Prepare에 넘긴다. 입력 차단·창 관리자가 받고, 창(View)은 초기화할 때 받는다(UIWindow.Settings).
// 화면 쪽은 읽기만 한다(바꾸는 길이 없다). 코드에는 새 에셋의 기본값을 두지 않는다: 빈 값은 검사가 거부한다(직렬화 함정을 잡는다).
[Serializable]
public sealed class UISettings
{
    [SerializeField] private UITimingSettings timings;
    [SerializeField] private UIStyleSettings style = new UIStyleSettings();

    public UISettings() { }

    public UISettings(UITimingSettings timings, UIStyleSettings style)
    {
        this.timings = timings;
        this.style = style ?? throw new ArgumentNullException(nameof(style));
    }

    public UITimingSettings Timings => timings;
    public UIStyleSettings Style => style;

    // 구성 검사(에디터의 씬 구성 검사·빌드, 시작할 때)가 부른다. 비어 있으면 정상.
    public void CollectErrors(List<string> errors)
    {
        timings.CollectErrors(errors);
        if (style == null) errors.Add("[UISettings] 스타일이 없습니다.");
        else style.CollectErrors(errors);
    }
}

// 화면 시간 규칙(초, 화면 시간 = Time.unscaledTime, UI_DESIGN 6-5·10-7). 뜻이 같은 값은 한 이름, 숫자만 같은 값은 따로 둔다:
// 스피너 지연과 더블탭 간격은 지금 둘 다 0.3초지만, 스피너를 늦추려고 바꿔도 더블탭 판정은 그대로여야 한다.
[Serializable]
public struct UITimingSettings
{
    [Tooltip("이보다 짧게 끝나는 입력 차단에는 스피너를 보이지 않는다(초). 기다림을 사람이 알아차리기 시작하는 시간")]
    [SerializeField] private float spinnerDelaySeconds;
    [Tooltip("두 탭을 더블탭으로 보는 최대 간격(초, Android의 더블탭 판정 300ms). 스킬 관리 창의 슬롯 더블탭 인식과, 모달이 보인 직후의 바깥 터치를 닫기로 받지 않는 유예가 같이 쓴다")]
    [SerializeField] private float doubleTapIntervalSeconds;

    public UITimingSettings(float spinnerDelaySeconds, float doubleTapIntervalSeconds)
    {
        this.spinnerDelaySeconds = spinnerDelaySeconds;
        this.doubleTapIntervalSeconds = doubleTapIntervalSeconds;
    }

    public float SpinnerDelaySeconds => spinnerDelaySeconds;
    public float DoubleTapIntervalSeconds => doubleTapIntervalSeconds;

    // 스피너 지연은 0 이상(0 = 바로 보임)이고 입력 차단 경고보다 짧아야 한다(경고가 먼저 나오면 스피너 없이 멈춘 화면이 된다).
    // 더블탭 간격은 0보다 커야 한다(0이면 더블탭이 인식되지 않는다).
    public void CollectErrors(List<string> errors)
    {
        if (!(spinnerDelaySeconds >= 0f) || float.IsInfinity(spinnerDelaySeconds))
            errors.Add($"[UISettings] 스피너 지연 {spinnerDelaySeconds}초는 0 이상의 유한한 수여야 합니다.");
        else if (!(spinnerDelaySeconds < InputBlocker.WarningSeconds))
            errors.Add($"[UISettings] 스피너 지연 {spinnerDelaySeconds}초가 입력 차단 경고 {InputBlocker.WarningSeconds}초보다 짧아야 합니다.");
        if (!(doubleTapIntervalSeconds > 0f) || float.IsInfinity(doubleTapIntervalSeconds))
            errors.Add($"[UISettings] 더블탭 간격 {doubleTapIntervalSeconds}초는 0보다 큰 유한한 수여야 합니다.");
    }
}

// 화면의 스타일 가운데 여러 창이 같이 쓰는 것(한 창만 쓰는 색은 그 프리팹의 필드다). 지금은 장비 등급의 색:
// 상점 탭의 확률, 뽑기 결과 창, 장비 탭이 같이 쓴다. 등급마다 행이 있어야 한다(없으면 구성 검사가 막는다).
[Serializable]
public sealed class UIStyleSettings
{
    [Tooltip("장비 등급마다 색 하나. 모든 등급(EquipmentGrade)에 행이 있어야 한다")]
    [SerializeField] private GradeColorEntry[] gradeColors = Array.Empty<GradeColorEntry>();
    [Tooltip("장비 표에 없는 장비(서버가 준 id를 클라이언트가 모름)의 색")]
    [SerializeField] private Color unknownGradeColor;

    public UIStyleSettings() { }

    public UIStyleSettings(IEnumerable<GradeColorEntry> gradeColors, Color unknownGradeColor)
    {
        this.gradeColors = new List<GradeColorEntry>(gradeColors ?? throw new ArgumentNullException(nameof(gradeColors))).ToArray();
        this.unknownGradeColor = unknownGradeColor;
    }

    // 등급의 색. 행이 없는 등급(정의되지 않은 값 포함, 구성 검사가 먼저 막는다)은 "알 수 없는 장비"의 색이다.
    public Color GradeColor(EquipmentGrade grade)
    {
        if (gradeColors != null)
        {
            foreach (GradeColorEntry entry in gradeColors)
            {
                if (entry.Grade == grade) return entry.Color;
            }
        }
        return unknownGradeColor;
    }

    // 모든 등급에 행이 하나씩, 정의되지 않은 등급의 행은 없고, 색은 보여야 한다(알파 0이면 글자가 사라진다: 직렬화 함정으로 비면 0이다).
    public void CollectErrors(List<string> errors)
    {
        var seen = new HashSet<EquipmentGrade>();
        foreach (GradeColorEntry entry in gradeColors ?? Array.Empty<GradeColorEntry>())
        {
            if (!Enum.IsDefined(typeof(EquipmentGrade), entry.Grade))
                errors.Add($"[UISettings] 등급 색: 정의되지 않은 등급 {(int)entry.Grade}의 행이 있습니다.");
            else if (!seen.Add(entry.Grade))
                errors.Add($"[UISettings] 등급 색: {entry.Grade}의 행이 두 번 있습니다.");
            if (!(entry.Color.a > 0f)) errors.Add($"[UISettings] 등급 색: {entry.Grade}의 색이 보이지 않습니다(알파 {entry.Color.a}).");
        }
        foreach (EquipmentGrade grade in (EquipmentGrade[])Enum.GetValues(typeof(EquipmentGrade)))
        {
            if (!seen.Contains(grade)) errors.Add($"[UISettings] 등급 색: {grade}의 행이 없습니다.");
        }
        if (!(unknownGradeColor.a > 0f)) errors.Add($"[UISettings] 알 수 없는 장비의 색이 보이지 않습니다(알파 {unknownGradeColor.a}).");
    }
}

[Serializable]
public struct GradeColorEntry
{
    [SerializeField] private EquipmentGrade grade;
    [SerializeField] private Color color;

    public GradeColorEntry(EquipmentGrade grade, Color color)
    {
        this.grade = grade;
        this.color = color;
    }

    public EquipmentGrade Grade => grade;
    public Color Color => color;
}
