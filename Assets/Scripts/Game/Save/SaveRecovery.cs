// 세이브를 지키려고 게임 시작을 멈춘 이유(docs/UI_DESIGN.md 10-8). 앞의 넷은 저장소(ISaveStorage.Load)가,
// StageMissing은 게임 생성(Game.TryCreate)이 낸다. 저장하지 않는 값이다.
public enum SaveProblem
{
    Corrupt,      // 원본을 해석할 수 없거나 그 버전의 모양이 아니다
    BackupOnly,   // 원본은 없고 직전 정상본(.bak)만 있다(교체 도중 끊겼거나 원본만 지워졌다)
    TooNew,       // 이 게임보다 새 형식이다(앱을 업데이트하면 읽힌다)
    ReadFailed,   // 입출력 오류(권한, 다른 프로그램이 잠금 등). 일시적일 수 있다
    StageMissing, // 세이브는 읽혔지만 저장된 스테이지가 게임 데이터에 없다(데이터 쪽 오류)
}

// 세이브 오류 창에서 고를 수 있는 것. 무엇을 고를 수 있는지는 저장소가 정하고, 창은 사용자가 고른 것을 결과로 돌려주며,
// 조립 지점이 저장소에 실행시킨다(ISaveStorage.TryRecover). 게임 종료는 창이 직접 하므로 여기에 없다.
public enum SaveRecovery
{
    RestoreBackup, // 직전 정상본(.bak)으로 되돌린다
    StartFresh,    // 새로 시작한다(지금 세이브는 보관 폴더에 남는다)
    Retry,         // 아무것도 바꾸지 않고 다시 읽는다
}
