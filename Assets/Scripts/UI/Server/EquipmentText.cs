using UnityEngine;

// 장비·보석 표시 문장과 등급 색(현지화와 아트가 붙을 자리, UI_DESIGN 9장). 상점 탭·결과 창·장비 탭이 같이 쓴다.
// 문장은 Presenter가, 색은 View가 쓴다(색은 연출이라 게임 쪽 데이터가 아니다).
public static class EquipmentText
{
    public const string UnknownEquipmentName = "알 수 없는 장비";
    public const string NoDataGems = "-";

    public static string StatName(EquipmentStat stat)
    {
        switch (stat)
        {
            case EquipmentStat.MaxHp: return "최대 HP";
            case EquipmentStat.Attack: return "공격력";
            default: return stat.ToString();
        }
    }

    public static string GradeName(EquipmentGrade grade)
    {
        switch (grade)
        {
            case EquipmentGrade.Common: return "일반";
            case EquipmentGrade.Rare: return "희귀";
            case EquipmentGrade.Epic: return "영웅";
            default: return grade.ToString();
        }
    }

    // 장비 표에 없는 장비(서버가 준 id를 클라이언트가 모름, 8-3)는 등급이 없어(0) 회색이다.
    public static Color GradeColor(EquipmentGrade grade)
    {
        switch (grade)
        {
            case EquipmentGrade.Rare: return new Color(0.35f, 0.65f, 1f);
            case EquipmentGrade.Epic: return new Color(0.78f, 0.45f, 1f);
            case EquipmentGrade.Common: return new Color(0.85f, 0.85f, 0.85f);
            default: return new Color(0.6f, 0.6f, 0.6f);
        }
    }

    public static string Effect(EquipmentStat stat, GameNumber amount) => $"{StatName(stat)} +{NumberFormatUtility.Format(amount)}";

    public static string Gems(long gems) => gems.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
