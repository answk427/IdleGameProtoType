using System;
using System.Collections.Generic;

// 고정 높이 세로 목록의 자리 계산(docs/UI_DESIGN.md 10-10). uGUI를 모른다: RecyclingList가 이것으로 셀을 놓고, 시험은 이것만 따로 본다.
//
// 단위는 목록 내용(Content)의 로컬 단위다. y는 내용 맨 위에서 아래로 잰 거리이고, 스크롤 위치(scrollTop)는 보이는 창의 윗변이
// 내용 맨 위에서 내려온 거리다(탄성으로 넘치면 음수이거나 끝을 넘는다). 줄 i는 [RowTop(i), RowTop(i) + 줄 높이]를 차지하고,
// 창 (scrollTop, scrollTop + 창 높이)와 겹치면 보인다(경계에 닿기만 하면 보이지 않는다).
//
// 큰 줄 수에서도 index를 잃지 않게 안에서는 double로 계산한다. 위치는 RectTransform이 float라 내용 높이가 약 1천만 단위
// (줄 높이 100이면 약 10만 줄)를 넘으면 1단위 아래를 잃는다(알려진 한계, 쓰는 곳은 수십~수백 줄).
public readonly struct ListLayout
{
    public float RowHeight { get; }
    public float Spacing { get; }
    public float PaddingTop { get; }
    public float PaddingBottom { get; }

    public ListLayout(float rowHeight, float spacing, float paddingTop, float paddingBottom)
    {
        if (!IsPositive(rowHeight)) throw new ArgumentOutOfRangeException(nameof(rowHeight), rowHeight, "줄 높이는 0보다 큰 수여야 합니다.");
        if (!IsNonNegative(spacing)) throw new ArgumentOutOfRangeException(nameof(spacing), spacing, "간격은 0 이상의 수여야 합니다.");
        if (!IsNonNegative(paddingTop)) throw new ArgumentOutOfRangeException(nameof(paddingTop), paddingTop, "여백은 0 이상의 수여야 합니다.");
        if (!IsNonNegative(paddingBottom)) throw new ArgumentOutOfRangeException(nameof(paddingBottom), paddingBottom, "여백은 0 이상의 수여야 합니다.");

        RowHeight = rowHeight;
        Spacing = spacing;
        PaddingTop = paddingTop;
        PaddingBottom = paddingBottom;
    }

    // 줄 하나가 차지하는 세로 칸(줄 높이 + 간격).
    private double Stride => (double)RowHeight + Spacing;

    // 내용 전체의 높이. 줄이 없으면 위아래 여백뿐이다.
    public float ContentHeight(int count)
    {
        if (count <= 0) return PaddingTop + PaddingBottom;
        return (float)(PaddingTop + count * Stride - Spacing + PaddingBottom);
    }

    // 줄 index의 윗변(내용 맨 위에서 아래로).
    public float RowTop(int index) => (float)(PaddingTop + index * Stride);

    // 묶어 둘 줄 수: 어떤 스크롤 위치에서도 창과 겹치는 줄을 다 덮는 수. 창 높이가 0 이하(아직 배치 전)면 0.
    // 창과 겹칠 수 있는 줄은 많아야 ⌈(창 높이 + 줄 높이) ÷ 칸⌉이고, 계산 오차에도 놓치지 않게 위아래로 한 줄씩 여유를 둔다
    // (GetBoundRange의 첫 줄이 한 줄 위에서 시작한다).
    public int Capacity(float viewportHeight)
    {
        if (!(viewportHeight > 0f)) return 0;
        double rows = Math.Floor((viewportHeight + (double)RowHeight) / Stride) + 2;
        return rows >= int.MaxValue ? int.MaxValue : (int)rows;
    }

    // 지금 묶을 줄: first부터 count개. 보이는 줄은 모두 이 안에 있고 count ≤ Capacity(viewportHeight)이며 [0, rowCount) 밖으로 나가지 않는다.
    public void GetBoundRange(int rowCount, float scrollTop, float viewportHeight, out int first, out int count)
    {
        int capacity = Capacity(viewportHeight);
        if (rowCount <= 0 || capacity == 0)
        {
            first = 0;
            count = 0;
            return;
        }

        double top = double.IsNaN(scrollTop) ? 0d : scrollTop;
        // 아랫변이 창 윗변 아래에 있는 첫 줄의 한 줄 위(여유): floor((scrollTop - 여백 - 줄 높이) ÷ 칸).
        double firstRow = Math.Floor((top - PaddingTop - RowHeight) / Stride);
        int lastIndex = rowCount - 1;
        first = firstRow <= 0d ? 0 : firstRow >= lastIndex ? lastIndex : (int)firstRow;
        count = Math.Min(capacity, rowCount - first);
    }

    // 값 검사(RecyclingList.CollectErrors가 부른다). 생성자와 같은 규칙이다. owner는 문장의 머리(누구의 값인지)다.
    public static void CollectErrors(string owner, float rowHeight, float spacing, float paddingTop, float paddingBottom, List<string> errors)
    {
        if (!IsPositive(rowHeight)) errors.Add($"{owner}: 줄 높이({rowHeight})는 0보다 큰 수여야 합니다.");
        if (!IsNonNegative(spacing)) errors.Add($"{owner}: 간격({spacing})은 0 이상의 수여야 합니다.");
        if (!IsNonNegative(paddingTop)) errors.Add($"{owner}: 위 여백({paddingTop})은 0 이상의 수여야 합니다.");
        if (!IsNonNegative(paddingBottom)) errors.Add($"{owner}: 아래 여백({paddingBottom})은 0 이상의 수여야 합니다.");
    }

    private static bool IsPositive(float value) => value > 0f && !float.IsInfinity(value);

    private static bool IsNonNegative(float value) => value >= 0f && !float.IsInfinity(value);
}
