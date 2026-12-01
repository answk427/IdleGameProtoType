using System;
using TMPro;
using UnityEngine;

// 세이브 오류 창의 View. 받은 글과 버튼을 그리고 눌린 자리를 알리기만 한다(로직은 SaveErrorPresenter).
//
// System 구분의 모달이다. 공용 딤(System −1칸)이 그 밑의 HUD·탭바 터치를 모두 막고, 모달이 떠 있으면
// 키보드 이동도 꺼진다(UIRoot.RefreshNavigation). 바깥 터치와 뒤로가기로 닫히지 않는다(뒤로가기는 이 창이 먹는다).
// 탭 전환도 System 구분을 닫지 않는다(WindowManager.CloseBelow). 닫히는 것은 Presenter가 고른 복구를 결과로 돌려줄 때뿐이다.
[Window(Band = UISortBand.System, Modal = true, CloseOnOutside = false, CloseOnBack = false)]
public class SaveErrorWindow : UIWindow<SaveErrorArgs, SaveRecovery>, ISaveErrorView
{
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text bodyText;
    [SerializeField] private TMP_Text reasonText;

    [Tooltip("버튼 자리(왼쪽부터 SaveErrorPresenter.ButtonSlots개). 위치는 프리팹에 고정이다: 레이아웃 그룹을 쓰지 않는다. " +
             "숨긴 자리 때문에 다른 버튼이 움직이지 않게(선택지가 달라도 게임 종료는 늘 오른쪽 끝이다)")]
    [SerializeField] private UIButton[] buttons;
    [Tooltip("buttons와 같은 순서의 글")]
    [SerializeField] private TMP_Text[] buttonLabels;

    public event Action<int> ButtonTapped;

    protected override void OnInitialize()
    {
        for (int i = 0; i < buttons.Length; i++)
        {
            int slot = i;
            buttons[i].onClick.AddListener(() => ButtonTapped?.Invoke(slot));
        }
    }

    // 뒤로가기는 이 창이 먹는다(닫히지 않는다).
    public override bool OnBack() => true;

    public void SetMessage(string title, string body, string reason)
    {
        titleText.text = title;
        bodyText.text = body;
        reasonText.text = reason;
    }

    // 자리 수는 프리팹이 정한다(프리팹 시험이 SaveErrorPresenter.ButtonSlots와 같은지 본다). 없는 자리를 부르면 코드 오류다.
    public void SetButton(int slot, string label)
    {
        if (slot < 0 || slot >= buttons.Length || slot >= buttonLabels.Length)
        {
            Debug.LogError($"[SaveErrorWindow] 버튼 자리 {slot}이(가) 없습니다(자리 {buttons.Length}개, 글 {buttonLabels.Length}개).");
            return;
        }

        buttons[slot].gameObject.SetActive(label != null);
        if (label != null) buttonLabels[slot].text = label;
    }
}
