// 실제 시각(벽시계)의 유일한 입구(docs/SERVER_DESIGN.md 1장 규칙 3, 8-10). 실제 시각이 필요한 코드는 이것을 받는다.
// 기기 시계는 사용자가 바꿀 수 있으므로 시간 기반 보상의 판정은 서버 쪽 시각을 쓴다(가짜 서버가 이것을 받는다).
// 구현은 앱(SystemClock, UTC)과 시험(가짜 시계)에 있다.
//
// 전투 시간(SimClock, 고정 단계)과 통신의 경과 시간(단조, 앱이 주입하는 실제 시간)은 이것이 아니다.
public interface IClock
{
    // 지금 UTC 시각, Unix 밀리초.
    long UtcNowMilliseconds { get; }
}
