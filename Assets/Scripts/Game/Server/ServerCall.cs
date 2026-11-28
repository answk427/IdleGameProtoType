using UnityEngine;

// 서버 명령 하나의 손잡이(docs/SERVER_DESIGN.md 8-6). 명령은 즉시 이것을 돌려주고, 결과는 나중에 온다.
// 창의 Closed처럼 Completed를 읽을 때마다 새 Awaitable을 준다(UI_DESIGN 6-3). 꺼낸 것을 변수에 담아 두 번 await하지는 말 것.
// 결과가 오는 자리는 명령 서비스의 Tick 안이다(응답 처리: 상태 적용 → 연결 상태 → 결과 완료 순서라, 깨어날 때 화면 값은 이미 새 상태다).
public sealed class ServerCall<T>
{
    private readonly AwaitableSignal<CommandResult<T>> signal = new AwaitableSignal<CommandResult<T>>();

    internal ServerCall(ServerRequest request)
    {
        Request = request;
    }

    // 요청 ID. 자동 재시도와 "다시 시도"(ServerCommandService.Retry)가 같은 ID를 쓴다.
    public string RequestId => Request?.requestId;
    public ServerRequestKind Kind => Request != null ? Request.kind : 0;

    public bool IsCompleted => signal.IsSet;
    // 끝난 뒤에만 의미가 있다.
    public CommandResult<T> Result { get; private set; }

    public Awaitable<CommandResult<T>> Completed => signal.Wait();

    internal ServerRequest Request { get; }

    internal void Complete(CommandResult<T> result)
    {
        if (signal.IsSet) return;
        Result = result;
        signal.Set(result);
    }
}
