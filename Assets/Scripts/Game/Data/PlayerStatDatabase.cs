using System;
using System.Collections.Generic;
using UnityEngine;

// 플레이어 레벨 표(엑셀 PlayerStatDatabase 시트 → 이 에셋). 레벨마다 기본 스탯과 다음 레벨까지의 경험치. 키는 레벨이다.
// 레벨은 1부터 빠짐없이 차례로 있다(Validate가 에디터·빌드에서 막는다). 그래서 최대 레벨 = 행 수.
[CreateAssetMenu(fileName = "PlayerStatDatabase", menuName = "Data/Player Stat Database")]
public class PlayerStatDatabase : GameDataTable<PlayerStatData>
{
    [NonSerialized] private HashSet<int> reportedMissing;

    public int MaxLevel => Entries.Count;

    // 레벨의 기본 스탯. 최대 레벨보다 높으면(데이터가 줄었는데 세이브는 그대로) 마지막 레벨을 쓴다(세이브는 상한을 검사하지 않는다).
    // 범위 안인데 빠진 레벨은 데이터 오류다: 가장 가까운 행을 쓰고 한 번 알린다(조용히 틀린 능력치가 되지 않게).
    public PlayerStatData GetByLevel(int level)
    {
        PlayerStatData row = GetEntry(level);
        if (row != null) return row;
        if (Entries.Count == 0) return null;

        if (level >= 1 && level <= Entries.Count && (reportedMissing ??= new HashSet<int>()).Add(level))
            Debug.LogError($"[PlayerStatDatabase] 레벨 {level}의 행이 없어 가까운 행을 씁니다. 레벨은 1부터 빠짐없이 있어야 합니다.");

        return Entries[Mathf.Clamp(level - 1, 0, Entries.Count - 1)];
    }

    // 레벨업에 필요한 경험치
    public int GetRequiredExp(int level) => GetByLevel(level)?.RequiredExp ?? 0;

    // 데이터 검사: 행, 레벨이 1부터 빠짐없이 차례로, 값 범위. 비어 있으면 정상.
    public static List<string> Validate(PlayerStatDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] PlayerStatDatabase가 없습니다(플레이어 레벨).");
            return errors;
        }
        table.CollectRowErrors(errors);
        if (table.Entries.Count == 0) errors.Add("[GameData] PlayerStatDatabase: 레벨이 하나도 없습니다.");

        for (int i = 0; i < table.Entries.Count; i++)
        {
            PlayerStatData row = table.Entries[i];
            if (row == null) continue;
            string where = $"[GameData] 레벨 {row.Level}";

            if (row.Level != i + 1)
                errors.Add($"[GameData] PlayerStatDatabase: {i + 1}번째 행의 레벨이 {row.Level}입니다. 레벨은 1부터 빠짐없이 차례로 있어야 합니다(최대 레벨 = 행 수).");
            if (row.RequiredExp < 0) errors.Add($"{where}: requiredExp는 0 이상이어야 합니다: {row.RequiredExp}");
            if (row.BaseMaxHp <= 0) errors.Add($"{where}: baseMaxHp는 0보다 커야 합니다: {row.BaseMaxHp}");
            if (row.BaseAttackDamage < 0) errors.Add($"{where}: baseAttackDamage는 0 이상이어야 합니다: {row.BaseAttackDamage}");
            if (!(row.BaseAttackInterval > 0f) || float.IsInfinity(row.BaseAttackInterval))
                errors.Add($"{where}: baseAttackInterval은 0보다 커야 합니다: {row.BaseAttackInterval}");
        }
        return errors;
    }
}
