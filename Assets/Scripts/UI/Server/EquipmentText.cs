// 장비·보석 표시 문장(화면 글 표, docs/UI_DESIGN.md 10-11). 상점 탭·결과 창·장비 탭의 Presenter가 같이 쓴다.
// 장비 이름은 장비 행이 아니라 글 표에 있다(key equipment.<id>.name, DataTextKeys).
// 등급 색은 여기 없다: 클라이언트 설정의 스타일(UIStyleSettings.GradeColor)이고 View가 쓴다(색은 연출이라 게임 쪽 데이터가 아니다).
public static class EquipmentText
{
    // 데이터가 아직 없을 때의 보석 수(기호라 글 표에 두지 않는다).
    public const string NoDataGems = "-";

    // 장비 표에 있는 장비의 이름. 표에 없는 장비(클라이언트 데이터가 옛것)는 "알 수 없는 장비"다(UnknownName).
    public static string Name(UIText text, int equipmentId) => text.Get(DataTextKeys.EquipmentName(equipmentId));

    public static string UnknownName(UIText text) => text.Get(TextKeys.Equipment.UnknownName);

    public static string StatName(UIText text, EquipmentStat stat)
    {
        string key = TextKeys.EquipmentStatName(stat);
        return key != null ? text.Get(key) : stat.ToString();
    }

    public static string Effect(UIText text, EquipmentStat stat, GameNumber amount) =>
        text.Format(TextKeys.Equipment.Effect, StatName(text, stat), NumberFormatUtility.Format(amount));

    // 보석·개수의 숫자(천 단위 쉼표, 언어와 무관하게 고정 문화권).
    public static string Gems(long gems) => gems.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
