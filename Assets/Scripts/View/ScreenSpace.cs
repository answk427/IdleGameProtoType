using UnityEngine;

// UI 요소가 화면에서 차지하는 픽셀 사각형(왼쪽 아래 원점). 화면 UI의 자리를 그림 쪽이 알아야 할 때 쓴다:
// 플레이 영역의 바닥(PlayAreaBounds: 하단 UI의 윗변), 탭 창의 자리(UIRoot: HUD의 탭 내용 영역).
// View 층에 두는 이유: UI 어셈블리는 View를 알지만 View는 UI를 모른다. RectTransform은 엔진 형식이라 둘 다 쓸 수 있다.
public static class ScreenSpace
{
    private static readonly Vector3[] Corners = new Vector3[4];

    public static Rect RectOf(RectTransform target)
    {
        target.GetWorldCorners(Corners);
        Canvas canvas = target.GetComponentInParent<Canvas>();
        Camera camera = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;

        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, Corners[0]);
        Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, Corners[2]);
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }
}
