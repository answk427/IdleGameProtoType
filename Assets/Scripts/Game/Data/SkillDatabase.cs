using System.Collections.Generic;
using UnityEngine;

// 스킬 표(엑셀 SkillDatabase 시트 → 이 에셋). 항목은 데이터 행 + 그림 자산(아이콘, VFX, 소리).
[CreateAssetMenu(fileName = "SkillDatabase", menuName = "Data/Skill Database")]
public class SkillDatabase : GameDataTable<SkillEntry, SkillData>
{
    // 없으면 null.
    public SkillEntry GetById(int id) => GetEntry(id);

    protected override SkillData RowOf(SkillEntry entry) => entry.data;

    // 데이터 검사(행, 시전 시간). 시전 시간은 스킬 행동의 길이라 0 이하면 그 스킬은 런타임에 쓰이지 않고 에러만 남는다.
    // 엑셀에서 열이 빠지면 변환기가 거부하고, 값을 0으로 적은 경우는 여기서 잡힌다. 비어 있으면 정상.
    public static List<string> Validate(SkillDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] SkillDatabase가 없습니다(스킬).");
            return errors;
        }
        table.CollectRowErrors(errors);

        foreach (SkillEntry entry in table.Entries)
        {
            SkillData data = entry?.data;
            if (data == null) continue;
            if (!(data.CastTime > 0f) || float.IsInfinity(data.CastTime))
                errors.Add($"[GameData] 스킬 {data.Id}({data.SkillName}): 시전 시간(castTime)은 0보다 커야 합니다: {data.CastTime}");
        }
        return errors;
    }
}
