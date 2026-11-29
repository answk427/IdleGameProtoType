using System.Globalization;

// 데이터 행의 이름이 글 표(TextDatabase)에서 갖는 키(docs/UI_DESIGN.md 10-11). 이름은 데이터 시트가 아니라 글 표에 있고,
// 키는 "<표>.<id>.name"으로 행의 id가 정한다(데이터 시트에 키 열을 따로 두지 않는다).
// 데이터 검사(TextDatabase.Validate)가 이 규칙으로 행마다 이름이 있는지, 주인 없는 이름이 없는지 보고, 화면(Presenter)도 이것으로 부른다.
public static class DataTextKeys
{
    public const string Skill = "skill";
    public const string Equipment = "equipment";
    public const string Gacha = "gacha";
    private const string NameSuffix = ".name";

    public static string SkillName(int id) => NameKey(Skill, id);
    public static string EquipmentName(int id) => NameKey(Equipment, id);
    public static string GachaProductName(int id) => NameKey(Gacha, id);

    // "<표>.<정수>.name" 모양이고 표가 셋 중 하나면 그 표와 id. 아니면 false(화면 글의 키).
    public static bool TryParseName(string key, out string table, out int id)
    {
        table = null;
        id = 0;
        if (key == null || !key.EndsWith(NameSuffix, System.StringComparison.Ordinal)) return false;

        int dot = key.IndexOf('.');
        int last = key.Length - NameSuffix.Length;
        if (dot <= 0 || dot >= last) return false;

        string prefix = key.Substring(0, dot);
        if (prefix != Skill && prefix != Equipment && prefix != Gacha) return false;

        string number = key.Substring(dot + 1, last - dot - 1);
        if (number.Length == 0 || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out id)) return false;
        if (NameKey(prefix, id) != key) return false; // "skill.01.name" 같은 모양은 규칙의 키가 아니다

        table = prefix;
        return true;
    }

    private static string NameKey(string table, int id) => table + "." + id.ToString(CultureInfo.InvariantCulture) + NameSuffix;
}
