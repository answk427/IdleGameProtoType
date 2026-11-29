using System;
using System.Collections.Generic;

// 진행도의 장부(docs/SERVER_DESIGN.md 8-18, S1b): 세이브 하나가 데이터의 범위 안인지, 지금까지 "번" 골드·경험치가 얼마인지,
// 스테이지까지의 처치 하나가 줄 수 있는 가장 큰 보상이 얼마인지. 게임 규칙(업그레이드 비용, 필요 경험치, 처치 보상)을 그대로 쓰는
// 순수 함수라 게임 층에 둔다. 서버의 이상치 검사(FakeServer의 ProgressCheck)가 쓰고, 시험이 정상 플레이를 이것으로 잰다
// (GachaOdds처럼 서버와 클라이언트가 같은 계산).
public static class ProgressLedger
{
    // 최대 단계가 없는(0) 업그레이드의 검사 한도(안전 한도, 코드 정의). 위조된 큰 단계로 비용 합을 끝없이 세지 않는다.
    public const int UnlimitedUpgradeCheckLimit = 100_000;

    // 번 골드 = 지금 골드 + 산 업그레이드의 비용 합. 골드를 쓰는 곳은 업그레이드뿐이다(스킬 학습은 무료). 단계는 범위 검사를 지난 값이어야 한다.
    public static double EarnedGold(PlayerSaveData save, PlayerUpgradeDatabase upgrades)
    {
        if (save == null) throw new ArgumentNullException(nameof(save));
        if (upgrades == null) throw new ArgumentNullException(nameof(upgrades));

        double total = save.gold;
        foreach (UpgradeStatType type in UpgradeTypes)
            total += SpentOn(upgrades.Get(type), UpgradeLevelOf(save.stats, type));
        return total;
    }

    // 번 경험치 = 지난 레벨들의 필요 경험치 합 + 지금 경험치(레벨업이 그 레벨의 필요 경험치를 쓴다).
    public static double EarnedExp(PlayerSaveData save, PlayerStatDatabase levels)
    {
        if (save == null) throw new ArgumentNullException(nameof(save));
        if (levels == null) throw new ArgumentNullException(nameof(levels));

        double total = save.stats.currentExp;
        for (int level = 1; level < save.stats.level; level++) total += levels.GetRequiredExp(level);
        return total;
    }

    // upToStage 이하의 스테이지에서, 일반·보스 몬스터의 처치 보상 가운데 가장 큰 골드와 경험치(게임이 스폰할 때와 같은 계산).
    // 표에 있는 스테이지만 센다: upToStage가 아무리 커도(손상된 서버 DB의 기준 등) 비용은 표의 크기다.
    public static void MaxRewardPerKill(GameData data, int upToStage, out double gold, out int exp)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        gold = 0d;
        exp = 0;
        foreach (StageSpec spec in data.Stages)
        {
            if (spec.StageNumber > upToStage) continue;
            Consider(data, spec.NormalMonsterId, spec.StageNumber, isBoss: false, ref gold, ref exp);
            Consider(data, spec.BossMonsterId, spec.StageNumber, isBoss: true, ref gold, ref exp);
        }
    }

    // 세이브가 데이터의 범위 안인가. 형식(PlayerSaveFormat)을 지난 세이브를 받는다. 문제가 없으면 null.
    public static string FindRangeError(GameData data, PlayerSaveData save)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (save?.stats == null) return "세이브가 없음";
        PlayerStatsSaveData stats = save.stats;

        int maxLevel = data.PlayerStats.MaxLevel;
        if (stats.level < 1 || stats.level > maxLevel) return $"레벨 {stats.level}이(가) 1~{maxLevel} 밖";
        if (stats.currentExp < 0) return $"경험치 {stats.currentExp}이(가) 0보다 작음";
        if (!(save.gold >= 0d) || double.IsInfinity(save.gold)) return $"골드 {save.gold}이(가) 0 이상의 유한한 수가 아님";

        foreach (UpgradeStatType type in UpgradeTypes)
        {
            int level = UpgradeLevelOf(stats, type);
            PlayerUpgradeData row = data.Upgrades.Get(type);
            int limit = row == null ? 0 : row.MaxLevel > 0 ? row.MaxLevel : UnlimitedUpgradeCheckLimit;
            if (level < 0 || level > limit) return $"업그레이드 {type}의 단계 {level}이(가) 0~{limit} 밖";
        }

        var learned = new HashSet<int>();
        foreach (int id in stats.learnedSkillIds)
        {
            SkillData skill = FindSkill(data, id);
            if (skill == null) return $"배운 스킬 {id}이(가) 스킬 표에 없음";
            if (skill.RequiredLevel > stats.level) return $"스킬 {id}은(는) Lv.{skill.RequiredLevel}부터인데 레벨이 {stats.level}";
            if (!learned.Add(id)) return $"스킬 {id}을(를) 두 번 배움";
        }

        var equipped = new HashSet<int>();
        foreach (int id in stats.equippedSkillSlotIds)
        {
            if (id == PlayerStatsSaveData.EmptySlot) continue;
            if (!learned.Contains(id)) return $"장착한 스킬 {id}을(를) 배우지 않음";
            if (!equipped.Add(id)) return $"스킬 {id}을(를) 두 슬롯에 장착함";
        }

        if (data.Stage(save.currentStageNumber) == null) return $"스테이지 {save.currentStageNumber}이(가) 스테이지 표에 없음";
        return null;
    }

    // 업그레이드 종류 전부(세이브의 칸과 1:1, 시험이 enum 전부를 본다).
    public static readonly IReadOnlyList<UpgradeStatType> UpgradeTypes = (UpgradeStatType[])Enum.GetValues(typeof(UpgradeStatType));

    // 세이브에서 그 업그레이드의 단계(세이브의 칸). 업그레이드를 더하면 여기와 세이브 형식을 같이 고친다(CLAUDE.md "업그레이드 스탯을 더하려면").
    public static int UpgradeLevelOf(PlayerStatsSaveData stats, UpgradeStatType type)
    {
        switch (type)
        {
            case UpgradeStatType.Hp: return stats.hpUpgradeLevel;
            case UpgradeStatType.Attack: return stats.attackUpgradeLevel;
            case UpgradeStatType.AttackSpeed: return stats.attackSpeedUpgradeLevel;
            default: throw new ArgumentOutOfRangeException(nameof(type), type, "세이브에 칸이 없는 업그레이드");
        }
    }

    // 비용 합(0단계부터 level - 1단계까지). 합이 표현 범위를 넘으면 무한대(검사가 거절한다).
    private static double SpentOn(PlayerUpgradeData row, int level)
    {
        if (row == null || level <= 0) return 0d;
        double sum = 0d;
        for (int k = 0; k < level; k++)
        {
            sum += row.CostAt(k).ToDouble();
            if (double.IsInfinity(sum)) break;
        }
        return sum;
    }

    private static void Consider(GameData data, int monsterId, int stage, bool isBoss, ref double gold, ref int exp)
    {
        if (!data.TryGetMonster(monsterId, stage, isBoss, out CombatantSpec spec, out _)) return;
        gold = Math.Max(gold, spec.Reward.Gold.ToDouble());
        exp = Math.Max(exp, spec.Reward.Exp);
    }

    private static SkillData FindSkill(GameData data, int id)
    {
        foreach (SkillData row in data.SkillRows)
        {
            if (row != null && row.Id == id) return row;
        }
        return null;
    }
}
