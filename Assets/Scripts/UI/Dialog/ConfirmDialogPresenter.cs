using System;

// 확인창의 로직. 확인 = true, 취소 = false로 닫는다. 뒤로가기·바깥 터치는 창 옵션(ModalPopup)이 닫는다(결과 없음 = 취소).
// 버튼 글을 비우면 공용 글(확인, 취소)을 쓴다. 다른 글은 부르는 쪽이 화면 글 표에서 만들어 넘긴다.
// 안내(ConfirmArgs.Notice)는 취소 버튼 없이 그린다(확인 = true, 부르는 쪽은 답을 쓰지 않는다).
public sealed class ConfirmDialogPresenter : IWindowPresenter
{
    private readonly IConfirmDialogView view;
    private readonly IWindowContext<bool> window;

    public ConfirmDialogPresenter(IConfirmDialogView view, ConfirmArgs args, IWindowContext<bool> window, UIText text)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        this.window = window ?? throw new ArgumentNullException(nameof(window));
        if (args == null) throw new ArgumentNullException(nameof(args));
        if (text == null) throw new ArgumentNullException(nameof(text));

        // 안내(ShowCancel = false)는 취소 버튼이 없다: 취소 글 자리에 null.
        string cancel = !args.ShowCancel ? null
            : string.IsNullOrEmpty(args.CancelLabel) ? text.Get(TextKeys.Common.Cancel) : args.CancelLabel;
        view.SetContent(
            args.Title ?? string.Empty,
            args.Message ?? string.Empty,
            string.IsNullOrEmpty(args.ConfirmLabel) ? text.Get(TextKeys.Common.Confirm) : args.ConfirmLabel,
            cancel);

        view.ConfirmTapped += HandleConfirmTapped;
        view.CancelTapped += HandleCancelTapped;
    }

    public void Tick() { }

    public void Dispose()
    {
        view.ConfirmTapped -= HandleConfirmTapped;
        view.CancelTapped -= HandleCancelTapped;
    }

    // 닫힌 뒤에 다시 불려도 WindowManager가 무시한다(같은 열기의 결과는 한 번만).
    private void HandleConfirmTapped() => window.Close(true);

    private void HandleCancelTapped() => window.Close(false);
}
