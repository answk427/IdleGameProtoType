using System.Collections.Generic;

// 데이터 한 벌(GameTables)의 데이터 규칙 전부: 표마다의 행·값 검사와 표 사이의 참조(docs/COMBAT_ARCHITECTURE.md 8-7, 12절 D46).
// 에셋(프리팹 컴포넌트, 행동 시간표, 파티클)은 보지 않는다. 그래서 게임 층에 있고, 에디터 검사(GameDataValidator: 에디터가 열릴 때,
// 빌드 직전)와 테스트가 같은 규칙을 쓴다. 비어 있으면 정상.
public static class GameDataChecks
{
    public static List<string> Validate(GameTables tables)
    {
        var errors = new List<string>();
        if (tables == null)
        {
            errors.Add("[GameData] 데이터 한 벌이 없습니다.");
            return errors;
        }

        errors.AddRange(PlayerStatDatabase.Validate(tables.PlayerStats));
        errors.AddRange(MonsterDatabase.Validate(tables.Monsters, tables.Skills));
        errors.AddRange(CharacterDatabase.Validate(tables.Characters));
        errors.AddRange(StageDatabase.Validate(tables.Stages, tables.Monsters));
        errors.AddRange(SkillDatabase.Validate(tables.Skills));
        errors.AddRange(ContentUnlockDatabase.Validate(tables.Unlocks, tables.PlayerStats != null ? tables.PlayerStats.MaxLevel : 0,
            stage => tables.Stages != null && tables.Stages.GetByNumber(stage) != null));
        errors.AddRange(EquipmentDatabase.Validate(tables.Equipment));
        errors.AddRange(GachaDatabase.Validate(tables.Gacha));
        ValidateFlowTimings(tables.Balance, errors);
        return errors;
    }

    // 판정 몸의 반너비(데이터, D50): 0보다 큰 유한한 값. 교전·대상·범위의 표면 거리가 이것으로 정해진다.
    internal static void RequireHalfWidth(float halfWidth, string where, List<string> errors)
    {
        if (!(halfWidth > 0f) || float.IsInfinity(halfWidth))
            errors.Add($"{where}: halfWidth(판정 몸의 반너비)는 0보다 커야 합니다: {halfWidth}");
    }

    // 흐름의 대기 시간(D24): 0 이상의 유한한 값. 0이면 그 대기가 없다.
    private static void ValidateFlowTimings(BalanceConfig balance, List<string> errors)
    {
        if (balance == null)
        {
            errors.Add("[GameData] BalanceConfig가 없습니다(흐름 시간과 성장 곡선).");
            return;
        }

        RequireWait(balance.encounterClearDelay, "encounterClearDelay", errors);
        RequireWait(balance.bossIntroDelay, "bossIntroDelay", errors);
        RequireWait(balance.transitionDuration, "transitionDuration", errors);
    }

    private static void RequireWait(double seconds, string name, List<string> errors)
    {
        if (!(seconds >= 0.0) || double.IsInfinity(seconds))
            errors.Add($"[GameData] BalanceConfig: {name}는 0 이상이어야 합니다(0 = 대기 없음): {seconds}");
    }
}
