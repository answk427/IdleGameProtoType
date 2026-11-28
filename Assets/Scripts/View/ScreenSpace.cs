using UnityEngine;

// UI 요소가 화면에서 차지하는 자리(비율 0~1, 왼쪽 아래 원점). 화면 UI의 자리를 그림 쪽이 알아야 할 때 쓴다:
// 플레이 영역의 바닥(PlayAreaBounds: 하단 UI의 윗변), 탭 창의 자리(UIRoot: HUD의 탭 내용 영역).
// View 층에 두는 이유: UI 어셈블리는 View를 알지만 View는 UI를 모른다. RectTransform은 엔진 형식이라 둘 다 쓸 수 있다.
//
// 화면 크기(Screen.width·height)가 아니라 그 요소가 속한 최상위 Canvas의 사각형으로 잰다. 화면 UI(Screen Space) Canvas는 화면을
// 덮으므로 플레이에서는 같은 값이고, 편집 중에도 맞다: 에디터에서 게임 뷰가 그려지지 않을 때는 Screen이 640×480으로 들어오는데
// Canvas는 게임 뷰 해상도(1080×1920)라서, 화면 크기로 나누면 비율이 1을 넘어 바닥이 화면 꼭대기로 갔다(배경 높이 0이 씬에 저장됨, 2026-11-28).
public static class ScreenSpace
{
    private static readonly Vector3[] Corners = new Vector3[4];
    private static readonly Vector3[] RootCorners = new Vector3[4];

    // target이 최상위 Canvas 안에서 차지하는 비율 사각형. Canvas가 없거나 아직 크기가 없으면 false.
    public static bool TryNormalizedRect(RectTransform target, out Rect normalized)
    {
        normalized = new Rect(0f, 0f, 1f, 1f);
        if (target == null) return false;
        Canvas canvas = target.GetComponentInParent<Canvas>();
        if (canvas == null) return false;
        var root = (RectTransform)canvas.rootCanvas.transform;

        // 같은 Canvas 평면 위의 네 모서리를 그 Canvas의 로컬 좌표로 본다(회전·크기와 무관).
        target.GetWorldCorners(Corners);
        root.GetWorldCorners(RootCorners);
        Vector2 rootMin = root.InverseTransformPoint(RootCorners[0]);
        Vector2 rootMax = root.InverseTransformPoint(RootCorners[2]);
        Vector2 min = root.InverseTransformPoint(Corners[0]);
        Vector2 max = root.InverseTransformPoint(Corners[2]);

        Vector2 size = rootMax - rootMin;
        if (!(size.x > 0f) || !(size.y > 0f)) return false;
        normalized = Rect.MinMaxRect((min.x - rootMin.x) / size.x, (min.y - rootMin.y) / size.y,
            (max.x - rootMin.x) / size.x, (max.y - rootMin.y) / size.y);
        return true;
    }
}
