using UnityEngine;

// 화면 영역 계산(SafeArea, 창의 영역). 순수 계산이라 시험이 값으로 본다.
public static class UILayout
{
    // 화면 픽셀 사각형 → 화면 비율(0~1) 사각형. 화면 밖으로 나간 부분은 자른다. 화면 크기를 모르면 화면 전체.
    public static Rect Normalize(Rect pixels, Vector2 screen)
    {
        if (!(screen.x > 0f) || !(screen.y > 0f)) return new Rect(0f, 0f, 1f, 1f);
        return Clamp01(Rect.MinMaxRect(pixels.xMin / screen.x, pixels.yMin / screen.y, pixels.xMax / screen.x, pixels.yMax / screen.y));
    }

    // 비율 사각형을 화면(0~1) 안으로 자른다. 뒤집힌 변은 한 점으로 모은다.
    public static Rect Clamp01(Rect normalized)
    {
        float xMin = Mathf.Clamp01(normalized.xMin);
        float yMin = Mathf.Clamp01(normalized.yMin);
        float xMax = Mathf.Clamp01(normalized.xMax);
        float yMax = Mathf.Clamp01(normalized.yMax);
        if (xMax < xMin) xMax = xMin;
        if (yMax < yMin) yMax = yMin;
        return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
    }

    // RectTransform을 부모 안의 비율 사각형에 맞춘다(앵커로 잡고 오프셋 0). 부모가 화면 전체면 화면 비율과 같다.
    public static void Stretch(RectTransform target, Rect normalized)
    {
        target.anchorMin = normalized.min;
        target.anchorMax = normalized.max;
        target.offsetMin = Vector2.zero;
        target.offsetMax = Vector2.zero;
    }
}
