// 장비·보석 표시 문장(현지화가 붙을 자리, UI_DESIGN 9장). 상점 탭·결과 창·장비 탭의 Presenter가 같이 쓴다.
// 등급 색은 여기 없다: 클라이언트 설정의 스타일(UIStyleSettings.GradeColor)이고 View가 쓴다(색은 연출이라 게임 쪽 데이터가 아니다).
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

    public static string Effect(EquipmentStat stat, GameNumber amount) => $"{StatName(stat)} +{NumberFormatUtility.Format(amount)}";

    public static string Gems(long gems) => gems.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
