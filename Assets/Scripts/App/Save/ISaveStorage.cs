// 실행기(GameRunner)가 세이브를 넘기는 곳(docs/SERVER_DESIGN.md 8-20). 세이브는 서버에만 있고, 구현은 서버 세이브 저장소(ServerSaveStorage)
// 하나다. 조립 지점(GameInitializer)이 만들어 넘긴다. 정적 스위치는 두지 않는다(docs/COMBAT_ARCHITECTURE.md 12절 D46).
// 시작할 때의 세이브는 여기서 읽지 않는다: 조립 지점이 게임을 만들기 전에 서버에서 계정을 받는다(LoadAccount).
public interface ISaveStorage
{
    // 저장 계기(SaveRequested)의 진행도. 기다리지 않는다(올리기는 뒤에서, 결과는 저장소가 처리한다).
    void Save(PlayerSaveData data);

    // 뒤에서 할 일(올리기 보내기·응답 받기, 간격 올리기). 실행기가 프레임마다 명령 서비스 다음에 부른다.
    void Tick();

    // 일시정지·종료 직전: 마지막 진행도를 보내고 서버에 닿게 한다(Save 뒤에 부른다). 진행도를 바꾸지 않는다.
    void Flush();
}
