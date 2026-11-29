using System;

// Presenter가 아는 세이브 오류 창의 전부(docs/UI_DESIGN.md 5-7, 10-8). 표시 문자열은 Presenter가 만든다.
public interface ISaveErrorView
{
    // 버튼 자리가 눌렸다(0 = 왼쪽 … SaveErrorPresenter.ButtonSlots - 1 = 오른쪽).
    event Action<int> ButtonTapped;

    // 뒤로가기. 창은 닫히지 않는다(먹기만 한다).
    event Action BackPressed;

    // reason: 작은 글씨 한 줄(문의·디버깅용).
    void SetMessage(string title, string body, string reason);

    // label이 null이면 그 자리를 숨긴다. 자리의 위치는 고정이다(숨긴 자리 때문에 다른 버튼이 움직이지 않는다).
    void SetButton(int slot, string label);
}
