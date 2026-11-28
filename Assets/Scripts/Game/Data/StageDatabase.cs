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
            // 보스전은 반드시 끝나야 한다(D25, 2026-11-28): 제한이 없으면 보스가 회복하는 데이터 하나로 영원히 계속될 수 있다(방치형에서
            // 되돌릴 길이 없는 멈춤). 클리어 방식이 보스 처치뿐이라 모든 스테이지다. 흐름(시뮬레이션)은 0을 "제한 없음"으로 받지만 데이터는 거부한다.
            if (!(data.BossTimeLimit > 0.0) || double.IsInfinity(data.BossTimeLimit))
                errors.Add($"{where}: bossTimeLimit(보스전 제한 시간, 초)은 0보다 큰 유한한 값이어야 합니다(보스전은 반드시 끝나야 한다): {data.BossTimeLimit}");
            if (!System.Enum.IsDefined(typeof(StageClearType), data.ClearType))
                errors.Add($"{where}: clearType {(int)data.ClearType}은 처리하는 클리어 방식이 아닙니다(KillBoss만 있다).");
        }
        return errors;
    }
}
