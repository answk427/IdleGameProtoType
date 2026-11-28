using System;
using System.Collections.Generic;
using UnityEngine;

// 서버 명령의 시간 규칙(클라이언트 설정, docs/SERVER_DESIGN.md 8-6, 8-13). 값의 원천은 앱의 클라이언트 설정 에셋(ClientSettings의 통신 칸,
// docs/CONFIG_DESIGN.md)이고 조립 지점이 명령 서비스에 넘긴다. 엑셀이 아니다: 게임 밸런스가 아니라 통신 설정이다.
// Default는 시험과 새 설정의 출발점이다(3초, 자동 재시도 1번, 간격 0.5초). 게임이 쓰는 값은 에셋에 있다.
[Serializable]
public struct ServerCommandSettings
{
    [Tooltip("시도 하나의 제한 시간(초, 실제 시간)")]
    [SerializeField] private double attemptTimeoutSeconds;
    [Tooltip("응답이 없을 때 같은 요청 ID로 다시 보내는 횟수")]
    [SerializeField] private int autoRetries;
    [Tooltip("다시 보내기 전에 기다리는 시간(초)")]
    [SerializeField] private double retryIntervalSeconds;

    public ServerCommandSettings(double attemptTimeoutSeconds, int autoRetries, double retryIntervalSeconds)
    {
        this.attemptTimeoutSeconds = attemptTimeoutSeconds;
        this.autoRetries = autoRetries;
        this.retryIntervalSeconds = retryIntervalSeconds;
    }

    public static ServerCommandSettings Default => new ServerCommandSettings(3d, 1, 0.5d);

    public double AttemptTimeoutSeconds => attemptTimeoutSeconds;
    public int AutoRetries => autoRetries;
    public double RetryIntervalSeconds => retryIntervalSeconds;

    // 명령 하나가 결과를 낼 때까지의 최대 대기: (자동 재시도 + 1) × 제한 시간 + 재시도 간격의 합.
    // 입력 차단 경고(UI의 InputBlocker.WarningSeconds, 10초)보다 짧아야 한다(클라이언트 설정의 구성 검사가 본다. 게임 층은 그 값을 모르고 받는다).
    public double MaxWaitSeconds => (autoRetries + 1) * attemptTimeoutSeconds + autoRetries * retryIntervalSeconds;

    public void CollectErrors(List<string> errors, double mustFinishBeforeSeconds)
    {
        if (!(attemptTimeoutSeconds > 0d) || double.IsInfinity(attemptTimeoutSeconds))
            errors.Add($"[ServerCommands] 시도 제한 시간 {attemptTimeoutSeconds}초는 0보다 큰 유한한 수여야 합니다.");
        if (autoRetries < 0) errors.Add($"[ServerCommands] 자동 재시도 {autoRetries}번은 0 이상이어야 합니다.");
        if (!(retryIntervalSeconds >= 0d) || double.IsInfinity(retryIntervalSeconds))
            errors.Add($"[ServerCommands] 재시도 간격 {retryIntervalSeconds}초는 0 이상의 유한한 수여야 합니다.");
        else if (!(MaxWaitSeconds < mustFinishBeforeSeconds))
            errors.Add($"[ServerCommands] 명령 하나의 최대 대기 {MaxWaitSeconds}초가 입력 차단 경고 {mustFinishBeforeSeconds}초보다 짧아야 합니다.");
    }
}
