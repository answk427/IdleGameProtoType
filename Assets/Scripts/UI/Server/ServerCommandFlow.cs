using System;
using System.Threading;
using UnityEngine;

// 서버 명령의 UI 규칙 한 곳(docs/SERVER_DESIGN.md 8-9). 명령마다 Presenter가 따로 짜지 않는다.
//
//   1. 명령 시작. Busy면 아무것도 하지 않는다(입력 차단 때문에 사용자 입력으로는 생기지 않는다).
//   2. 결과가 올 때까지 입력을 막는다(이유 "Server:<명령>", 스피너는 0.3초 뒤). 차단은 이 객체가 필드로 쥐고, 버려지면 푼다
//      (UI_DESIGN 7장 "코루틴 지역변수로 using하지 않는다").
//   3. Success → 차단을 풀고 값을 돌려준다. 성공은 알리지 않는다(10-6).
//   4. Rejected → 차단을 풀고 이유 문장을 토스트로.
//   5. NetworkError/Timeout(서비스의 자동 재시도 뒤) → 차단을 풀고 확인창("다시 시도"/"취소"). 다시 시도 → 같은 요청 ID로 2번부터
//      (서비스가 받지 않으면, 곧 그 사이 다른 명령이 이 명령을 포기시켰으면 취소와 같은 안내로 끝난다).
//      취소(뒤로가기·바깥 터치 포함) → 서비스가 상태를 다시 조회하고 토스트 "연결되면 결과가 반영됩니다".
//      확인창이 떠 있는 동안은 입력 차단을 걸지 않는다(확인창이 모달이다).
//
// 흐름은 Presenter 하나가 하나씩 갖는다(Presenter가 버려지면 Dispose). 버려진 뒤로는 안내하지 않는다.
// 결과를 모르는 채 버려지면 포기한 것으로 보고 상태를 조회한다(처리됐다면 보석·장비가 그때 맞는다).
// 확인창을 띄운(또는 다른 확인창 뒤에 줄을 세운) 채 버려지면 그 확인창도 거둔다(묻는 화면이 없는 질문이 남지 않게).
public sealed class ServerCommandFlow : IDisposable
{
    private readonly IServerCommands commands;
    private readonly Func<string, IDisposable> blockInput;
    private readonly IDialogService dialogs;
    private readonly IToastService toasts;
    private readonly UIText text;

    // 이 흐름의 수명. 버려지면 취소한다: 띄웠거나 줄에 세운 확인창이 닫히고(뜨지 않고) "아니오"로 끝난다(UI_DESIGN 10-12).
    private readonly CancellationTokenSource lifetime = new CancellationTokenSource();

    private IDisposable block; // 지금 쥔 입력 차단(결과를 기다리는 동안만)
    private bool disposed;

    // blockInput: 이유를 받아 입력 차단을 쥔다(UIRoot는 InputBlocker.Acquire). 시험은 가짜를 넘긴다. text: 화면 글.
    public ServerCommandFlow(IServerCommands commands, Func<string, IDisposable> blockInput, IDialogService dialogs, IToastService toasts,
        UIText text)
    {
        this.commands = commands ?? throw new ArgumentNullException(nameof(commands));
        this.blockInput = blockInput ?? throw new ArgumentNullException(nameof(blockInput));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));
        this.text = text ?? throw new ArgumentNullException(nameof(text));
    }

    // 명령 하나가 이 흐름에서 진행 중이다(결과를 기다리거나 확인창을 띄웠다).
    public bool IsRunning { get; private set; }

    // 명령 하나를 위 규칙대로 돌린다. name은 차단 이유에 쓴다. start는 서비스의 명령(처음 한 번만 부른다).
    // 성공이면 Success(값). 그 밖의 결과는 이미 안내했고 부르는 쪽은 할 일이 없다(마지막 결과를 그대로 돌려준다).
    public async Awaitable<CommandResult<T>> Run<T>(string name, Func<ServerCall<T>> start)
    {
        if (start == null) throw new ArgumentNullException(nameof(start));
        if (disposed || IsRunning) return CommandResult<T>.Failed(CommandStatus.Busy);

        IsRunning = true;
        try
        {
            ServerCall<T> call = start();
            while (true)
            {
                if (call.IsCompleted && call.Result.Status == CommandStatus.Busy) return call.Result;

                CommandResult<T> result;
                Block(name);
                try
                {
                    result = await call.Completed;
                }
                finally
                {
                    Unblock();
                }

                if (result.Status == CommandStatus.Success || result.Status == CommandStatus.Busy) return result;
                if (result.Status == CommandStatus.Rejected)
                {
                    if (!disposed) toasts.Show(FormatRejection(text, result.Reason));
                    return result;
                }

                // 결과를 모른다(요청이 처리됐을 수 있다). 버려졌으면 묻지 않고 포기한다.
                if (disposed)
                {
                    commands.Abandon(call);
                    return result;
                }

                bool retry = await dialogs.Confirm(new ConfirmArgs(FormatUnknownTitle(text, result.Status), text.Get(TextKeys.Server.UnknownMessage),
                    text.Get(TextKeys.Common.Retry), text.Get(TextKeys.Common.Cancel)), lifetime.Token);
                if (!retry || disposed)
                {
                    commands.Abandon(call);
                    if (!disposed) toasts.Show(text.Get(TextKeys.Server.Pending));
                    return result;
                }

                if (!commands.TryRetry(call, out ServerCall<T> retried))
                {
                    // 그 사이 다른 명령이 이 명령을 포기시켰다(서비스가 상태를 이미 조회했다).
                    toasts.Show(text.Get(TextKeys.Server.Pending));
                    return result;
                }
                call = retried;
            }
        }
        finally
        {
            IsRunning = false;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Unblock();
        // 떠 있거나 줄에 선 확인창을 거둔다. 기다리던 Run은 이 안에서 "아니오"를 받고 포기(Abandon)로 끝난다(disposed가 이미 참이라 안내하지 않는다).
        lifetime.Cancel();
        lifetime.Dispose();
    }

    // ── 문장(화면 글 표, docs/UI_DESIGN.md 10-11) ──

    public static string FormatRejection(UIText text, ServerRejectReason reason)
    {
        switch (reason)
        {
            case ServerRejectReason.NotEnoughGems: return text.Get(TextKeys.Server.RejectNotEnoughGems);
            case ServerRejectReason.NotReady: return text.Get(TextKeys.Server.RejectNotReady);
            case ServerRejectReason.UnknownProduct: return text.Get(TextKeys.Server.RejectUnknownProduct);
            case ServerRejectReason.Unavailable: return text.Get(TextKeys.Server.UnavailableMessage);
            default: return text.Get(TextKeys.Server.RejectError); // ServerError, RequestMismatch(코드 오류)
        }
    }

    // NetworkError와 Timeout은 같은 처리를 받고 문장만 다르다(8-6).
    public static string FormatUnknownTitle(UIText text, CommandStatus status) =>
        text.Get(status == CommandStatus.NetworkError ? TextKeys.Server.NetworkErrorTitle : TextKeys.Server.TimeoutTitle);

    private void Block(string name)
    {
        Unblock();
        if (!disposed) block = blockInput("Server:" + name);
    }

    private void Unblock()
    {
        block?.Dispose();
        block = null;
    }
}
