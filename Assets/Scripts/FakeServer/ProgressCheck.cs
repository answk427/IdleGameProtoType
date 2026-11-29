using System;

// 진행도 이상치 검사의 규칙 값(엑셀의 서버 전용 표 ServerRuleDatabase, docs/SERVER_DESIGN.md 8-18). 클라이언트는 읽지 않는다.
public readonly struct ProgressCheckRules
{
    public readonly double MaxKillsPerSecond; // 아무리 빨라도 초당 이만큼만 처치한다고 본다(0보다 큼)
    public readonly double SlackSeconds;      // 경과 시간에 더하는 여유(늦게 도착한 올리기, 재시도 대기. 0 이상)

    public ProgressCheckRules(double maxKillsPerSecond, double slackSeconds)
    {
        if (!(maxKillsPerSecond > 0d) || double.IsInfinity(maxKillsPerSecond))
            throw new ArgumentOutOfRangeException(nameof(maxKillsPerSecond), maxKillsPerSecond, "초당 처치 상한은 0보다 큰 유한한 수여야 합니다.");
        if (!(slackSeconds >= 0d) || double.IsInfinity(slackSeconds))
            throw new ArgumentOutOfRangeException(nameof(slackSeconds), slackSeconds, "여유 시간은 0 이상의 유한한 수여야 합니다.");
        MaxKillsPerSecond = maxKillsPerSecond;
        SlackSeconds = slackSeconds;
    }

    public static ProgressCheckRules From(ServerRuleData row) =>
        new ProgressCheckRules(row.MaxKillsPerSecond, row.UploadSlackSeconds);
}

// 진행도 이상치 검사(docs/SERVER_DESIGN.md 2장, 8-18). 가짜 서버가 세이브를 받기 전에 본다. "말이 안 되는 값"만 거른다(완벽한 차단이 아니다).
//
// - 범위: 세이브가 데이터 안인가(ProgressLedger.FindRangeError: 레벨, 업그레이드 단계, 스킬, 장착, 스테이지).
// - 증가 상한: 번 골드·번 경험치(ProgressLedger) 각각이 기준 + 초당 처치 상한 × (기준 뒤 경과한 서버 시간 + 여유) × 처치 하나의 최대 보상을
//   넘지 않는가. 처치 하나의 최대 보상은 지금까지 닿은 가장 높은 스테이지까지의 일반·보스 몬스터 보상 중 가장 큰 값이다.
// - 기준 = 받은 세이브 가운데 가장 높았던 번 골드와 그 서버 시각, 가장 높았던 번 경험치와 그 시각, 닿은 가장 높은 스테이지. 받을 때 더 높아진 것만
//   올린다. 감소(새로 시작, 백업 복구)는 받되 기준은 내려가지 않는다: 늦게 도착한 옛 세이브가 기준을 끌어내려 다음 세이브가 거절되는 일이 없다.
//   리셋 뒤에 다시 쌓아도 상한은 기준 뒤 흐른 시간만큼 커져 있으므로 막지 않는다.
// - 기준이 없으면(처음, 서버 초기화 뒤) 범위만 보고 받는다: 서버가 생기기 전의 진행도가 있다(알려진 한계).
public sealed class ProgressCheck
{
    private readonly GameData data;
    private readonly ProgressCheckRules rules;

    public ProgressCheck(GameData data, ProgressCheckRules rules)
    {
        this.data = data ?? throw new ArgumentNullException(nameof(data));
        this.rules = rules;
    }

    public ProgressCheckRules Rules => rules;

    // 받으면 null, 아니면 거절 이유(로그용 한 줄). now: 서버 시각(UTC, Unix 밀리초).
    public string FindRejection(FakeServerCheckBase checkBase, PlayerSaveData save, long now)
    {
        string range = ProgressLedger.FindRangeError(data, save);
        if (range != null) return range;
        if (checkBase == null || !checkBase.hasBase) return null;

        ProgressLedger.MaxRewardPerKill(data, Math.Max(checkBase.maxStage, save.currentStageNumber), out double goldPerKill, out int expPerKill);

        double gold = ProgressLedger.EarnedGold(save, data.Upgrades);
        double allowedGold = checkBase.maxEarnedGold + KillsSince(checkBase.maxEarnedGoldAt, now) * goldPerKill;
        if (!(gold <= allowedGold))
            return $"번 골드 {gold:R}이(가) 상한 {allowedGold:R}을(를) 넘음(기준 {checkBase.maxEarnedGold:R}, {Elapsed(checkBase.maxEarnedGoldAt, now):0.#}초 전)";

        double exp = ProgressLedger.EarnedExp(save, data.PlayerStats);
        double allowedExp = checkBase.maxEarnedExp + KillsSince(checkBase.maxEarnedExpAt, now) * expPerKill;
        if (!(exp <= allowedExp))
            return $"번 경험치 {exp:R}이(가) 상한 {allowedExp:R}을(를) 넘음(기준 {checkBase.maxEarnedExp:R}, {Elapsed(checkBase.maxEarnedExpAt, now):0.#}초 전)";

        return null;
    }

    // 범위 검사만(관리 명령이 기준을 올리기 전에 본다). 문제가 없으면 null.
    public string FindRangeError(PlayerSaveData save) => ProgressLedger.FindRangeError(data, save);

    // 받은 세이브로 올린 기준(넘긴 기준은 바꾸지 않는다). 더 높아진 것만 그 시각으로 올린다. 개발자 도구의 관리 명령도 이것으로 올린다.
    public FakeServerCheckBase Raise(FakeServerCheckBase current, PlayerSaveData save, long now)
    {
        FakeServerCheckBase next = current != null ? current.Clone() : new FakeServerCheckBase();
        double gold = ProgressLedger.EarnedGold(save, data.Upgrades);
        double exp = ProgressLedger.EarnedExp(save, data.PlayerStats);

        if (!next.hasBase || gold > next.maxEarnedGold)
        {
            next.maxEarnedGold = gold;
            next.maxEarnedGoldAt = now;
        }
        if (!next.hasBase || exp > next.maxEarnedExp)
        {
            next.maxEarnedExp = exp;
            next.maxEarnedExpAt = now;
        }
        next.maxStage = next.hasBase ? Math.Max(next.maxStage, save.currentStageNumber) : save.currentStageNumber;
        next.hasBase = true;
        return next;
    }

    // 기준 뒤 처치할 수 있었던 수(초당 상한 × (경과 + 여유)). 서버 시각이 거꾸로 갔으면 경과는 0이다.
    private double KillsSince(long at, long now) => rules.MaxKillsPerSecond * (Elapsed(at, now) + rules.SlackSeconds);

    private static double Elapsed(long at, long now) => Math.Max(0d, (now - at) / 1000d);
}
