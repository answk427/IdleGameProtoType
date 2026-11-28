using System.Collections.Generic;
using UnityEngine;

// 캐릭터(직업) 표(엑셀 CharacterDatabase 시트 → 이 에셋). 항목은 데이터 행 + 그림 자산(프리팹, 행동 시간표).
[CreateAssetMenu(fileName = "CharacterDatabase", menuName = "Data/Character Database")]
public class CharacterDatabase : GameDataTable<CharacterEntry, CharacterData>
{
    // 없으면 null.
    public CharacterEntry GetById(int id) => GetEntry(id);

    protected override CharacterData RowOf(CharacterEntry entry) => entry.data;

    // 데이터 검사(행, 사거리·속도·반너비). 프리팹·시간표의 짝은 에디터 검사(GameDataValidator)가 본다. 비어 있으면 정상.
    public static List<string> Validate(CharacterDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] CharacterDatabase가 없습니다(엑셀 CharacterDatabase 시트를 변환하세요).");
            return errors;
        }
        table.CollectRowErrors(errors);

        foreach (CharacterEntry entry in table.Entries)
        {
            CharacterData data = entry?.data;
            if (data == null) continue;
            string where = $"[GameData] 캐릭터 {data.Id}({data.CharacterName})";

            if (!(data.AttackRange >= 0f)) errors.Add($"{where}: attackRange는 0 이상이어야 합니다: {data.AttackRange}");
            if (!(data.MoveSpeed > 0f) || float.IsInfinity(data.MoveSpeed)) errors.Add($"{where}: moveSpeed는 0보다 커야 합니다: {data.MoveSpeed}");
            GameDataChecks.RequireHalfWidth(data.HalfWidth, where, errors);
        }
        return errors;
    }
}
