using System;

// 서버 접점(docs/SERVER_DESIGN.md 8-5). 진짜 서버로 바꿀 때 이 접점의 구현만 바뀐다(조립 지점의 한 줄).
// 지금 구현은 가짜 서버(FakeServer 어셈블리의 FakeGameServer) 하나다. 부르는 쪽은 ServerCommandService 하나다.
public interface IGameServer
{
    // 요청을 보낸다. 결과는 나중에 Pump 안에서 둘 중 하나로 온다: onResponse(응답) 또는 onFailed(연결 실패).
    // 아무것도 오지 않을 수도 있다(요청이나 응답이 사라짐). 시간 제한은 부르는 쪽(ServerCommandService)이 센다.
    // 같은 요청 ID를 다시 보내면 서버는 다시 처리하지 않고 처음 응답을 돌려준다(내용이 다르면 RequestMismatch).
    // 응답의 서버 시각(serverTime)은 그때도 보낼 때의 시각이다.
    // Send 안에서는 콜백을 부르지 않는다(재진입 없음). 넘긴 요청은 서버가 복사해 쥔다.
    void Send(ServerRequest request, Action<ServerResponse> onResponse, Action onFailed);

    // 도착한 결과를 콜백으로 낸다. 명령 서비스의 Tick이 첫 단계로 부른다(8-6 Tick 순서).
    // 8장 설계의 Pump(double 실제 시간)에서 인자를 뺐다: 보낸 시각이 필요한 가짜 서버는 실제 시간 원천을 생성자로 받는다.
    void Pump();

    // 지금까지 보낸 요청을 서버에 닿게 한다(일시정지·종료 직전, docs/SERVER_DESIGN.md 8-20). 그 뒤로 다음 프레임이 없을 수 있어서다.
    // 진짜 서버는 요청이 이미 나갔으므로 할 일이 없다. 기기 안의 가짜 서버는 쌓인 요청을 시각과 상관없이 처리하고 결과도 바로 낸다
    // (콜백은 Pump처럼 이 안에서 부른다).
    void Flush();
}
