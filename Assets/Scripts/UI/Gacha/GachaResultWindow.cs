using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

// 뽑기 결과 창의 View(ModalPopup: 뒤로가기·바깥 터치로 닫힌다). 뽑은 장비를 한 줄씩(등급 색, 처음 얻음 표시) 보인다.
public sealed class GachaResultWindow : UIWindow<GachaResultArgs>, IGachaResultView
{
    public const string NewMark = "NEW";

    [SerializeField] private TextMeshProUGUI pullsText;
    [Tooltip("새로 얻은 장비 표시(NEW)의 색")]
    [SerializeField] private Color newMarkColor = new Color32(255, 216, 77, 255);
    [SerializeField] private UIButton confirmButton;

    private readonly StringBuilder builder = new StringBuilder();

    public override WindowOptions Options => WindowOptions.ModalPopup;

    public event Action ConfirmTapped;

    protected override void OnInitialize()
    {
        if (confirmButton != null) confirmButton.onClick.AddListener(() => ConfirmTapped?.Invoke());
    }

    public void SetPulls(IReadOnlyList<GachaPullRow> pulls)
    {
        if (pullsText == null) return;

        builder.Clear();
        foreach (GachaPullRow pull in pulls)
        {
            builder.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(Settings.Style.GradeColor(pull.Grade))).Append('>')
                .Append(pull.Name).Append("</color>");
            if (pull.IsNew) builder.Append("  <color=#").Append(ColorUtility.ToHtmlStringRGB(newMarkColor)).Append('>').Append(NewMark).Append("</color>");
            builder.Append('\n');
        }
        pullsText.text = builder.ToString();
    }
}
