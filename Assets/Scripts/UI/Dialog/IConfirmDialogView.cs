using System;

// Presenter가 아는 확인창의 전부(docs/UI_DESIGN.md 5-7).
public interface IConfirmDialogView
{
    event Action ConfirmTapped;
    event Action CancelTapped;

    // cancelLabel이 null이면 취소 버튼이 없다(안내: 확인 버튼 하나).
    void SetContent(string title, string message, string confirmLabel, string cancelLabel);
}
