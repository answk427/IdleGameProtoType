using System;

// 서버 시각 추정(docs/SERVER_DESIGN.md 8-6): 마지막 응답의 서버 시각 + 그 뒤 흐른 실제 시간. 기기 시계를 쓰지 않는다(1장 규칙 3).
// 무료 보석의 남은 시간과 "받을 수 있음"(레드닷)이 쓴다. 응답을 한 번도 받지 않았으면 모른다(IsKnown = false).
// 응답이 오는 데 걸린 시간만큼 늦게 추정한다(서버가 판정하므로 일찍 "받을 수 있음"을 보여도 거절로 맞춰진다).
public sealed class ServerClock
{
    private readonly Func<double> realtime;
    private long serverTimeAtSync;
    private double realtimeAtSync;

    internal ServerClock(Func<double> realtime)
    {
        this.realtime = realtime ?? throw new ArgumentNullException(nameof(realtime));
    }

    public bool IsKnown { get; private set; }

    // 지금 서버 시각 추정(UTC, Unix 밀리초). 모르면 0.
    public long EstimateNowMilliseconds()
    {
        if (!IsKnown) return 0;
        double elapsed = Math.Max(0d, realtime() - realtimeAtSync);
        return serverTimeAtSync + (long)Math.Floor(elapsed * 1000d);
    }

    // readyAt까지 남은 시간(초, 0 이상). 서버 시각을 모르면 -1.
    public double SecondsUntil(long readyAtMilliseconds)
    {
        if (!IsKnown) return -1d;
        return Math.Max(0d, (readyAtMilliseconds - EstimateNowMilliseconds()) / 1000d);
    }

    internal void Sync(long serverTimeMilliseconds, double realtimeNow)
    {
        serverTimeAtSync = serverTimeMilliseconds;
        realtimeAtSync = realtimeNow;
        IsKnown = true;
    }
}
