using System.Threading;
using UnityEngine;

// 확인창(docs/UI_DESIGN.md 6-3, 10-6, 10-12):  bool ok = await dialogs.Confirm(new ConfirmArgs(제목, 본문));
// Presenter는 WindowManager 대신 이것을 받는다(가짜로 바꿔 시험할 수 있다).
public interface IDialogService
{
    // 확인을 누르면 true. 취소, 뒤로가기, 바깥 터치, 열지 못함(실패, 창 시스템이 끝남)은 false.
    // 다른 확인창이 떠 있으면 줄을 서고, 앞의 것이 닫힌 뒤에 뜬다(안내가 말없이 사라지지 않는다).
    // cancellation: 묻는 쪽이 사라질 때 취소한다. 줄에 서 있으면 뜨지 않고, 떠 있으면 닫힌다. 어느 쪽이든 답은 false다.
    Awaitable<bool> Confirm(ConfirmArgs args, CancellationToken cancellation = default);
}
