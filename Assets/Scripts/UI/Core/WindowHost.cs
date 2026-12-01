using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 창 하나의 Canvas. 프리팹은 내용만 담고, 정렬과 숨김에 필요한 것은 여기서 붙인다.
// 프리팹은 "내용 칸"(Content) 밑에 놓인다. 칸의 자리는 창이 놓이는 영역(WindowRegion: 안전 영역, 탭 내용 영역)이고
// WindowManager가 Place로 정한다. 그래서 프리팹 루트의 앵커는 그 영역 안에서의 배치다(탭 창은 꽉 채움).
//
// 보임은 둘로 나뉜다(docs/UI_DESIGN.md 10-9): 입력(레이캐스터, Submit)은 창의 논리 상태를 따라 바로 켜고 끄고,
// 그림(Canvas)은 보임 진행 p(0 = 숨음, 1 = 다 보임)를 따른다. 프리팹에 연출(WindowTransition)이 있으면 p가 화면 시간으로
// 움직이고(WindowManager.Tick이 Advance를 부른다), 없으면 바로 0이나 1이 된다(전과 같다). 닫힌 창의 잔상은 입력을 받지 않는다.
internal sealed class WindowHost
{
    private readonly GameObject root;
    private readonly Canvas canvas;
    private readonly CanvasGroup group;
    private readonly RectTransform content;
    private readonly WindowTransition transition; // 없으면 즉시

    // 끌 때 켜져 있던 것만 기억했다가 되살린다(원래 꺼져 있던 자식은 그대로 둔다).
    private readonly List<Canvas> disabledCanvases = new List<Canvas>();
    private readonly List<GraphicRaycaster> disabledRaycasters = new List<GraphicRaycaster>();
    private bool drawingOff;
    private bool inputOff;

    // 보임 진행. 지금 진행은 시작 시각과 시작 진행에서 계산한다(매 프레임 더해 가지 않는다: 어긋남이 쌓이지 않는다).
    private bool towardShown;
    private float fromProgress;
    private float startedAt;

    public UIWindow View { get; }
    public int Order => canvas.sortingOrder;
    public bool IsAlive => root != null;
    // 보임 진행(0 = 숨음, 1 = 다 보임). 새로 만든 창은 아직 열지 않았으므로 0이다(그림은 켜진 채로 생긴다).
    public float Progress { get; private set; }
    // 보이는 정도(0~1): 진행에 연출의 곡선을 씌운 값. 딤이 이것을 따른다(창의 그림과 같은 속도).
    public float Visibility => WindowTransition.Ease(Progress);
    // 진행이 움직이는 중이다(WindowManager가 Tick마다 Advance를 부른다).
    public bool IsAnimating { get; private set; }

    // text: 화면 글. 프리팹의 고정 글(TextLabel)을 만들 때 한 번 채운다(docs/UI_DESIGN.md 10-11).
    public WindowHost(Transform uiRoot, UIWindow prefab, WindowOptions options, UISettings settings, UIText text)
    {
        canvas = UILayerFactory.CreateLayer(prefab.GetType().Name, uiRoot, (int)options.Band);
        root = canvas.gameObject;
        root.AddComponent<GraphicRaycaster>();
        group = root.AddComponent<CanvasGroup>();

        content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
        content.SetParent(root.transform, false);
        Place(new Rect(0f, 0f, 1f, 1f));

        try
        {
            View = Object.Instantiate(prefab, content, false);
            View.gameObject.SetActive(true);
            TextLabel.ApplyAll(View.gameObject, text);
            View.NotifyInitialized(settings);
            transition = View.GetComponent<WindowTransition>();
        }
        catch
        {
            Object.Destroy(root);
            throw;
        }
    }

    public void SetOrder(int order) => UISort.Apply(canvas, order);

    // 내용 칸을 화면 비율 사각형(0~1)에 맞춘다.
    public void Place(Rect normalized) => UILayout.Stretch(content, normalized);

    // 연다: 입력과 그림을 바로 켜고, 진행을 지금 자리에서 1로 올린다(연출이 없으면 바로 1).
    // 닫히는 중이던 잔상을 다시 열면 그 자리의 진행에서 방향만 바뀐다(튀지 않는다).
    public void Reveal(float now)
    {
        SetInput(true);
        SetDrawing(true);
        MoveToward(true, now);
    }

    // 닫는다: 입력은 바로 끄고(창의 논리 상태는 이미 닫혔다), 그림은 진행이 0에 닿을 때 끈다(연출이 없으면 바로).
    public void Conceal(float now)
    {
        SetInput(false);
        MoveToward(false, now);
    }

    // 바로 숨긴다(로드 중에 닫힌 새 창, 창 관리자가 끝날 때). 잔상도 남기지 않는다.
    public void Hide()
    {
        IsAnimating = false;
        towardShown = false;
        Progress = 0f;
        SetInput(false);
        SetDrawing(false);
    }

    // 진행을 지금 시각에 맞춰 그린다. 아직 움직이면 true. 숨음에 닿으면 그림을 끈다.
    public bool Advance(float now)
    {
        if (!IsAnimating) return false;
        if (!IsAlive)
        {
            IsAnimating = false;
            return false;
        }

        float moved = (now - startedAt) / SecondsToward(towardShown);
        Progress = towardShown ? Mathf.Min(1f, fromProgress + moved) : Mathf.Max(0f, fromProgress - moved);
        transition.Apply(Progress);

        if (towardShown ? Progress < 1f : Progress > 0f) return true;

        IsAnimating = false;
        if (!towardShown) SetDrawing(false);
        return false;
    }

    private void MoveToward(bool shown, float now)
    {
        towardShown = shown;
        float seconds = SecondsToward(shown);
        if (!(seconds > 0f) || !IsAlive)
        {
            IsAnimating = false;
            Progress = shown ? 1f : 0f;
            if (transition != null && IsAlive) transition.Apply(Progress);
            if (!shown) SetDrawing(false);
            return;
        }

        fromProgress = Progress;
        startedAt = now;
        IsAnimating = true;
        transition.Apply(Progress); // 이 프레임부터 지금 진행의 그림이다(새로 연 창이 한 프레임 다 보인 채로 그려지지 않는다)
    }

    private float SecondsToward(bool shown) =>
        transition == null ? 0f : shown ? transition.OpenSeconds : transition.CloseSeconds;

    // 입력: 자식 Canvas의 레이캐스터까지 끈다(자식 Canvas는 부모를 꺼도 터치를 받는다). 안 보이는 버튼도 Submit에는 눌리므로
    // CanvasGroup.interactable도 끄고, 이 창 안에 선택이 있으면 비운다.
    private void SetInput(bool on)
    {
        if (on != inputOff) return; // 이미 그 상태
        inputOff = !on;

        if (on)
        {
            foreach (GraphicRaycaster item in disabledRaycasters)
            {
                if (item != null) item.enabled = true;
            }
            disabledRaycasters.Clear();
            group.interactable = true;
            return;
        }

        if (!IsAlive) return;
        foreach (GraphicRaycaster raycaster in root.GetComponentsInChildren<GraphicRaycaster>(true))
        {
            if (!raycaster.enabled) continue;
            raycaster.enabled = false;
            disabledRaycasters.Add(raycaster);
        }
        group.interactable = false;

        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected != null && selected.transform.IsChildOf(root.transform)) UILayerFactory.ClearSelection();
    }

    // 그림: SetActive(false) 대신 Canvas만 끈다(다시 보일 때 OnEnable, 레이아웃 재계산이 없다).
    private void SetDrawing(bool on)
    {
        if (on != drawingOff) return; // 이미 그 상태
        drawingOff = !on;

        if (on)
        {
            foreach (Canvas item in disabledCanvases)
            {
                if (item != null) item.enabled = true;
            }
            disabledCanvases.Clear();
            return;
        }

        if (!IsAlive) return;
        // 자식(+1~+8칸)부터 꺼지고 본체가 마지막이 되게 역순으로 끈다.
        Canvas[] canvases = root.GetComponentsInChildren<Canvas>(true);
        for (int i = canvases.Length - 1; i >= 0; i--)
        {
            if (!canvases[i].enabled) continue;
            canvases[i].enabled = false;
            disabledCanvases.Add(canvases[i]);
        }
    }
}
