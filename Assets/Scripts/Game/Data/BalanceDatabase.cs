using System.Collections.Generic;
using UnityEngine;

// 밸런스 설정 표(엑셀 BalanceDatabase 시트 → 이 에셋, 구조 점검 A6). 행은 설정 하나(id 1)뿐이다.
// 표 모양으로 둔 이유: 다른 표와 같은 길(변환기 검사, 데이터 검사, 튜닝 덮어쓰기 "BalanceData 1 열 값")을 지나게 하려고.
[CreateAssetMenu(fileName = "BalanceDatabase", menuName = "Data/Balance Database")]
public class BalanceDatabase : GameDataTable<BalanceData>
{
    // 설정 행. 없으면 null(데이터 오류: 게임이 시작하지 않는다, GameDataAssets.Prepare).
    public BalanceData Settings => GetEntry(BalanceData.SettingsId);

    // 데이터 검사(에디터가 열릴 때, 빌드 직전): 행이 설정 하나(id 1)뿐이고 값이 쓸 수 있는 범위인지. 비어 있으면 정상.
    public static List<string> Validate(BalanceDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] BalanceDatabase가 없습니다(성장 곡선, 흐름 시간, 공격 간격 하한).");
            return errors;
        }
        table.CollectRowErrors(errors);

        if (table.Entries.Count != 1 || table.Settings == null)
        {
            errors.Add($"[GameData] BalanceDatabase에는 설정 행 하나(id {BalanceData.SettingsId})만 있어야 합니다: 지금 {table.Entries.Count}행.");
            if (table.Settings == null) return errors;
        }

        BalanceData s = table.Settings;
        RequireGrowth(s.HpGrowthBase, "hpGrowthBase", errors);
        RequireGrowth(s.DamageGrowthBase, "damageGrowthBase", errors);
        RequireGrowth(s.GoldGrowthBase, "goldGrowthBase", errors);
        RequireWait(s.EncounterClearDelay, "encounterClearDelay", errors);
        RequireWait(s.BossIntroDelay, "bossIntroDelay", errors);
        RequireWait(s.TransitionDuration, "transitionDuration", errors);
        if (!(s.MinAttackInterval > 0f) || float.IsInfinity(s.MinAttackInterval))
            errors.Add($"[GameData] BalanceDatabase: minAttackInterval(공격 간격 하한)은 0보다 큰 유한한 값이어야 합니다: {s.MinAttackInterval}");
        return errors;
    }

    // 성장 계수: 0보다 큰 유한한 값(1이면 스테이지와 무관, 1보다 작으면 줄어든다).
    private static void RequireGrowth(float growthBase, string name, List<string> errors)
    {
        if (!(growthBase > 0f) || float.IsInfinity(growthBase))
            errors.Add($"[GameData] BalanceDatabase: {name}는 0보다 큰 유한한 값이어야 합니다: {growthBase}");
    }

    // 흐름의 대기 시간(D24): 0 이상의 유한한 값. 0이면 그 대기가 없다.
    private static void RequireWait(double seconds, string name, List<string> errors)
    {
        if (!(seconds >= 0.0) || double.IsInfinity(seconds))
            errors.Add($"[GameData] BalanceDatabase: {name}는 0 이상이어야 합니다(0 = 대기 없음): {seconds}");
    }
}
