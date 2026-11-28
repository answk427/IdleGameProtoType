using System.Runtime.CompilerServices;

// 게임 계층의 내부(적 풀 장부, 플레이어 전투원, 진행도의 검사 없는 쓰기)는 테스트만 본다(docs/COMBAT_ARCHITECTURE.md 13-6).
[assembly: InternalsVisibleTo("IdleGameProtoType.EditModeTests")]

// 개발자 도구(에디터·개발 빌드에만 있다, docs/DEV_TOOLS.md)의 "더하기"(골드, 경험치)는 게임의 보상 경로
// GameSession.GrantReward를 그대로 쓴다. 그 함수는 internal이라(UI가 골드를 만들 수 없게) 도구에 친구 접근을 준다.
// 도구가 쓰는 게임 층의 internal 멤버는 그 하나뿐이어야 한다: ArchitectureTests가 도구의 IL을 읽어 확인한다.
// 게임 코드는 도구를 부르지 않는다(릴리스 빌드에는 그 어셈블리가 없다).
[assembly: InternalsVisibleTo("IdleGameProtoType.DevTools")]
