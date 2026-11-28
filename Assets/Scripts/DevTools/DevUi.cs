using System;
using UnityEngine;
using UnityEngine.UI;

// 개발자 도구 화면을 코드로 만드는 도우미(docs/DEV_TOOLS.md T3).
//
// 도구는 릴리스 빌드에서 통째로 빠져야 해서 에셋(프리팹, 글꼴 에셋)을 가질 수 없다. 그래서 uGUI를 코드로 만든다.
// - 크기는 dp(화면 짧은 변 360 기준)다. Canvas의 scaleFactor(Unit)가 dp → 픽셀을 맡는다. 손가락 크기는 버튼 높이 44dp.
// - 글꼴은 Unity 내장 글꼴(LegacyRuntime)이다. 한글은 운영체제 글꼴로 대체돼 보인다(예전 IMGUI 패널과 같다). 게임의 글꼴에 기대지 않는다.
// - 버튼은 게임과 같은 UIButton이다(화면 UI의 모든 버튼 규칙, 한 프레임에 클릭 하나). 소리는 내지 않는다.
internal static class DevUi
{
    public const float RowHeight = 44f;
    public const float LineHeight = 22f;
    public const float SectionHeight = 30f;
    public const int TextSize = 14;
    public const int ButtonTextSize = 15;
    public const int SectionTextSize = 13;
    public const int TitleTextSize = 18;

    public static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.95f);
    public static readonly Color ButtonColor = new Color(0.27f, 0.27f, 0.3f, 1f);
    public static readonly Color TextColor = Color.white;
    public static readonly Color SelectedTextColor = new Color(0.4f, 1f, 0.4f);
    public static readonly Color WarnTextColor = new Color(1f, 0.5f, 0.3f);
    public static readonly Color SectionTextColor = new Color(1f, 0.85f, 0.4f);

    private static Font font;

    // 화면 짧은 변 360 기준의 1dp(화면 픽셀). 그림만 그리는 IMGUI 오버레이도 같은 단위를 쓴다.
    public static float Unit => Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height) / 360f);

    public static Font Font => font != null ? font : font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

    public static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    public static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    // 레이캐스트를 받는(밑으로 터치를 넘기지 않는) 판. 투명해도 된다(입력 차단막과 같은 방식).
    public static Image Panel(Transform parent, string name, Color color)
    {
        RectTransform rect = Rect(name, parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = true;
        return image;
    }

    // 한 줄 글(넘치면 자른다: 줄바꿈 뒤 높이에서 잘라 버튼이 밀리지 않게).
    public static Text Text(Transform parent, string value, int size, Color color, TextAnchor anchor, FontStyle style = FontStyle.Normal)
    {
        RectTransform rect = Rect("Text", parent);
        Text text = rect.gameObject.AddComponent<Text>();
        text.font = Font;
        text.fontSize = size;
        text.fontStyle = style;
        text.color = color;
        text.alignment = anchor;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        text.text = value;
        return text;
    }

    public static Text Line(Transform parent, string value)
    {
        Text text = Text(parent, value, TextSize, TextColor, TextAnchor.MiddleLeft);
        Size(text, height: LineHeight);
        return text;
    }

    public static Text Section(Transform parent, string value)
    {
        Text text = Text(parent, value, SectionTextSize, SectionTextColor, TextAnchor.LowerLeft, FontStyle.Bold);
        Size(text, height: SectionHeight);
        return text;
    }

    // 버튼 줄 안의 글(버튼과 같은 높이).
    public static Text RowText(Transform row, string value, TextAnchor anchor, float? width = null)
    {
        Text text = Text(row, value, TextSize, TextColor, anchor);
        Size(text, width: width, height: RowHeight, flexibleWidth: width.HasValue ? 0f : 1f);
        return text;
    }

    public static DevButton Button(Transform parent, string label, Action onClick, float? width = null)
    {
        RectTransform rect = Rect("Button", parent);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = ButtonColor;

        UIButton button = rect.gameObject.AddComponent<UIButton>();
        button.Sound = UIButtonSound.None;
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => onClick());

        Text text = Text(rect, label, ButtonTextSize, TextColor, TextAnchor.MiddleCenter);
        Stretch(text.rectTransform);
        text.rectTransform.offsetMin = new Vector2(4f, 2f);
        text.rectTransform.offsetMax = new Vector2(-4f, -2f);

        Size(button, width: width, height: RowHeight, flexibleWidth: width.HasValue ? 0f : 1f);
        return new DevButton(button, text);
    }

    // 버튼 한 줄(가로 배치). 폭은 각 칸의 LayoutElement가 정한다.
    public static RectTransform Row(Transform parent)
    {
        RectTransform rect = Rect("Row", parent);
        HorizontalLayoutGroup layout = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 4f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
        Size(layout, height: RowHeight);
        return rect;
    }

    // 높이를 정한 칸은 남는 높이를 받지 않는다(flexibleHeight 0). 정하지 않으면 가로 줄(childForceExpandHeight)이
    // 바깥 세로 배치에 "남는 높이를 받겠다"(1)고 알려, 머리 줄이 스크롤 칸과 남는 높이를 나눠 가졌다(2026-11-28 기기 화면).
    public static LayoutElement Size(Component component, float? width = null, float? height = null, float flexibleWidth = -1f)
    {
        LayoutElement element = component.GetComponent<LayoutElement>();
        if (element == null) element = component.gameObject.AddComponent<LayoutElement>();
        if (width.HasValue) element.minWidth = element.preferredWidth = width.Value;
        if (height.HasValue)
        {
            element.minHeight = element.preferredHeight = height.Value;
            element.flexibleHeight = 0f;
        }
        element.flexibleWidth = flexibleWidth;
        return element;
    }
}

// 코드로 만든 버튼 하나와 그 글. 글과 색은 바뀔 때만 바꾼다(다시 그리기를 줄인다).
internal sealed class DevButton
{
    public readonly UIButton Button;
    public readonly Text Label;

    public DevButton(UIButton button, Text label)
    {
        Button = button;
        Label = label;
    }

    public void Show(string label, Color color)
    {
        if (Label.text != label) Label.text = label;
        if (Label.color != color) Label.color = color;
    }
}
