using System.Collections;

// 저장 데이터를 "어디에" 두는지에 대한 추상화. 구현체는 로컬 파일(LocalFileSaveStorage)과 로컬 + 서버 사본(ServerSaveStorage,
// docs/SERVER_DESIGN.md 8-17)이다. 조립 지점(GameInitializer)이 고르고 실행기(GameRunner)는 넘겨받은 것을 쓴다.
// 정적 스위치(예전 SaveStorageProvider.Current)는 두지 않는다(정적 조회 없음, docs/COMBAT_ARCHITECTURE.md 12절 D46).
//
// Load()는 동기: GameInitializer가 그 자리에서 결과로 게임(Game.TryCreate)을 만들어야 하기 때문.
// Save()는 코루틴: 호출부가 결과를 기다리지 않는 fire-and-forget이라 네트워크 지연이
// 생겨도 문제없도록 미리 비동기 모양으로 잡아둔 것.
//
// 구현체가 지킬 규칙(CLAUDE.md "저장 시스템", docs/UI_DESIGN.md 10-8):
// - Load는 세이브가 없을 때만 신규 데이터를 준다. 읽을 수 없으면 실패 결과를 돌려주고(예외로 끊지 않는다) 아무것도 바꾸지 않는다.
//   실패의 Detail에는 파일 경로를 넣지 않는다(창에 보인다).
// - TryRecover는 실패한 Load 뒤에 사용자가 고른 것만 실행한다. 무엇을 바꾸기 전에 지금 세이브를 보관하고,
//   보관에 실패하면 아무것도 바꾸지 않는다. 보관한 것은 지우지 않는다.
// - TryArchive는 넘겨받은 진행도를 이유별 보관 폴더에 남기기만 한다(세이브 파일은 건드리지 않는다). 진행도를 서버의 세이브로 바꾸기 전에
//   부른다(되돌리기 docs/SERVER_DESIGN.md 8-18, 받기 8-19): 보관에 실패하면 바꾸지 않는다.
public interface ISaveStorage
{
    SaveLoadResult Load();

    // Retry는 아무것도 바꾸지 않고 true. 실패하면 false와 경로 없는 이유 한 줄.
    bool TryRecover(SaveRecovery recovery, out string error);

    IEnumerator Save(PlayerSaveData data);
    void Delete();

    // 실패하면 false와 경로 없는 이유 한 줄.
    bool TryArchive(PlayerSaveData data, SaveReplaceReason reason, out string error);

    // 뒤에서 할 일(서버 사본: 묶은 올리기 보내기·응답 받기). 실행기가 프레임마다 명령 서비스 다음에 부른다. 로컬 파일은 할 일이 없다.
    void Tick();

    // 기다리지 않고 지금 보낼 것은 보낸다(일시정지·종료의 즉시 저장 뒤). 응답은 기다리지 않는다. 로컬 파일은 할 일이 없다.
    void Flush();
}
