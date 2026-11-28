using System.Collections.Generic;

// 설정 행 하나(id 1)만 있는 표의 공통 기반(docs/CONFIG_DESIGN.md "엑셀"). 밸런스 설정(BalanceDatabase)과 서버 규칙(ServerRuleDatabase).
// 설정마다 행을 두는 키-값 표가 아니라 형식 있는 열을 둔다(BalanceData 주석). 설정 행은 필수 데이터라 없으면 기본값으로 대신하지 않는다
// (데이터 한 벌이 준비되지 않는다, GameDataAssets.Prepare).
public abstract class SettingsTable<TRow> : GameDataTable<TRow> where TRow : class, IData
{
    // 설정 행. 없으면 null.
    public TRow Settings => GetEntry(SettingsRow.Id);

    // 공통 검사(빈 행, 같은 키)와 "설정 행 하나뿐". 값을 이어서 검사할 설정 행이 있으면 true.
    protected bool CollectSettingsRowErrors(string tableName, List<string> errors)
    {
        CollectRowErrors(errors);
        if (Entries.Count != 1 || Settings == null)
            errors.Add($"[GameData] {tableName}에는 설정 행 하나(id {SettingsRow.Id})만 있어야 합니다: 지금 {Entries.Count}행.");
        return Settings != null;
    }
}

public static class SettingsRow
{
    // 설정 표의 설정 행 id(모든 설정 표 공통). 표에는 이 행 하나만 있어야 한다.
    public const int Id = 1;
}
