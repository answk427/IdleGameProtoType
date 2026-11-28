using System;
using UnityEngine;
using UnityEngine.UI;

// 개발자 도구의 화면(docs/DEV_TOOLS.md T3): 맨 위 Canvas 하나에 DEV 버튼과 패널 자리.
//
// 게임 UI와 같은 uGUI라 한 터치는 EventSystem이 맨 위의 대상 하나에게만 준다. 이 Canvas가 모든 게임 UI(입력 차단막 포함)보다
// 위라서, DEV 버튼과 열린 패널을 누른 터치는 밑의 게임 UI(모달의 딤 등)에 닿지 않는다. 예전 IMGUI 패널은 같은 터치를
// uGUI도 따로 처리해서 밑의 모달이 닫혔다(2026-11-28 S24에서 호출 스택으로 확인).
// - 닫혀 있으면 DEV 버튼만 터치를 받는다(나머지 자리는 게임 UI가 받는다).
// - 열려 있으면 화면 전체 판이 터치를 받는다(패널 밖을 눌러도 게임 UI가 눌리지 않는다).
// 크기는 dp(DevUi.Unit), 패널은 안전 영역 안이다. 화면 크기나 안전 영역이 바뀌면 FitToScreen이 다시 맞춘다.
public sealed class DevScreen
{
    // 모든 게임 UI 위. Canvas 정렬 값의 최댓값이다.
    public const int SortingOrder = short.MaxValue;

    private const float ButtonWidth = 64f;
    private const float ButtonHeight = 40f;
    private const float EdgeMargin = 8f;
    private const float ButtonTopRatio = 0.16f;   // 화면 위에서 16%: 골드 표시 아래, 게임 UI가 없는 자리
    private const float PanelHeightRatio = 0.8f;  // 안전 영역 높이의 80%
    private const float PanelMaxHeight = 700f;    // dp

    private readonly Canvas canvas;
    private readonly CanvasScaler scaler;
    private readonly RectTransform safeArea;
    private readonly RectTransform toggleButton;
    private readonly GameObject openLayer;
    private readonly RectTransform panelArea;

    private Vector2Int fittedScreen;
    private Rect fittedSafeArea;

    public DevScreen(Transform parent, Action toggleTapped)
    {
        RectTransform root = DevUi.Rect("DevScreen", parent);
        canvas = root.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        scaler = root.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        root.gameObject.AddComponent<GraphicRaycaster>();

        // 열렸을 때: 화면 전체 판(투명, 터치를 먹는다) + 안전 영역 안의 패널.
        openLayer = DevUi.Rect("Open", root).gameObject;
        DevUi.Stretch((RectTransform)openLayer.transform);
        DevUi.Stretch(DevUi.Panel(openLayer.transform, "TouchBlock", Color.clear).rectTransform);

        safeArea = DevUi.Rect("SafeArea", openLayer.transform);
        Image panel = DevUi.Panel(safeArea, "Panel", DevUi.PanelColor);
        panelArea = panel.rectTransform;
        panelArea.anchorMin = new Vector2(0f, 1f);
        panelArea.anchorMax = new Vector2(1f, 1f);
        panelArea.pivot = new Vector2(0.5f, 1f);

        // 닫혔을 때: DEV 버튼.
        DevButton button = DevUi.Button(root, "DEV", toggleTapped);
        toggleButton = (RectTransform)button.Button.transform;
        toggleButton.anchorMin = toggleButton.anchorMax = new Vector2(1f, 1f - ButtonTopRatio);
        toggleButton.pivot = new Vector2(1f, 1f);
        toggleButton.sizeDelta = new Vector2(ButtonWidth, ButtonHeight);
        Image image = button.Button.GetComponent<Image>();
        image.color = new Color(DevUi.ButtonColor.r, DevUi.ButtonColor.g, DevUi.ButtonColor.b, 0.7f);

        SetOpen(false);
        FitToScreen();
    }

    public Canvas Canvas => canvas;

    // 패널 내용이 들어가는 자리(DevPanel이 채운다).
    public RectTransform PanelArea => panelArea;
    public bool IsOpen => openLayer.activeSelf;
    public RectTransform ToggleButton => toggleButton;

    public void SetOpen(bool open)
    {
        openLayer.SetActive(open);
        toggleButton.gameObject.SetActive(!open);
    }

    // 개발자 도구가 꺼지면(측정 등) 화면도 통째로 숨긴다.
    public void SetVisible(bool visible) => canvas.gameObject.SetActive(visible);

    // 화면 크기나 안전 영역이 바뀌었을 때만 다시 맞춘다(매 프레임 불러도 된다).
    public void FitToScreen()
    {
        var screen = new Vector2Int(Screen.width, Screen.height);
        Rect safe = Screen.safeArea;
        if (screen == fittedScreen && safe == fittedSafeArea) return;
        fittedScreen = screen;
        fittedSafeArea = safe;

        float unit = DevUi.Unit;
        scaler.scaleFactor = unit;
        if (screen.x <= 0 || screen.y <= 0) return;

        safeArea.anchorMin = new Vector2(safe.xMin / screen.x, safe.yMin / screen.y);
        safeArea.anchorMax = new Vector2(safe.xMax / screen.x, safe.yMax / screen.y);
        safeArea.offsetMin = Vector2.zero;
        safeArea.offsetMax = Vector2.zero;

        float panelHeight = Mathf.Min(safe.height / unit * PanelHeightRatio, PanelMaxHeight);
        panelArea.offsetMin = new Vector2(EdgeMargin, -EdgeMargin - panelHeight);
        panelArea.offsetMax = new Vector2(-EdgeMargin, -EdgeMargin);

        float rightInset = (screen.x - safe.xMax) / unit;
        toggleButton.anchoredPosition = new Vector2(-(rightInset + EdgeMargin), 0f);
    }
}
