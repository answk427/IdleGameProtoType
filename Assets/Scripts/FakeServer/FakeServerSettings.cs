using System;
using System.Collections.Generic;
using UnityEngine;

// 가짜 서버의 설정 에셋(docs/SERVER_DESIGN.md 8-3, 8-5). 조립 지점(GameInitializer)이 씬 참조로 받는다.
// 엑셀이 아니다: 진짜 서버라면 서버의 설정이고, 클라이언트는 이 값을 읽지 않고 응답으로 받는다(구조 점검 A6의 "엑셀" 규칙 밖).
// 통신 흉내는 릴리스 기본값이다(지연만, 유실 0). 개발자 도구가 실행 중에 바꾸는 것은 서버 객체의 값이고 이 에셋은 그대로다.
[CreateAssetMenu(fileName = "FakeServerSettings", menuName = "Data/Fake Server Settings")]
public sealed class FakeServerSettings : ScriptableObject
{
    [Header("계정 규칙")]
    [Tooltip("계정을 처음 만들 때 주는 보석")]
    [SerializeField] private long initialGems = 3000;
    [Tooltip("무료 보석 한 번의 양")]
    [SerializeField] private long freeGemAmount = 300;
    [Tooltip("무료 보석을 다시 받기까지의 간격(초, 서버 시각)")]
    [SerializeField] private long freeGemIntervalSeconds = 3600;

    [Header("통신 흉내(릴리스 기본값)")]
    [Tooltip("왕복 지연(초). 요청은 보낸 시각 + 절반에 처리되고 응답은 보낸 시각 + 지연에 도착한다")]
    [SerializeField] private double latencySeconds = 0.5;
    [Tooltip("요청이 서버에 닿지 않을 확률(0~1)")]
    [Range(0f, 1f)] [SerializeField] private float requestLossRate;
    [Tooltip("처리는 했는데 응답이 사라질 확률(0~1). 요청 ID가 막는 사고")]
    [Range(0f, 1f)] [SerializeField] private float responseLossRate;

    public FakeServerRules Rules => new FakeServerRules(initialGems, freeGemAmount, freeGemIntervalSeconds * 1000L);
    public NetworkSimulation Network => new NetworkSimulation(latencySeconds, requestLossRate, responseLossRate, offline: false);

    // 씬 구성 검사(빌드 전, 시작할 때)가 부른다.
    public void CollectErrors(List<string> errors)
    {
        Rules.CollectErrors(errors);
        Network.CollectErrors(errors);
    }
}

// 계정 규칙(진짜 서버라면 서버의 설정).
public readonly struct FakeServerRules
{
    public readonly long InitialGems;
    public readonly long FreeGemAmount;
    public readonly long FreeGemIntervalMilliseconds;

    public FakeServerRules(long initialGems, long freeGemAmount, long freeGemIntervalMilliseconds)
    {
        InitialGems = initialGems;
        FreeGemAmount = freeGemAmount;
        FreeGemIntervalMilliseconds = freeGemIntervalMilliseconds;
    }

    public void CollectErrors(List<string> errors)
    {
        if (InitialGems < 0) errors.Add($"[FakeServer] 처음 지급 보석 {InitialGems}은(는) 0 이상이어야 합니다.");
        if (FreeGemAmount < 0) errors.Add($"[FakeServer] 무료 보석 양 {FreeGemAmount}은(는) 0 이상이어야 합니다.");
        if (FreeGemIntervalMilliseconds < 0) errors.Add($"[FakeServer] 무료 보석 간격 {FreeGemIntervalMilliseconds}ms는 0 이상이어야 합니다.");
    }
}

// 통신 흉내(8-5). 개발자 도구가 실행 중에 바꾼다(FakeGameServer.Network).
public readonly struct NetworkSimulation : IEquatable<NetworkSimulation>
{
    public readonly double LatencySeconds;   // 왕복
    public readonly double RequestLossRate;  // 0~1
    public readonly double ResponseLossRate; // 0~1
    public readonly bool Offline;            // 보내면 바로(다음 Pump에) 연결 실패

    public NetworkSimulation(double latencySeconds, double requestLossRate, double responseLossRate, bool offline)
    {
        LatencySeconds = latencySeconds;
        RequestLossRate = requestLossRate;
        ResponseLossRate = responseLossRate;
        Offline = offline;
    }

    public NetworkSimulation WithLatency(double seconds) => new NetworkSimulation(seconds, RequestLossRate, ResponseLossRate, Offline);
    public NetworkSimulation WithRequestLoss(double rate) => new NetworkSimulation(LatencySeconds, rate, ResponseLossRate, Offline);
    public NetworkSimulation WithResponseLoss(double rate) => new NetworkSimulation(LatencySeconds, RequestLossRate, rate, Offline);
    public NetworkSimulation WithOffline(bool offline) => new NetworkSimulation(LatencySeconds, RequestLossRate, ResponseLossRate, offline);

    public void CollectErrors(List<string> errors)
    {
        if (double.IsNaN(LatencySeconds) || double.IsInfinity(LatencySeconds) || LatencySeconds < 0d)
            errors.Add($"[FakeServer] 지연 {LatencySeconds}초는 0 이상의 유한한 수여야 합니다.");
        if (!(RequestLossRate >= 0d && RequestLossRate <= 1d)) errors.Add($"[FakeServer] 요청 유실률 {RequestLossRate}은(는) 0~1이어야 합니다.");
        if (!(ResponseLossRate >= 0d && ResponseLossRate <= 1d)) errors.Add($"[FakeServer] 응답 유실률 {ResponseLossRate}은(는) 0~1이어야 합니다.");
    }

    public bool Equals(NetworkSimulation other) =>
        LatencySeconds.Equals(other.LatencySeconds) && RequestLossRate.Equals(other.RequestLossRate) &&
        ResponseLossRate.Equals(other.ResponseLossRate) && Offline == other.Offline;
    public override bool Equals(object obj) => obj is NetworkSimulation other && Equals(other);
    public override int GetHashCode() => LatencySeconds.GetHashCode() ^ (RequestLossRate.GetHashCode() * 31) ^ (ResponseLossRate.GetHashCode() * 17) ^ (Offline ? 1 : 0);
    public override string ToString() => Offline ? "오프라인" : $"지연 {LatencySeconds:0.##}초 · 요청 유실 {RequestLossRate:P0} · 응답 유실 {ResponseLossRate:P0}";
}
