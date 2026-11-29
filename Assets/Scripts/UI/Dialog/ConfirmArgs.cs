// 확인창의 인자. 글은 부르는 쪽(Presenter 등)이 화면 글 표에서 만든다(docs/UI_DESIGN.md 10-11).
// 버튼 글을 비우면 ConfirmDialogPresenter가 공용 글(확인, 취소)을 쓴다.
// 안내(Notice)는 같은 창의 버튼 하나(확인) 모양이다: 묻는 것이 아니라 알리는 것이라 답을 쓰지 않는다(뒤로가기·바깥 터치로도 닫힌다).
public sealed class ConfirmArgs : IWindowArgs<ConfirmDialogWindow, bool>
{
    public string Title { get; }
    public string Message { get; }
    public string ConfirmLabel { get; }
    public string CancelLabel { get; }
    public bool ShowCancel { get; } // false = 안내(취소 버튼 없음)

    public ConfirmArgs(string title, string message, string confirmLabel = null, string cancelLabel = null)
        : this(title, message, confirmLabel, cancelLabel, showCancel: true) { }

    private ConfirmArgs(string title, string message, string confirmLabel, string cancelLabel, bool showCancel)
    {
        Title = title;
        Message = message;
        ConfirmLabel = confirmLabel;
        CancelLabel = cancelLabel;
        ShowCancel = showCancel;
    }

    // 버튼 하나(확인)인 안내.
    public static ConfirmArgs Notice(string title, string message, string confirmLabel = null) =>
        new ConfirmArgs(title, message, confirmLabel, cancelLabel: null, showCancel: false);
}
