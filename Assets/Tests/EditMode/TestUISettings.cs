using UnityEngine;

// 시험용 화면 설정. 값은 시험이 정한다(게임이 쓰는 값은 클라이언트 설정 에셋 Assets/Data/Settings/ClientSettings.asset에 있다).
public static class TestUISettings
{
    public const float SpinnerDelaySeconds = 0.3f;
    public const float DoubleTapIntervalSeconds = 0.3f;

    public static UISettings Create(float spinnerDelaySeconds = SpinnerDelaySeconds, float doubleTapIntervalSeconds = DoubleTapIntervalSeconds) =>
        new UISettings(new UITimingSettings(spinnerDelaySeconds, doubleTapIntervalSeconds), Style());

    // 모든 등급에 행이 있는 스타일.
    public static UIStyleSettings Style() => new UIStyleSettings(new[]
    {
        new GradeColorEntry(EquipmentGrade.Common, Color.white),
        new GradeColorEntry(EquipmentGrade.Rare, Color.blue),
        new GradeColorEntry(EquipmentGrade.Epic, Color.magenta),
    }, Color.gray);
}
