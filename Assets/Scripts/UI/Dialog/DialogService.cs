using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// 확인창을 여는 곳. 창의 결과 다섯 가지(WindowStatus)를 "확인했는가" 하나로 바꾸는 유일한 곳이다.
// 부르는 쪽은 상태를 고를 것이 없다: 확인만 true, 나머지는 전부 false.
//
// 확인창은 한 번에 하나 떠 있고(WindowManager는 같은 창을 둘 열지 않는다), 나머지는 줄을 선다(docs/UI_DESIGN.md 10-12).
// - 떠 있는 것이 없으면 바로 열고, 있으면 줄 끝에 선다. 앞의 것이 닫히면(답, 뒤로가기, 바깥 터치, 화면 이동, 취소) 다음 것을 연다.
//   사용자 입력으로는 겹치지 않지만(모달) 코드가 띄우는 안내(진행도를 되돌림, 다른 기기의 진행도)는 질문이 떠 있을 때도 온다.
//   예전에는 나중 것이 false + 경고로 사라졌다.
// - 묻는 쪽이 사라지면(Presenter가 버려짐) 그 질문도 사라진다(취소 토큰). 줄에 서 있던 것은 뜨지 않고, 떠 있던 것은 닫힌다.
// - 순서는 온 순서다(우선순위는 쓰는 곳이 생길 때).
// 창의 Bind는 다른 창처럼 UIRoot가 한다(세션이 필요 없어 Prepare에서).
public sealed class DialogService : IDialogService
{
    private sealed class Request
    {
        public readonly ConfirmArgs Args;
        public readonly AwaitableSignal<bool> Answer = new AwaitableSignal<bool>();
        public WindowHandle<bool> Handle; // 떠 있는 동안만
        public CancellationTokenRegistration Registration;

        public Request(ConfirmArgs args)
        {
            Args = args;
        }
    }

    private readonly WindowManager windows;
    private readonly List<Request> waiting = new List<Request>(); // 온 순서(앞이 먼저)
    private Request showing;

    public DialogService(WindowManager windows)
    {
        this.windows = windows ?? throw new ArgumentNullException(nameof(windows));
    }

    // 줄에 서 있는 확인창 수(떠 있는 것은 세지 않는다). 시험과 진단이 본다.
    public int WaitingCount => waiting.Count;

    public Awaitable<bool> Confirm(ConfirmArgs args, CancellationToken cancellation = default)
    {
        if (args == null) throw new ArgumentNullException(nameof(args));

        var request = new Request(args);
        if (cancellation.IsCancellationRequested)
        {
            request.Answer.Set(false);
            return request.Answer.Wait();
        }

        Awaitable<bool> answer = request.Answer.Wait();
        if (cancellation.CanBeCanceled) request.Registration = cancellation.Register(() => Cancel(request));

        if (showing == null) Show(request);
        else waiting.Add(request);
        return answer;
    }

    public static bool ToAnswer(WindowResult<bool> result)
    {
        switch (result.Status)
        {
            case WindowStatus.Closed:
                return result.Value;
            case WindowStatus.AlreadyOpen:
                // 이 서비스를 거치지 않고 확인창을 연 코드가 있다(서비스는 하나씩만 연다).
                Debug.LogWarning("[DialogService] 확인창이 이미 떠 있어 이번 질문은 '아니오'로 처리합니다.");
                return false;
            default: // Dismissed(뒤로가기, 바깥 터치, 화면 이동, 취소), Failed(로그 남음), Cancelled(UIRoot 파괴)
                return false;
        }
    }

    // 예외는 여기서 로그로 바꾸므로 async void로 시작해도 새지 않는다.
    private async void Show(Request request)
    {
        showing = request;
        bool answer = false;
        try
        {
            request.Handle = windows.Open(request.Args);
            answer = ToAnswer(await request.Handle.Closed);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }

        request.Handle = null;
        request.Registration.Dispose();
        if (showing == request) showing = null;

        // 다음 것을 먼저 연 뒤에 답을 알린다: 답을 받은 쪽이 그 자리에서 또 물어도 먼저 온 것 뒤에 선다(온 순서).
        ShowNext();
        request.Answer.Set(answer);
    }

    private void ShowNext()
    {
        if (showing != null || waiting.Count == 0) return;

        Request next = waiting[0];
        waiting.RemoveAt(0);
        Show(next);
    }

    // 묻는 쪽이 취소했다. 줄에 서 있으면 빼고, 떠 있으면 닫는다(닫히면 Show가 false로 끝낸다).
    private void Cancel(Request request)
    {
        if (waiting.Remove(request))
        {
            request.Answer.Set(false);
            return;
        }
        if (showing == request) request.Handle?.Close();
    }
}
