using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 확인창의 View. 받은 글을 그리고 버튼이 눌렸다고 알리기만 한다(로직은 ConfirmDialogPresenter, 여는 길은 DialogService).
// 모달 팝업: 딤이 밑의 터치를 막고, 바깥 터치와 뒤로가기는 취소(결과 없이 닫힘 → DialogService가 false로 바꾼다).
// 안내(취소 글 null)는 취소 버튼을 끄고 확인 버튼을 두 버튼 자리의 가운데로 옮긴다(크기는 같다, 자리는 프리팹의 두 버튼에서 구한다).
public class ConfirmDialogWindow : UIWindow<ConfirmArgs, bool>, IConfirmDialogView
{
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text messageText;
    [SerializeField] private UIButton confirmButton;
    [SerializeField] private TMP_Text confirmLabel;
    [SerializeField] private UIButton cancelButton;
    [SerializeField] private TMP_Text cancelLabel;

    public override WindowOptions Options => WindowOptions.ModalPopup;

    public event Action ConfirmTapped;
    public event Action CancelTapped;

    // 확인 버튼의 앵커: 두 버튼일 때(프리팹 그대로)와 혼자일 때(두 버튼 바깥 끝 사이의 가운데).
    private RectTransform confirmRect;
    private Vector2 pairedMin, pairedMax, aloneMin, aloneMax;

    protected override void OnInitialize()
    {
        if (confirmButton != null) confirmButton.onClick.AddListener(() => ConfirmTapped?.Invoke());
        if (cancelButton != null) cancelButton.onClick.AddListener(() => CancelTapped?.Invoke());

        if (confirmButton != null && cancelButton != null)
        {
            confirmRect = (RectTransform)confirmButton.transform;
            var cancelRect = (RectTransform)cancelButton.transform;
            pairedMin = confirmRect.anchorMin;
            pairedMax = confirmRect.anchorMax;
            float left = Mathf.Min(cancelRect.anchorMin.x, pairedMin.x);
            float right = Mathf.Max(cancelRect.anchorMax.x, pairedMax.x);
            float center = (left + right) / 2f;
            float halfWidth = (pairedMax.x - pairedMin.x) / 2f;
            aloneMin = new Vector2(center - halfWidth, pairedMin.y);
            aloneMax = new Vector2(center + halfWidth, pairedMax.y);
        }
    }

    public void SetContent(string title, string message, string confirm, string cancel)
    {
        if (titleText != null) titleText.text = title;
        if (messageText != null) messageText.text = message;
        if (confirmLabel != null) confirmLabel.text = confirm;

        bool hasCancel = cancel != null;
        if (cancelLabel != null) cancelLabel.text = cancel ?? string.Empty;
        if (cancelButton != null) cancelButton.gameObject.SetActive(hasCancel);
        if (confirmRect != null)
        {
            confirmRect.anchorMin = hasCancel ? pairedMin : aloneMin;
            confirmRect.anchorMax = hasCancel ? pairedMax : aloneMax;
        }
    }
}
