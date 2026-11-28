using UnityEngine;

// 화면 영역 계산(SafeArea, 창의 영역). 순수 계산이라 시험이 값으로 본다.
public static class UILayout
{
    // 화면 픽셀 사각형 → 화면 비율(0~1) 사각형. 화면 밖으로 나간 부분은 자른다. 화면 크기를 모르면 화면 전체.
    public static Rect Normalize(Rect pixels, Vector2 screen)
    {
        if (!(screen.x > 0f) || !(screen.y > 0f)) return new Rect(0f, 0f, 1f, 1f);

        float xMin = Mathf.Clamp01(pixels.xMin / screen.x);
        float yMin = Mathf.Clamp01(pixels.yMin / screen.y);
        float xMax = Mathf.Clamp01(pixels.xMax / screen.x);
        float yMax = Mathf.Clamp01(pixels.yMax / screen.y);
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
