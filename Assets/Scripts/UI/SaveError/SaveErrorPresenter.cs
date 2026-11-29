using System;

// 세이브 오류 창의 로직(docs/UI_DESIGN.md 10-4, 10-8). 게임 시작을 멈췄다는 것과 진행도가 안전하다는 것을 알리고,
// 저장소가 허락한 복구 가운데 하나를 고르게 한다. 고른 것은 창의 결과로 돌려준다(실행은 조립 지점이 저장소에 시킨다).
//
// 단계는 둘이다.
//   선택: 복구 버튼 + 게임 종료. 오른쪽으로 붙인다(게임 종료가 오른쪽 끝). 뒤로가기는 먹기만 한다.
//   새로 시작 확인: 진행도가 처음부터라는 것, 지금 세이브는 보관된다는 것. 확정은 오른쪽 끝(게임 종료가 있던 자리),
//     "돌아가기"는 이 단계를 연 버튼의 자리에 둔다. 버튼 자리는 고정이라(SaveErrorWindow) "새로 시작"을 빠르게 두 번 눌러도
//     둘째 탭은 돌아가기에 떨어진다. 뒤로가기 = 돌아가기.
// 확인에 공용 확인창(dialogs.Confirm)을 쓰지 않는다. 확인창은 Popup 구분이라 System 구분인 이 창 밑에 깔린다(WindowManager의
// 구분 규칙). 치명 오류 창은 다른 창에 기대지 않는 마지막 화면이다.
//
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
        RestoreBackup,
        AskStartFresh,
        Retry,
        Quit,
        ConfirmStartFresh,
        Back,
    }

    private readonly ISaveErrorView view;
    private readonly SaveErrorArgs args;
    private readonly IWindowContext<SaveRecovery> window;
    private readonly Action quit;
    private readonly UIText text;
    private readonly ButtonAction[] slots = new ButtonAction[ButtonSlots];
    private bool confirming;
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
        view.BackPressed += HandleBack;
        ShowChoices();
    }

    public void Tick() { }

    public void Dispose()
    {
        view.ButtonTapped -= HandleButton;
        view.BackPressed -= HandleBack;
    }

    // ── 글(창의 글은 전부 여기서 화면 글 표로 만든다, docs/UI_DESIGN.md 10-11) ──

    // 본문: 무슨 일이 있었나 + 무엇을 할 수 있나 + 세이브는 어떻게 되나. 할 수 있는 것이 없으면 그 문장은 빠진다.
    public static string FormatBody(UIText text, SaveErrorArgs args)
    {
        bool canRestore = Offers(args, SaveRecovery.RestoreBackup);
        bool canStartFresh = Offers(args, SaveRecovery.StartFresh);

        string what;
        switch (args.Problem)
        {
            case SaveProblem.TooNew: what = TextKeys.SaveError.BodyTooNew; break;
            case SaveProblem.ReadFailed: what = TextKeys.SaveError.BodyReadFailed; break;
            case SaveProblem.StageMissing: what = TextKeys.SaveError.BodyStageMissing; break;
            default: what = TextKeys.SaveError.BodyUnreadable; break; // Corrupt, BackupOnly
        }

        string next;
        if (canRestore && canStartFresh) next = TextKeys.SaveError.NextRestoreOrFresh;
        else if (canRestore) next = TextKeys.SaveError.NextRestore;
        else if (canStartFresh) next = TextKeys.SaveError.NextFreshOnly;
        else if (Offers(args, SaveRecovery.Retry)) next = TextKeys.SaveError.NextRetry;
        else if (args.Problem == SaveProblem.TooNew || args.Problem == SaveProblem.StageMissing) next = TextKeys.SaveError.NextUpdate;
        else next = null;

        string save;
        if (canRestore && canStartFresh) save = TextKeys.SaveError.SaveKeptEither;
        else if (canRestore || canStartFresh) save = TextKeys.SaveError.SaveKept;
        else save = TextKeys.SaveError.SaveUnchanged;

        return next != null
            ? text.Get(what) + SentenceSeparator + text.Get(next) + SentenceSeparator + text.Get(save)
            : text.Get(what) + SentenceSeparator + text.Get(save);
    }

    // 이유 한 줄. 화면에 파일 경로를 내지 않는다(PC 사용자 이름이 들어 있다. 경로는 로그에만 있다).
    // 저장소가 넘기는 Detail·RecoveryError는 경로가 없는 진단 원문이라(검사기 메시지, 예외 형식 이름: ISaveStorage의 규칙) 번역하지 않고
    // 그대로 넣는다(문의와 디버깅용, 10-4).
    public static string FormatReason(UIText text, SaveErrorArgs args)
    {
        string reason;
        switch (args.Problem)
        {
            case SaveProblem.Corrupt:
                reason = args.Detail != null
                    ? text.Format(TextKeys.SaveError.ReasonCorruptDetail, args.Detail)
                    : text.Get(TextKeys.SaveError.ReasonCorrupt);
                break;
            case SaveProblem.BackupOnly:
                reason = text.Get(TextKeys.SaveError.ReasonBackupOnly);
                break;
            case SaveProblem.TooNew:
                reason = args.Detail ?? text.Get(TextKeys.SaveError.ReasonTooNew);
                break;
            case SaveProblem.ReadFailed:
                reason = args.Detail != null
                    ? text.Format(TextKeys.SaveError.ReasonReadFailedDetail, args.Detail)
                    : text.Get(TextKeys.SaveError.ReasonReadFailed);
                break;
            case SaveProblem.StageMissing:
                reason = text.Format(TextKeys.SaveError.ReasonStageMissing, args.StageNumber);
                break;
            default:
                reason = args.Problem.ToString();
                break;
        }

        return args.RecoveryError != null ? text.Format(TextKeys.SaveError.ReasonRecoveryFailed, reason, args.RecoveryError) : reason;
    }

    public static string LabelOf(UIText text, SaveRecovery recovery)
    {
        switch (recovery)
        {
            case SaveRecovery.RestoreBackup: return text.Get(TextKeys.SaveError.RestoreBackup);
            case SaveRecovery.StartFresh: return text.Get(TextKeys.SaveError.StartFresh);
            case SaveRecovery.Retry: return text.Get(TextKeys.Common.Retry);
            default: return recovery.ToString();
        }
    }

    // ── 단계 ──

    // 복구 버튼을 오른쪽으로 붙이고 게임 종료를 오른쪽 끝에 둔다.
    private void ShowChoices()
    {
        confirming = false;
        view.SetMessage(text.Get(TextKeys.SaveError.Title), FormatBody(text, args), FormatReason(text, args));

        Array.Clear(slots, 0, slots.Length);
        int first = RightSlot - args.Recoveries.Count;
        for (int i = 0; i < args.Recoveries.Count; i++) slots[first + i] = ActionOf(args.Recoveries[i]);
        slots[RightSlot] = ButtonAction.Quit;
        ApplySlots();
    }

    // askedFrom: "새로 시작"이 있던 자리. 게임 종료가 오른쪽 끝에 있으므로 언제나 오른쪽 끝이 아니다.
    private void ShowConfirm(int askedFrom)
    {
        confirming = true;
        view.SetMessage(text.Get(TextKeys.SaveError.ConfirmTitle), text.Get(TextKeys.SaveError.ConfirmBody), "");

        Array.Clear(slots, 0, slots.Length);
        slots[askedFrom] = ButtonAction.Back;
        slots[RightSlot] = ButtonAction.ConfirmStartFresh;
        ApplySlots();
    }

    private void ApplySlots()
    {
        for (int slot = 0; slot < ButtonSlots; slot++) view.SetButton(slot, LabelOf(slots[slot]));
    }

    private string LabelOf(ButtonAction action)
    {
        switch (action)
        {
            case ButtonAction.RestoreBackup: return LabelOf(text, SaveRecovery.RestoreBackup);
            case ButtonAction.AskStartFresh: return LabelOf(text, SaveRecovery.StartFresh);
            case ButtonAction.Retry: return LabelOf(text, SaveRecovery.Retry);
            case ButtonAction.Quit: return text.Get(TextKeys.SaveError.Quit);
            case ButtonAction.ConfirmStartFresh: return text.Get(TextKeys.SaveError.ConfirmStartFresh);
            case ButtonAction.Back: return text.Get(TextKeys.SaveError.Back);
            default: return null; // 숨긴다
        }
    }

    private static ButtonAction ActionOf(SaveRecovery recovery)
    {
        switch (recovery)
        {
            case SaveRecovery.RestoreBackup: return ButtonAction.RestoreBackup;
            case SaveRecovery.StartFresh: return ButtonAction.AskStartFresh;
            case SaveRecovery.Retry: return ButtonAction.Retry;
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
            case ButtonAction.RestoreBackup: Finish(SaveRecovery.RestoreBackup); break;
            case ButtonAction.Retry: Finish(SaveRecovery.Retry); break;
            case ButtonAction.AskStartFresh: ShowConfirm(slot); break;
            case ButtonAction.ConfirmStartFresh: Finish(SaveRecovery.StartFresh); break;
            case ButtonAction.Back: ShowChoices(); break;
            case ButtonAction.Quit:
                finished = true; // 종료가 끝나기 전에 다시 눌러도 한 번만 부른다
                quit();
                break;
        }
    }

    private void HandleBack()
    {
        if (!finished && confirming) ShowChoices();
    }

    // 창을 닫고 결과를 돌려준다. 기다리던 조립 지점이 이 호출 안에서 이어서 돈다(복구, 다시 읽기, 같은 창을 다시 열기).
    private void Finish(SaveRecovery recovery)
    {
        finished = true;
        window.Close(recovery);
    }
}
