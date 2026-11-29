using System.Collections.Generic;
using UnityEngine;

// 서버 규칙 표(엑셀 ServerRuleDatabase 시트 → 이 에셋). 행은 설정 하나(id 1)뿐이다. 서버 전용(ServerRuleData 주석).
[CreateAssetMenu(fileName = "ServerRuleDatabase", menuName = "Data/Server Rule Database")]
public class ServerRuleDatabase : SettingsTable<ServerRuleData>
{
    // 서버는 간격을 밀리초로 센다(서버 시각, Unix 밀리초). 초 × 1000이 long을 넘지 않아야 한다.
    public const long MaxFreeGemIntervalSeconds = long.MaxValue / 1000;

    // 데이터 검사(에디터가 열릴 때, 빌드 직전): 행이 설정 하나(id 1)뿐이고 값이 쓸 수 있는 범위인지. 비어 있으면 정상.
    public static List<string> Validate(ServerRuleDatabase table)
    {
        var errors = new List<string>();
        if (table == null)
        {
            errors.Add("[GameData] ServerRuleDatabase가 없습니다(처음 지급 보석, 무료 보석).");
            return errors;
        }
        if (!table.CollectSettingsRowErrors(nameof(ServerRuleDatabase), errors)) return errors;

        ServerRuleData s = table.Settings;
        if (s.InitialGems < 0) errors.Add($"[GameData] ServerRuleDatabase: initialGems(처음 지급 보석)는 0 이상이어야 합니다: {s.InitialGems}");
        if (s.FreeGemAmount < 0) errors.Add($"[GameData] ServerRuleDatabase: freeGemAmount(무료 보석 양)는 0 이상이어야 합니다: {s.FreeGemAmount}");
        if (s.FreeGemIntervalSeconds < 0 || s.FreeGemIntervalSeconds > MaxFreeGemIntervalSeconds)
            errors.Add($"[GameData] ServerRuleDatabase: freeGemIntervalSeconds(무료 보석 간격, 초)는 0~{MaxFreeGemIntervalSeconds}이어야 합니다(서버는 밀리초로 센다): {s.FreeGemIntervalSeconds}");
        if (!(s.MaxKillsPerSecond > 0f) || float.IsInfinity(s.MaxKillsPerSecond))
            errors.Add($"[GameData] ServerRuleDatabase: maxKillsPerSecond(초당 처치 상한)는 0보다 큰 유한한 수여야 합니다: {s.MaxKillsPerSecond}");
        if (!(s.UploadSlackSeconds >= 0f) || float.IsInfinity(s.UploadSlackSeconds))
            errors.Add($"[GameData] ServerRuleDatabase: uploadSlackSeconds(올리기 여유, 초)는 0 이상의 유한한 수여야 합니다: {s.UploadSlackSeconds}");
        return errors;
    }
}
