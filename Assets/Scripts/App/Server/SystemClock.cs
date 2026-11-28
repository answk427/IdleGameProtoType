using System;

// 실제 시각(UTC)의 앱 쪽 구현(IClock, docs/SERVER_DESIGN.md 1장 규칙 3). 조립 지점이 만들어 가짜 서버에 넘긴다.
// 진짜 서버라면 서버의 시계다. 클라이언트 쪽 코드는 서버 시각을 응답에서 추정한다(ServerClock).
public sealed class SystemClock : IClock
{
    public long UtcNowMilliseconds => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
