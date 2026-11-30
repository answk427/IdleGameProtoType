using System;

// 실행 중 서버 연결을 지키는 쪽(docs/SERVER_DESIGN.md 8-21). 저장소가 올리기마다 알리는 연결 상태(ServerSaveStorage.SyncReported)를 받아
//   Ok가 아님 → 전투 진행을 멈추고(suspend) 시스템 창을 연다.
//     서버에 닿지 못함(Offline·Timeout·Unavailable): [다시 시도] / [게임 종료]. 다시 시도 = 바로 다시 보내기(retryNow) + 결과까지 입력 차단.
//       결과가 또 실패면 창을 다시 연다. 창이 떠 있는 동안 간격의 자동 재시도가 또 실패해도 창은 그대로다.
//     올리기 멈춤(Stopped): [다시 접속] / [게임 종료]. 다시 접속 = 세션 다시 시작(restart). 떠 있던 연결 끊김 창은 이 창으로 바뀐다.
//   Ok → 떠 있는 창을 닫고(밖에서 닫기) 진행을 이어 간다(resume).
// 창 열기·멈춤·이어 가기·입력 차단·다시 시작은 함수로 받는다(조립 지점이 UI와 실행기로 잇는다, 시험은 가짜).
// 저장소는 화면을 모르고(8-18과 같은 규칙) 실행기는 진행만 한다.
public sealed class SaveSyncGuard : IDisposable
{
    // 창을 연다. 닫히면 onClosed를 부른다. 돌려준 함수는 밖에서 닫기(결과는 Dismissed).
    public delegate Action OpenPrompt(SaveErrorArgs args, Action<WindowResult<SaveRecovery>> onClosed);

    private static readonly SaveRecovery[] RetryOnly = { SaveRecovery.Retry };
    private static readonly SaveRecovery[] ReconnectOnly = { SaveRecovery.Reconnect };

    private readonly Func<string> stopReason;
    private readonly Func<bool> retryNow;
    private readonly OpenPrompt open;
    private readonly Action suspend;
    private readonly Action resume;
    private readonly Func<IDisposable> blockInput;
    private readonly Action restart;
    private readonly IDisposable subscription;

    private bool active;            // 멈추고 묻는 중
    private object promptToken;     // 지금 떠 있는 창(닫힌 결과가 이 창의 것인지 본다). 없으면 null
    private Action closePrompt;
    private SaveSync shown;
    private IDisposable retrying;   // 다시 시도의 결과를 기다리는 입력 차단
    private bool disposed;

    public SaveSyncGuard(Observable<SaveSync> reported, Func<string> stopReason, Func<bool> retryNow, OpenPrompt open,
        Action suspend, Action resume, Func<IDisposable> blockInput, Action restart)
    {
        if (reported == null) throw new ArgumentNullException(nameof(reported));
        this.stopReason = stopReason ?? throw new ArgumentNullException(nameof(stopReason));
        this.retryNow = retryNow ?? throw new ArgumentNullException(nameof(retryNow));
        this.open = open ?? throw new ArgumentNullException(nameof(open));
        this.suspend = suspend ?? throw new ArgumentNullException(nameof(suspend));
        this.resume = resume ?? throw new ArgumentNullException(nameof(resume));
        this.blockInput = blockInput ?? throw new ArgumentNullException(nameof(blockInput));
        this.restart = restart ?? throw new ArgumentNullException(nameof(restart));
        subscription = reported.Subscribe(OnReported);
    }

    // 멈추고 묻는 중이다(시험과 개발자 도구가 본다).
    public bool IsActive => active;

    public void Dispose()
    {
        disposed = true;
        subscription.Dispose();
        EndRetrying();
        promptToken = null;
        closePrompt = null;
    }

    private void OnReported(SaveSync state)
    {
        if (disposed) return;

        if (state == SaveSync.Ok)
        {
            if (!active) return;
            EndRetrying();
            ClosePromptFromOutside();
            active = false;
            resume();
            return;
        }

        if (!active)
        {
            active = true;
            suspend();
        }

        if (retrying != null)
        {
            // 다시 시도의 결과가 또 실패다: 다시 묻는다.
            EndRetrying();
            Show(state);
            return;
        }

        if (promptToken == null)
        {
            Show(state);
            return;
        }

        // 창이 떠 있다. 올리기가 멈췄으면 다시 접속 창으로 바꾼다. 같은 종류의 실패(간격의 자동 재시도)면 그대로 둔다.
        if (state == SaveSync.Stopped && shown != SaveSync.Stopped)
        {
            ClosePromptFromOutside();
            Show(state);
        }
    }

    private void Show(SaveSync state)
    {
        shown = state;
        var token = new object();
        promptToken = token;
        closePrompt = null;
        Action close = open(ArgsFor(state), result => OnClosed(token, result));
        if (promptToken == token) closePrompt = close; // 여는 중에 바로 닫혔으면(실패) 이미 지웠다
    }

    private void OnClosed(object token, WindowResult<SaveRecovery> result)
    {
        if (disposed || token != promptToken) return; // 밖에서 닫았거나 다른 창으로 바뀌었다
        promptToken = null;
        closePrompt = null;

        if (result.Status != WindowStatus.Closed) return; // 창을 띄우지 못했거나 화면이 사라졌다(플레이 종료): 멈춘 채로 둔다

        if (result.Value == SaveRecovery.Reconnect)
        {
            restart();
            return;
        }

        if (retryNow()) retrying = blockInput();
        else
        {
            // 보낼 것이 없다: 서버에 올리지 못한 진행도가 없으니 이어 간다. 다음 올리기가 실패하면 다시 묻는다.
            active = false;
            resume();
        }
    }

    private void ClosePromptFromOutside()
    {
        Action close = closePrompt;
        promptToken = null;
        closePrompt = null;
        close?.Invoke();
    }

    private void EndRetrying()
    {
        retrying?.Dispose();
        retrying = null;
    }

    private SaveErrorArgs ArgsFor(SaveSync state)
    {
        switch (state)
        {
            case SaveSync.Timeout: return SaveErrorArgs.Running(SaveProblem.ServerTimeout, null, RetryOnly);
            case SaveSync.Unavailable: return SaveErrorArgs.Running(SaveProblem.ServerUnavailable, null, RetryOnly);
            case SaveSync.Stopped: return SaveErrorArgs.Running(SaveProblem.SyncStopped, stopReason(), ReconnectOnly);
            default: return SaveErrorArgs.Running(SaveProblem.ServerOffline, null, RetryOnly);
        }
    }
}
