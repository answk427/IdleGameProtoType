using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using UnityEngine;

// 시험용 데이터 표: 업그레이드 표와 밸런스 설정(구조 점검 A6). 데이터 행은 setter가 비공개라 엑셀 변환과 같은 JSON으로 만든다.
// 값을 주지 않으면 옛 설정 에셋(PlayerUpgradeConfig, BalanceConfig)의 기본값이다. 엑셀의 지금 값과도 같다(업그레이드 최대 단계만 다르다: 여기는 0 = 제한 없음).
// 만든 표는 시험이 DestroyImmediate로 지운다.
public static class TestTables
{
    public static readonly (float amount, int baseCost, float multiplier) DefaultHp = (20f, 50, 1.15f);
    public static readonly (float amount, int baseCost, float multiplier) DefaultAttack = (3f, 80, 1.18f);
    public static readonly (float amount, int baseCost, float multiplier) DefaultAttackSpeed = (0.02f, 80, 1.18f);

    // 업그레이드 표. 종류마다 (한 단계의 양, 기본 비용, 비용 배율), 최대 단계는 공통(0 = 제한 없음).
    public static PlayerUpgradeDatabase Upgrades(
        (float amount, int baseCost, float multiplier)? hp = null,
        (float amount, int baseCost, float multiplier)? attack = null,
        (float amount, int baseCost, float multiplier)? attackSpeed = null,
        int maxLevel = 0)
    {
        var table = ScriptableObject.CreateInstance<PlayerUpgradeDatabase>();
        var h = hp ?? DefaultHp;
        var a = attack ?? DefaultAttack;
        var s = attackSpeed ?? DefaultAttackSpeed;
        table.ReplaceRows(new[]
        {
            UpgradeRow(UpgradeStatType.Hp, h.amount, h.baseCost, h.multiplier, maxLevel),
            UpgradeRow(UpgradeStatType.Attack, a.amount, a.baseCost, a.multiplier, maxLevel),
            UpgradeRow(UpgradeStatType.AttackSpeed, s.amount, s.baseCost, s.multiplier, maxLevel),
        });
        return table;
    }

    // 모든 행의 최대 단계를 바꾼다(다른 값은 그대로). 행을 바꾸는 길은 ReplaceRows 하나다.
    public static void SetMaxLevel(PlayerUpgradeDatabase table, int maxLevel)
    {
        var rows = new List<PlayerUpgradeData>();
        foreach (PlayerUpgradeData r in table.Entries) rows.Add(UpgradeRow(r.Stat, r.AmountPerLevel, r.BaseCost, r.CostMultiplier, maxLevel));
        table.ReplaceRows(rows);
    }

    public static PlayerUpgradeData UpgradeRow(UpgradeStatType stat, float amount, int baseCost, float multiplier, int maxLevel = 0) =>
        JsonConvert.DeserializeObject<PlayerUpgradeData>(
            $"{{\"stat\":{(int)stat},\"amountPerLevel\":{F(amount)},\"baseCost\":{baseCost},\"costMultiplier\":{F(multiplier)},\"maxLevel\":{maxLevel}}}");

    // 밸런스 설정 표(설정 행 하나, id 1).
    public static BalanceDatabase Balance(float minAttackInterval = 0.1f, float hpGrowth = 1.15f, float damageGrowth = 1.1f, float goldGrowth = 1.05f,
        double encounterClearDelay = 0.5, double bossIntroDelay = 1.0, double transitionDuration = 1.0, int id = SettingsRow.Id)
    {
        var table = ScriptableObject.CreateInstance<BalanceDatabase>();
        table.ReplaceRows(new[] { BalanceRow(minAttackInterval, hpGrowth, damageGrowth, goldGrowth, encounterClearDelay, bossIntroDelay, transitionDuration, id) });
        return table;
    }

    public static BalanceData BalanceRow(float minAttackInterval = 0.1f, float hpGrowth = 1.15f, float damageGrowth = 1.1f, float goldGrowth = 1.05f,
        double encounterClearDelay = 0.5, double bossIntroDelay = 1.0, double transitionDuration = 1.0, int id = SettingsRow.Id) =>
        JsonConvert.DeserializeObject<BalanceData>(
            $"{{\"id\":{id},\"hpGrowthBase\":{F(hpGrowth)},\"damageGrowthBase\":{F(damageGrowth)},\"goldGrowthBase\":{F(goldGrowth)}," +
            $"\"encounterClearDelay\":{D(encounterClearDelay)},\"bossIntroDelay\":{D(bossIntroDelay)},\"transitionDuration\":{D(transitionDuration)}," +
            $"\"minAttackInterval\":{F(minAttackInterval)}}}");

    // 서버 규칙 표(서버 전용 설정 행 하나, id 1). 기본값은 엑셀의 지금 값(처음 3000, 무료 300 / 1시간)이다.
    public static ServerRuleDatabase ServerRules(long initialGems = 3000, long freeGemAmount = 300, long freeGemIntervalSeconds = 3600, int id = SettingsRow.Id)
    {
        var table = ScriptableObject.CreateInstance<ServerRuleDatabase>();
        table.ReplaceRows(new[] { ServerRuleRow(initialGems, freeGemAmount, freeGemIntervalSeconds, id) });
        return table;
    }

    // 진행도 검사의 값(초당 처치 상한, 올리기 여유)도 엑셀의 지금 값이 기본이다(docs/SERVER_DESIGN.md 8-18).
    public static ServerRuleData ServerRuleRow(long initialGems = 3000, long freeGemAmount = 300, long freeGemIntervalSeconds = 3600, int id = SettingsRow.Id,
        float maxKillsPerSecond = 10f, float uploadSlackSeconds = 30f) =>
        JsonConvert.DeserializeObject<ServerRuleData>(
            $"{{\"id\":{id},\"initialGems\":{initialGems},\"freeGemAmount\":{freeGemAmount},\"freeGemIntervalSeconds\":{freeGemIntervalSeconds}," +
            $"\"maxKillsPerSecond\":{F(maxKillsPerSecond)},\"uploadSlackSeconds\":{F(uploadSlackSeconds)}}}");

    // JSON 숫자(무한대·NaN은 JSON에 없어서 Newtonsoft가 받는 글자로 쓴다).
    private static string F(float v) => float.IsNaN(v) || float.IsInfinity(v) ? $"\"{v.ToString(CultureInfo.InvariantCulture)}\"" : v.ToString("R", CultureInfo.InvariantCulture);
    private static string D(double v) => double.IsNaN(v) || double.IsInfinity(v) ? $"\"{v.ToString(CultureInfo.InvariantCulture)}\"" : v.ToString("R", CultureInfo.InvariantCulture);
}
