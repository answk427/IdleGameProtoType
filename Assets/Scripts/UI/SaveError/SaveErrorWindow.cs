using System;
using TMPro;
using UnityEngine;

// 세이브 오류 창의 View. 받은 글과 버튼을 그리고 눌린 자리와 뒤로가기를 알리기만 한다(로직은 SaveErrorPresenter).
//
// System 구분의 모달이다. 공용 딤(System −1칸)이 그 밑의 HUD·탭바 터치를 모두 막고, 모달이 떠 있으면
// 키보드 이동도 꺼진다(UIRoot.RefreshNavigation). 바깥 터치와 뒤로가기로 닫히지 않는다(뒤로가기는 이 창이 먹는다).
// 탭 전환도 System 구분을 닫지 않는다(WindowManager.CloseBelow). 닫히는 것은 Presenter가 고른 복구를 결과로 돌려줄 때뿐이다.
public class SaveErrorWindow : UIWindow<SaveErrorArgs, SaveRecovery>, ISaveErrorView
{
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text bodyText;
    [SerializeField] private TMP_Text reasonText;

    [Tooltip("버튼 자리(왼쪽부터 SaveErrorPresenter.ButtonSlots개). 위치는 프리팹에 고정이다: 레이아웃 그룹을 쓰지 않는다. " +
             "숨긴 자리 때문에 버튼이 움직이면 확인 단계의 자리 규칙(확정 버튼은 그 단계를 연 버튼의 자리에 오지 않는다)이 깨진다")]
    [SerializeField] private UIButton[] buttons;
    [Tooltip("buttons와 같은 순서의 글")]
    [SerializeField] private TMP_Text[] buttonLabels;

    public override WindowOptions Options => new WindowOptions
    {
        Band = UISortBand.System,
        Modal = true,
        CloseOnOutside = false,
        CloseOnBack = false,
    };

    public event Action<int> ButtonTapped;
    public event Action BackPressed;

    // 프리팹 검사와 테스트가 본다.
    public int ButtonCount => buttons != null ? buttons.Length : 0;

    protected override void OnInitialize()
    {
        if (buttons == null) return;
        for (int i = 0; i < buttons.Length; i++)
        {
            int slot = i;
            if (buttons[i] != null) buttons[i].onClick.AddListener(() => ButtonTapped?.Invoke(slot));
        }
    }

    // 뒤로가기는 이 창이 먹는다(닫히지 않는다). 확인 단계에서는 Presenter가 "돌아가기"로 쓴다.
    public override bool OnBack()
    {
        BackPressed?.Invoke();
        return true;
    }

    public void SetMessage(string title, string body, string reason)
    {
        if (titleText != null) titleText.text = title;
        if (bodyText != null) bodyText.text = body;
        if (reasonText != null) reasonText.text = reason;
    }

    public void SetButton(int slot, string label)
    {
        if (buttons == null || slot < 0 || slot >= buttons.Length || buttons[slot] == null)
        {
            Debug.LogError($"[SaveErrorWindow] 버튼 자리 {slot}이(가) 연결되지 않았습니다.");
            return;
        }

        buttons[slot].gameObject.SetActive(label != null);
        if (label != null && buttonLabels != null && slot < buttonLabels.Length && buttonLabels[slot] != null)
            buttonLabels[slot].text = label;
    }
}
