using System;
using System.Collections.Generic;
using UnityEngine;

// 업그레이드 표(엑셀 PlayerUpgradeDatabase 시트 → 이 에셋, 구조 점검 A6). 진행도(PlayerStats)가 종류로 찾는다.
[CreateAssetMenu(fileName = "PlayerUpgradeDatabase", menuName = "Data/Player Upgrade Database")]
public class PlayerUpgradeDatabase : GameDataTable<PlayerUpgradeData>
{
    // 행이 없으면 null(데이터 오류: 그 업그레이드는 살 수 없다).
    public PlayerUpgradeData Get(UpgradeStatType stat) => GetEntry((int)stat);

    // 데이터 검사(에디터가 열릴 때, 빌드 직전): 모든 업그레이드 종류에 행이 있고 값이 쓸 수 있는 범위인지. 비어 있으면 정상.
    public static List<string> Validate(PlayerUpgradeDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] PlayerUpgradeDatabase가 없습니다(업그레이드 효과와 비용).");
            return errors;
        }
        table.CollectRowErrors(errors);

        foreach (UpgradeStatType stat in (UpgradeStatType[])Enum.GetValues(typeof(UpgradeStatType)))
        {
            PlayerUpgradeData row = table.Get(stat);
            string where = $"[GameData] PlayerUpgradeDatabase {stat}";
            if (row == null)
            {
                errors.Add($"{where}: 행이 없습니다(행이 없으면 그 업그레이드를 살 수 없다).");
                continue;
            }

            if (!(row.AmountPerLevel >= 0f) || float.IsInfinity(row.AmountPerLevel))
                errors.Add($"{where}: amountPerLevel은 0 이상의 유한한 값이어야 합니다: {row.AmountPerLevel}");
            if (row.BaseCost < 0) errors.Add($"{where}: baseCost는 0 이상이어야 합니다: {row.BaseCost}");
            if (!(row.CostMultiplier > 0f) || float.IsInfinity(row.CostMultiplier))
                errors.Add($"{where}: costMultiplier는 0보다 큰 유한한 값이어야 합니다: {row.CostMultiplier}");
            if (row.MaxLevel < 0) errors.Add($"{where}: maxLevel은 0 이상이어야 합니다(0 = 제한 없음): {row.MaxLevel}");
        }

        return errors;
    }
}
