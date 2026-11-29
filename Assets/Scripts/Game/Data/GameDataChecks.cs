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
        errors.AddRange(PlayerUpgradeDatabase.Validate(tables.Upgrades));
        errors.AddRange(MonsterDatabase.Validate(tables.Monsters, tables.Skills));
        errors.AddRange(CharacterDatabase.Validate(tables.Characters));
        errors.AddRange(StageDatabase.Validate(tables.Stages, tables.Monsters));
        errors.AddRange(SkillDatabase.Validate(tables.Skills));
        errors.AddRange(ContentUnlockDatabase.Validate(tables.Unlocks, tables.PlayerStats != null ? tables.PlayerStats.MaxLevel : 0,
            stage => tables.Stages != null && tables.Stages.GetByNumber(stage) != null));
        errors.AddRange(EquipmentDatabase.Validate(tables.Equipment));
        errors.AddRange(GachaDatabase.Validate(tables.Gacha));
        errors.AddRange(BalanceDatabase.Validate(tables.Balance)); // 성장 곡선, 흐름 시간, 공격 간격 하한
        errors.AddRange(ServerRuleDatabase.Validate(tables.ServerRules)); // 서버 전용: 처음 지급 보석, 무료 보석
        errors.AddRange(TextDatabase.Validate(tables.Texts, tables.Skills, tables.Equipment, tables.Gacha)); // 화면 글과 데이터 이름
        return errors;
    }

    // 판정 몸의 반너비(데이터, D50): 0보다 큰 유한한 값. 교전·대상·범위의 표면 거리가 이것으로 정해진다.
    internal static void RequireHalfWidth(float halfWidth, string where, List<string> errors)
    {
        if (!(halfWidth > 0f) || float.IsInfinity(halfWidth))
            errors.Add($"{where}: halfWidth(판정 몸의 반너비)는 0보다 커야 합니다: {halfWidth}");
    }
}
