using System;

// 시작 오류 창(세이브 오류 창)의 로직(docs/UI_DESIGN.md 10-4, 10-8, docs/SERVER_DESIGN.md 8-20). 게임 시작을 멈췄다는 것과 진행도가
// 안전하다는 것을 알리고, 조립 지점이 허락한 것(다시 시도) 가운데 하나를 고르게 한다. 고른 것은 창의 결과로 돌려준다.
// 세이브는 서버에만 있어 기기에서 고칠 것(백업으로 복구, 새로 시작)이 없다. 그래서 단계가 하나다(전에는 새로 시작의 확인 단계가 있었다).
// 버튼: 선택지 + 게임 종료를 오른쪽으로 붙인다(게임 종료가 오른쪽 끝). 뒤로가기는 먹기만 한다.
// 결과를 돌려주거나 게임 종료를 부른 뒤에는 더 받지 않는다(연타). 닫히면 조립 지점이 같은 창을 새 인자로 다시 열 수 있다.
public sealed class SaveErrorPresenter : IWindowPresenter
{
    public const int ButtonSlots = 3; // 왼쪽, 가운데, 오른쪽
    public const int RightSlot = ButtonSlots - 1;

    // 문장 사이. 한국어·영어처럼 띄어 쓰는 언어의 규칙이다. 띄어 쓰지 않는 언어가 오면 화면 글 표로 옮긴다(docs/UI_DESIGN.md 10-11).
    private const string SentenceSeparator = " ";

    private enum ButtonAction
    {
        None,
        Retry,
        Reconnect,
        Quit,
    }

    private readonly ISaveErrorView view;
    private readonly SaveErrorArgs args;
    private readonly IWindowContext<SaveRecovery> window;
    private readonly Action quit;
    private readonly UIText text;
    private readonly ButtonAction[] slots = new ButtonAction[ButtonSlots];
    private bool finished;

    // quit: 빌드는 Application.Quit, 에디터는 플레이 종료(UIRoot가 넣는다). text: 화면 글.
    public SaveErrorPresenter(ISaveErrorView view, SaveErrorArgs args, IWindowContext<SaveRecovery> window, Action quit, UIText text)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        this.args = args ?? throw new ArgumentNullException(nameof(args));
        this.window = window ?? throw new ArgumentNullException(nameof(window));
        this.quit = quit ?? throw new ArgumentNullException(nameof(quit));
        this.text = text ?? throw new ArgumentNullException(nameof(text));

        view.ButtonTapped += HandleButton;
        ShowChoices();
    }

    public void Tick() { }

    public void Dispose()
    {
        view.ButtonTapped -= HandleButton;
    }

    // ── 글(창의 글은 전부 여기서 화면 글 표로 만든다, docs/UI_DESIGN.md 10-11) ──

    public static bool IsServerProblem(SaveProblem problem) =>
        problem == SaveProblem.ServerOffline || problem == SaveProblem.ServerTimeout || problem == SaveProblem.ServerUnavailable;

    public static string FormatTitle(UIText text, SaveErrorArgs args)
    {
        if (args.Problem == SaveProblem.SyncStopped) return text.Get(TextKeys.SaveError.TitleSync);
        return text.Get(IsServerProblem(args.Problem) ? TextKeys.SaveError.TitleServer : TextKeys.SaveError.Title);
    }

    // 본문: 무슨 일이 있었나 + 무엇을 할 수 있나 + 진행도는 어떻게 되나. 할 수 있는 것이 없으면 그 문장은 빠진다.
    // 시작(게임을 시작하지 않았다)과 실행 중(게임을 멈췄다, 8-21)이 다르다.
    public static string FormatBody(UIText text, SaveErrorArgs args)
    {
        bool running = args.Phase == SaveErrorPhase.Running;
        string what;
        switch (args.Problem)
        {
            case SaveProblem.TooNew: what = TextKeys.SaveError.BodyTooNew; break;
            case SaveProblem.ReadFailed: what = TextKeys.SaveError.BodyReadFailed; break;
            case SaveProblem.StageMissing: what = TextKeys.SaveError.BodyStageMissing; break;
            case SaveProblem.ServerOffline:
            case SaveProblem.ServerTimeout:
                what = running ? TextKeys.SaveError.BodyServerOfflineRunning : TextKeys.SaveError.BodyServerOffline;
                break;
            case SaveProblem.ServerUnavailable:
                what = running ? TextKeys.SaveError.BodyServerUnavailableRunning : TextKeys.SaveError.BodyServerUnavailable;
                break;
            case SaveProblem.SyncStopped: what = TextKeys.SaveError.BodySyncStopped; break;
            default: what = TextKeys.SaveError.BodyUnreadable; break; // Corrupt
        }

        string next;
        if (Offers(args, SaveRecovery.Reconnect)) next = TextKeys.SaveError.NextReconnect;
        else if (Offers(args, SaveRecovery.Retry)) next = TextKeys.SaveError.NextRetry;
        else if (args.Problem == SaveProblem.TooNew || args.Problem == SaveProblem.StageMissing) next = TextKeys.SaveError.NextUpdate;
        else next = null;

        string saveKey;
        if (args.Problem == SaveProblem.SyncStopped) saveKey = TextKeys.SaveError.SaveUnsyncedLost;
        else if (running) saveKey = TextKeys.SaveError.SaveResumeOnConnect;
        else saveKey = TextKeys.SaveError.SaveUnchanged;
        string save = text.Get(saveKey);
        return next != null
            ? text.Get(what) + SentenceSeparator + text.Get(next) + SentenceSeparator + save
            : text.Get(what) + SentenceSeparator + save;
    }

    // 이유 한 줄. 화면에 파일 경로를 내지 않는다(PC 사용자 이름이 들어 있다. 경로는 로그에만 있다).
    // 넘겨받은 Detail은 경로가 없는 진단 원문이라(검사기 메시지, 예외 형식 이름) 번역하지 않고 그대로 넣는다(문의와 디버깅용, 10-4).
    public static string FormatReason(UIText text, SaveErrorArgs args)
    {
        switch (args.Problem)
        {
            case SaveProblem.Corrupt:
                return args.Detail != null
                    ? text.Format(TextKeys.SaveError.ReasonCorruptDetail, args.Detail)
                    : text.Get(TextKeys.SaveError.ReasonCorrupt);
            case SaveProblem.TooNew:
                return args.Detail ?? text.Get(TextKeys.SaveError.ReasonTooNew);
            case SaveProblem.ReadFailed:
                return args.Detail != null
                    ? text.Format(TextKeys.SaveError.ReasonReadFailedDetail, args.Detail)
                    : text.Get(TextKeys.SaveError.ReasonReadFailed);
            case SaveProblem.StageMissing:
                return text.Format(TextKeys.SaveError.ReasonStageMissing, args.StageNumber);
            case SaveProblem.ServerOffline:
                return text.Get(TextKeys.SaveError.ReasonServerOffline);
            case SaveProblem.ServerTimeout:
                return text.Get(TextKeys.SaveError.ReasonServerTimeout);
            case SaveProblem.ServerUnavailable:
                return text.Get(TextKeys.SaveError.ReasonServerUnavailable);
            case SaveProblem.SyncStopped:
                return args.Detail != null
                    ? text.Format(TextKeys.SaveError.ReasonSyncStoppedDetail, args.Detail)
                    : text.Get(TextKeys.SaveError.ReasonSyncStopped);
            default:
                return args.Problem.ToString();
        }
    }

    public static string LabelOf(UIText text, SaveRecovery recovery)
    {
        switch (recovery)
        {
            case SaveRecovery.Retry: return text.Get(TextKeys.Common.Retry);
            case SaveRecovery.Reconnect: return text.Get(TextKeys.SaveError.Reconnect);
            default: return recovery.ToString();
        }
    }

    // ── 단계 ──

    // 선택지를 오른쪽으로 붙이고 게임 종료를 오른쪽 끝에 둔다.
    private void ShowChoices()
    {
        view.SetMessage(FormatTitle(text, args), FormatBody(text, args), FormatReason(text, args));

        Array.Clear(slots, 0, slots.Length);
        int first = RightSlot - args.Recoveries.Count;
        for (int i = 0; i < args.Recoveries.Count; i++) slots[first + i] = ActionOf(args.Recoveries[i]);
        slots[RightSlot] = ButtonAction.Quit;
        for (int slot = 0; slot < ButtonSlots; slot++) view.SetButton(slot, LabelOf(slots[slot]));
    }

    private string LabelOf(ButtonAction action)
    {
        switch (action)
        {
            case ButtonAction.Retry: return LabelOf(text, SaveRecovery.Retry);
            case ButtonAction.Reconnect: return LabelOf(text, SaveRecovery.Reconnect);
            case ButtonAction.Quit: return text.Get(TextKeys.SaveError.Quit);
            default: return null; // 숨긴다
        }
    }

    private static ButtonAction ActionOf(SaveRecovery recovery)
    {
        switch (recovery)
        {
            case SaveRecovery.Retry: return ButtonAction.Retry;
            case SaveRecovery.Reconnect: return ButtonAction.Reconnect;
            default: return ButtonAction.None;
        }
    }

    private static bool Offers(SaveErrorArgs args, SaveRecovery recovery)
    {
        foreach (SaveRecovery offered in args.Recoveries)
        {
            if (offered == recovery) return true;
        }
        return false;
    }

    // ── 입력 ──

    private void HandleButton(int slot)
    {
        if (finished || slot < 0 || slot >= ButtonSlots) return;

        switch (slots[slot])
        {
            case ButtonAction.Retry:
                finished = true;
                window.Close(SaveRecovery.Retry); // 기다리던 쪽이 이 호출 안에서 이어서 돈다(다시 받기·보내기, 같은 창을 다시 열기)
                break;
            case ButtonAction.Reconnect:
                finished = true;
                window.Close(SaveRecovery.Reconnect);
                break;
            case ButtonAction.Quit:
                finished = true; // 종료가 끝나기 전에 다시 눌러도 한 번만 부른다
                quit();
                break;
        }
    }
}
