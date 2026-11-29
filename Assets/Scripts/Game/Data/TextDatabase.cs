using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

// 화면 글 표(엑셀 TextDatabase 시트 → 이 에셋, 현지화 자리 docs/UI_DESIGN.md 10-11). 플레이어에게 보이는 글은 전부 여기 있다:
// 화면의 글(코드 TextKeys, 프리팹 TextLabel)과 데이터 행의 이름(DataTextKeys: skill.<id>.name 등).
// 로그·검사 메시지·개발자 도구의 글은 진단이라 여기 없다.
// 화면(UI의 UIText)과 조립 지점만 읽는다. 게임·시뮬레이션은 글을 모른다(ArchitectureTests).
[CreateAssetMenu(fileName = "TextDatabase", menuName = "Data/Text Database")]
public class TextDatabase : GameDataTable<TextData>
{
    // 소문자·숫자·밑줄 마디를 점으로 이은 것(마디 둘 이상). 예: save_error.title, skill.3.name
    private static readonly Regex KeyShape = new Regex(@"^[a-z][a-z0-9_]*(\.[a-z0-9_]+)+$", RegexOptions.CultureInvariant);

    public static bool IsValidKey(string key) => key != null && KeyShape.IsMatch(key);

    // 데이터 검사(에디터가 열릴 때, 빌드 직전). 비어 있으면 정상.
    // 행(빈 행, 같은 id), 키(모양, 같은 키), 글(빈 글, 자리 표시 문법), 데이터 이름(행마다 이름, 주인 없는 이름).
    public static List<string> Validate(TextDatabase table, SkillDatabase skills, EquipmentDatabase equipment, GachaDatabase gacha)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] TextDatabase가 없습니다(화면 글).");
            return errors;
        }
        table.CollectRowErrors(errors);

        var keys = new HashSet<string>();
        foreach (TextData row in table.Entries)
        {
            if (row == null) continue;
            string where = $"[GameData] 화면 글 {row.Id}";

            if (string.IsNullOrEmpty(row.TextKey)) errors.Add($"{where}: key가 비어 있습니다.");
            else if (!IsValidKey(row.TextKey)) errors.Add($"{where}: key '{row.TextKey}'의 모양이 틀렸습니다(소문자·숫자·밑줄 마디를 점으로 잇는다, 예: save_error.title).");
            else if (!keys.Add(row.TextKey)) errors.Add($"{where}: key '{row.TextKey}'가 두 번 있습니다.");

            if (string.IsNullOrEmpty(row.Ko)) errors.Add($"{where}({row.TextKey}): 한국어 글(ko)이 비어 있습니다.");
            else if (!TextTemplate.TryParse(row.Ko, out _, out string templateError)) errors.Add($"{where}({row.TextKey}): {templateError}");

            if (DataTextKeys.TryParseName(row.TextKey, out string owner, out int id) && !HasRow(owner, id, skills, equipment, gacha))
                errors.Add($"{where}: '{row.TextKey}'의 주인({owner} {id})이 데이터에 없습니다(행을 지웠으면 이름 행도 지운다).");
        }

        if (skills != null)
        {
            foreach (SkillEntry entry in skills.Entries)
                if (entry?.data != null) RequireName(keys, DataTextKeys.SkillName(entry.data.Id), $"스킬 {entry.data.Id}", errors);
        }
        if (equipment != null)
        {
            foreach (EquipmentData row in equipment.Entries)
                if (row != null) RequireName(keys, DataTextKeys.EquipmentName(row.Id), $"장비 {row.Id}", errors);
        }
        if (gacha != null)
        {
            foreach (GachaData row in gacha.Entries)
                if (row != null) RequireName(keys, DataTextKeys.GachaProductName(row.Id), $"뽑기 상품 {row.Id}", errors);
        }
        return errors;
    }

    private static void RequireName(HashSet<string> keys, string key, string owner, List<string> errors)
    {
        if (!keys.Contains(key)) errors.Add($"[GameData] {owner}의 이름이 화면 글(TextDatabase)에 없습니다: key '{key}' 행을 더하세요.");
    }

    private static bool HasRow(string owner, int id, SkillDatabase skills, EquipmentDatabase equipment, GachaDatabase gacha)
    {
        switch (owner)
        {
            case DataTextKeys.Skill: return skills != null && skills.GetById(id) != null;
            case DataTextKeys.Equipment: return equipment != null && equipment.GetById(id) != null;
            case DataTextKeys.Gacha: return gacha != null && gacha.GetById(id) != null;
            default: return false;
        }
    }
}
