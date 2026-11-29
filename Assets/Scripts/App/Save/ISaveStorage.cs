using System.Collections;

// 저장 데이터를 "어디에" 두는지에 대한 추상화. 로컬 파일/서버 등 백엔드를 갈아끼울 때
// 이 인터페이스 구현체를 새로 만들고 조립 지점(GameInitializer)에서 만드는 한 줄만 바꾼다. 실행기(GameRunner)는 넘겨받은 것을 쓴다.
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
public interface ISaveStorage
{
    SaveLoadResult Load();

    // Retry는 아무것도 바꾸지 않고 true. 실패하면 false와 경로 없는 이유 한 줄.
    bool TryRecover(SaveRecovery recovery, out string error);

    IEnumerator Save(PlayerSaveData data);
    void Delete();
}
