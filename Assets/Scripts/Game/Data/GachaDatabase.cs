using System.Collections.Generic;
using UnityEngine;

// 뽑기 상품 표(엑셀 GachaDatabase 시트 → 이 에셋, docs/SERVER_DESIGN.md 8-3). 화면은 하나(배너 하나)이고 행마다 버튼 하나다.
[CreateAssetMenu(fileName = "GachaDatabase", menuName = "Data/Gacha Database")]
public class GachaDatabase : GameDataTable<GachaData>
{
    // 없으면 null.
    public GachaData GetById(int id) => GetEntry(id);

    // 데이터 검사(에디터가 열릴 때, 빌드 직전). 비어 있으면 정상.
    // 행(빈 행, 같은 id), 상품이 하나는 있는가, 뽑는 수와 비용은 1 이상.
    public static List<string> Validate(GachaDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] GachaDatabase가 없습니다(뽑기 상품).");
            return errors;
        }
        table.CollectRowErrors(errors);

        if (table.Entries.Count == 0) errors.Add("[GameData] GachaDatabase: 뽑기 상품이 하나도 없습니다.");

        foreach (GachaData e in table.Entries)
        {
            if (e == null) continue;
            if (e.PullCount < 1) errors.Add($"[GameData] 뽑기 상품 {e.Id}: 뽑는 수 {e.PullCount}은(는) 1 이상이어야 합니다.");
            if (e.GemCost < 1) errors.Add($"[GameData] 뽑기 상품 {e.Id}: 보석 비용 {e.GemCost}은(는) 1 이상이어야 합니다.");
        }

        return errors;
    }
}
