using System.Collections.Generic;
using UnityEngine;

// 스테이지 표(엑셀 StageDatabase 시트 → 이 에셋). 항목은 데이터 행 + 배경 텍스처. 키는 스테이지 번호다.
[CreateAssetMenu(fileName = "StageDatabase", menuName = "Data/Stage Database")]
public class StageDatabase : GameDataTable<StageEntry, StageData>
{
    // 없으면 null.
    public StageEntry GetByNumber(int stageNumber) => GetEntry(stageNumber);

    protected override StageData RowOf(StageEntry entry) => entry.data;

    // 데이터 검사(행, 몬스터가 몬스터 표에 있는가, 값 범위). 비어 있으면 정상.
    public static List<string> Validate(StageDatabase table, MonsterDatabase monsters)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] StageDatabase가 없습니다(스테이지).");
            return errors;
        }
        table.CollectRowErrors(errors);

        foreach (StageEntry entry in table.Entries)
        {
            StageData data = entry?.data;
            if (data == null) continue;
            string where = $"[GameData] 스테이지 {data.StageNumber}";

            if (monsters == null || monsters.GetById(data.NormalMonsterId) == null) errors.Add($"{where}: 일반 몬스터 {data.NormalMonsterId}가 MonsterDatabase에 없습니다.");
            if (monsters == null || monsters.GetById(data.BossMonsterId) == null) errors.Add($"{where}: 보스 {data.BossMonsterId}가 MonsterDatabase에 없습니다.");
            if (data.MonstersPerEncounter <= 0) errors.Add($"{where}: monstersPerEncounter는 0보다 커야 합니다: {data.MonstersPerEncounter}");
            if (data.EncountersToComplete <= 0) errors.Add($"{where}: encountersToComplete는 0보다 커야 합니다: {data.EncountersToComplete}");
            if (!(data.SpawnDistance > 0f) || float.IsInfinity(data.SpawnDistance))
                errors.Add($"{where}: spawnDistance는 0보다 커야 합니다(플레이어 앞에 스폰): {data.SpawnDistance}");
            if (!(data.MonsterSpacing >= 0f)) errors.Add($"{where}: monsterSpacing은 0 이상이어야 합니다: {data.MonsterSpacing}");
            if (!(data.BossTimeLimit >= 0.0) || double.IsInfinity(data.BossTimeLimit))
                errors.Add($"{where}: bossTimeLimit은 0 이상이어야 합니다(0 = 제한 없음): {data.BossTimeLimit}");
            if (!System.Enum.IsDefined(typeof(StageClearType), data.ClearType))
                errors.Add($"{where}: clearType {(int)data.ClearType}은 처리하는 클리어 방식이 아닙니다(KillBoss만 있다).");
        }
        return errors;
    }
}
