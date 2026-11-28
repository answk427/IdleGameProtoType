using System;
using System.Collections.Generic;
using UnityEngine;

// 장비 표(엑셀 EquipmentDatabase 시트 → 이 에셋, docs/SERVER_DESIGN.md 8-3).
[CreateAssetMenu(fileName = "EquipmentDatabase", menuName = "Data/Equipment Database")]
public class EquipmentDatabase : GameDataTable<EquipmentData>
{
    // 없으면 null. 서버가 준 장비 id가 클라이언트 표에 없으면(클라이언트 데이터가 옛것) 효과 없이 "알 수 없는 장비"로 보인다(8-3).
    public EquipmentData GetById(int id) => GetEntry(id);

    // 데이터 검사(에디터가 열릴 때, 빌드 직전). 비어 있으면 정상.
    // 행(빈 행, 같은 id: 같은 장비가 두 행의 가중치로 뽑혀 확률 표시와 어긋난다), 뽑을 장비가 하나는 있는가(가중치 합 > 0),
    // 효과와 가중치는 0 이상, 등급·능력치는 아는 값.
    public static List<string> Validate(EquipmentDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] EquipmentDatabase가 없습니다(장비).");
            return errors;
        }
        table.CollectRowErrors(errors);

        long weightSum = 0;
        foreach (EquipmentData e in table.Entries)
        {
            if (e == null) continue;

            if (!Enum.IsDefined(typeof(EquipmentGrade), e.Grade)) errors.Add($"[GameData] 장비 {e.Id}: 알 수 없는 등급 {(int)e.Grade}.");
            if (!Enum.IsDefined(typeof(EquipmentStat), e.StatType)) errors.Add($"[GameData] 장비 {e.Id}: 알 수 없는 능력치 {(int)e.StatType}.");
            if (e.StatValue < 0) errors.Add($"[GameData] 장비 {e.Id}: 효과 {e.StatValue}은(는) 0 이상이어야 합니다.");

            if (e.GachaWeight < 0) errors.Add($"[GameData] 장비 {e.Id}: 뽑기 가중치 {e.GachaWeight}은(는) 0 이상이어야 합니다(0 = 뽑기에 나오지 않음).");
            else weightSum += e.GachaWeight;
        }

        if (weightSum <= 0)
            errors.Add("[GameData] EquipmentDatabase: 뽑기 가중치의 합이 0이라 뽑을 장비가 없습니다(gachaWeight > 0인 행이 하나는 있어야 합니다).");

        return errors;
    }
}
