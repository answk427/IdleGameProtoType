// 게임 시작을 멈춘 이유(docs/UI_DESIGN.md 10-8, docs/SERVER_DESIGN.md 8-20). 세이브는 서버에만 있다. 저장하지 않는 값이다.
//   서버에 닿지 못함: ServerOffline, ServerTimeout, ServerUnavailable(조립 지점의 계정 받기가 낸다)
//   서버의 세이브를 쓸 수 없음: Corrupt, TooNew(계정 받기의 세이브 읽기), StageMissing(게임 생성 Game.TryCreate)
//   기기에 남은 옛 세이브 파일을 읽지 못함(입출력 오류, 옮기기 전): ReadFailed
//   실행 중(docs/SERVER_DESIGN.md 8-21): 서버에 닿지 못함(위의 셋, SaveErrorPhase.Running), 올리기를 멈춤(SyncStopped)
// enum 번호는 저장하지 않는다(창의 인자일 뿐이다).
public enum SaveProblem
{
    Corrupt,           // 서버의 세이브를 해석할 수 없거나 그 버전의 모양이 아니다
    TooNew,            // 이 게임보다 새 형식이다(앱을 업데이트하면 읽힌다)
    ReadFailed,        // 옛 세이브 파일의 입출력 오류(권한, 다른 프로그램이 잠금 등). 일시적일 수 있다
    StageMissing,      // 세이브는 읽혔지만 저장된 스테이지가 게임 데이터에 없다(데이터 쪽 오류)
    ServerOffline,     // 서버에 연결하지 못함
    ServerTimeout,     // 서버가 응답하지 않음
    ServerUnavailable, // 서버가 요청을 받지 않음(점검, 고장)
    SyncStopped,       // 실행 중에 서버와 진행도를 맞추지 못해 올리기를 멈췄다(다시 접속해야 한다)
}

// 언제 멈췄나(글이 다르다: 시작하지 않았다 / 게임을 멈췄다).
public enum SaveErrorPhase
{
    Start,   // 게임을 시작하기 전(계정 받기, 게임 생성)
    Running, // 게임을 하는 중(올리기가 실패함)
}

// 시작 오류 창에서 고를 수 있는 것. 무엇을 고를 수 있는지는 부르는 쪽(조립 지점, SaveSyncGuard)이 정하고, 창은 사용자가 고른 것을 결과로 돌려준다.
// 게임 종료는 창이 직접 하므로 여기에 없다. 세이브가 서버에만 있어 기기에서 고칠 것(백업으로 복구, 새로 시작)이 없다(8-20).
public enum SaveRecovery
{
    Retry,     // 아무것도 바꾸지 않고 서버에 다시 시도한다(시작: 계정 받기, 실행 중: 올리기)
    Reconnect, // 세션을 다시 시작한다(서버에서 다시 받는다, 8-21). 서버가 받지 못한 이 기기의 진행도는 잃는다
}
