using System;
using System.Collections.Generic;
using NUnit.Framework;

// 고정 높이 세로 목록의 자리 계산(docs/UI_DESIGN.md 10-10). 지금 값이 아니라 불변식을 극단값으로 본다:
// 보이는 줄은 모두 묶이고, 묶는 줄 수는 Capacity를 넘지 않으며, 범위는 [0, 줄 수) 안이다.
[TestFixture]
public class ListLayoutTests
{
    private static readonly ListLayout[] Layouts =
    {
        new ListLayout(84f, 8f, 0f, 0f),        // 장비 탭의 모양
        new ListLayout(110f, 10f, 10f, 10f),    // 스킬 관리 창의 모양
        new ListLayout(1f, 0f, 0f, 0f),         // 간격 없음, 아주 작은 줄
        new ListLayout(0.5f, 37.25f, 3f, 0f),   // 간격 > 줄 높이
        new ListLayout(1000f, 0f, 500f, 2000f), // 창보다 큰 줄, 큰 여백
    };

    // 줄 i가 창 (scrollTop, scrollTop + viewport)와 겹치는가. 구현과 따로, 정의대로 double로 계산한다.
    private static bool IsVisible(ListLayout layout, int index, double scrollTop, double viewport)
    {
        double top = layout.PaddingTop + index * ((double)layout.RowHeight + layout.Spacing);
        return top + layout.RowHeight > scrollTop && top < scrollTop + viewport;
    }

    private static void Check(ListLayout layout, int rows, float scrollTop, float viewport)
    {
        layout.GetBoundRange(rows, scrollTop, viewport, out int first, out int count);
        bool ok = first >= 0 && count >= 0 && first + count <= rows && count <= layout.Capacity(viewport);
        int missed = -1;
        for (int i = 0; ok && i < rows; i++)
        {
            if (IsVisible(layout, i, scrollTop, viewport) && (i < first || i >= first + count))
            {
                missed = i;
                ok = false;
            }
        }
        if (!ok)
        {
            Assert.Fail($"줄 {rows}, 스크롤 {scrollTop}, 창 {viewport}, 모양 ({layout.RowHeight}, {layout.Spacing}, {layout.PaddingTop}, {layout.PaddingBottom}): " +
                        $"묶음 [{first}, {first + count}), 상한 {layout.Capacity(viewport)}, 놓친 보이는 줄 {missed}");
        }
    }

    [Test]
    public void BoundRange_CoversEveryVisibleRow_WithinCapacity_InsideTheList()
    {
        int[] rowCounts = { 1, 2, 3, 7, 100 };
        foreach (ListLayout layout in Layouts)
        {
            double stride = (double)layout.RowHeight + layout.Spacing;
            float[] viewports =
            {
                layout.RowHeight * 0.25f, layout.RowHeight, (float)stride, (float)(stride * 3), (float)(stride * 3) + 0.001f, 456f, 5000f,
            };
            foreach (int rows in rowCounts)
            {
                foreach (float viewport in viewports)
                {
                    double content = layout.ContentHeight(rows);
                    // 위로 넘친 탄성부터 아래로 넘친 탄성까지 칸의 1/8씩(줄 경계를 정확히 지난다), 그리고 무작위 위치.
                    for (double scroll = -viewport - stride; scroll <= content + stride; scroll += stride / 8)
                        Check(layout, rows, (float)scroll, viewport);
                    var random = new Random(rows * 7919 + (int)(viewport * 31));
                    for (int i = 0; i < 300; i++)
                        Check(layout, rows, (float)(-viewport + random.NextDouble() * (content + 2 * viewport)), viewport);
                }
            }
        }
    }

    // 셀 수의 상한은 줄 수가 아니라 창 크기를 따른다(창과 겹칠 수 있는 줄 수 + 위아래 여유 한 줄씩).
    [Test]
    public void Capacity_FollowsTheViewport_NotTheRowCount()
    {
        var layout = new ListLayout(84f, 8f, 0f, 0f);
        Assert.AreEqual(0, layout.Capacity(0f), "배치 전(창 높이 0)에는 묶지 않는다");
        Assert.AreEqual(0, layout.Capacity(-10f));
        Assert.AreEqual(0, layout.Capacity(float.NaN));

        foreach (float viewport in new[] { 1f, 84f, 92f, 456f, 2340f })
        {
            int strictMax = (int)Math.Ceiling((viewport + 84.0) / 92.0);
            Assert.That(layout.Capacity(viewport), Is.InRange(strictMax, strictMax + 2), $"창 {viewport}");
        }

        layout.GetBoundRange(1_000_000, 0f, 456f, out _, out int boundOfMillion);
        layout.GetBoundRange(10, 0f, 456f, out _, out int boundOfTen);
        Assert.AreEqual(layout.Capacity(456f), boundOfMillion, "백만 줄이어도 창에 걸리는 만큼");
        Assert.AreEqual(boundOfTen, boundOfMillion);
    }

    [Test]
    public void EmptyList_OrUnlaidViewport_BindsNothing()
    {
        var layout = new ListLayout(84f, 8f, 4f, 6f);
        layout.GetBoundRange(0, 0f, 456f, out int first, out int count);
        Assert.AreEqual((0, 0), (first, count));
        layout.GetBoundRange(10, 0f, 0f, out first, out count);
        Assert.AreEqual((0, 0), (first, count));
        layout.GetBoundRange(-3, 0f, 456f, out first, out count);
        Assert.AreEqual((0, 0), (first, count));
    }

    [Test]
    public void NaNScroll_IsTheTop()
    {
        var layout = new ListLayout(84f, 8f, 0f, 0f);
        layout.GetBoundRange(100, float.NaN, 456f, out int first, out int count);
        Assert.AreEqual(0, first);
        Assert.AreEqual(layout.Capacity(456f), count);
    }

    [Test]
    public void ContentHeight_AndRowTop_FollowTheDefinition()
    {
        var layout = new ListLayout(110f, 10f, 10f, 20f);
        Assert.AreEqual(30f, layout.ContentHeight(0), "줄이 없으면 여백뿐");
        Assert.AreEqual(30f, layout.ContentHeight(-1));
        Assert.AreEqual(10f + 110f + 20f, layout.ContentHeight(1));
        Assert.AreEqual(10f + 3 * 110f + 2 * 10f + 20f, layout.ContentHeight(3));
        Assert.AreEqual(10f, layout.RowTop(0));
        Assert.AreEqual(10f + 2 * 120f, layout.RowTop(2));
        Assert.AreEqual(layout.RowTop(2) + 110f + 20f, layout.ContentHeight(3), "끝 줄 아래는 아래 여백");
    }

    // 큰 줄 수: index는 double로 계산해 잃지 않는다. 끝으로 스크롤하면 끝 줄이 묶이고 범위는 목록 안이다.
    [Test]
    public void HugeLists_KeepTheirIndices()
    {
        var layout = new ListLayout(84f, 8f, 0f, 0f);
        foreach (int rows in new[] { 1_000_000, int.MaxValue })
        {
            float end = layout.ContentHeight(rows) - 456f;
            layout.GetBoundRange(rows, end, 456f, out int first, out int count);
            Assert.That(count, Is.GreaterThan(0));
            Assert.That(first + (long)count, Is.LessThanOrEqualTo(rows), $"줄 {rows}");
            Assert.AreEqual(rows - 1, first + count - 1, $"줄 {rows}: 끝까지 내리면 끝 줄이 묶인다");
        }

        layout.GetBoundRange(1_000_000, layout.RowTop(500_000), 456f, out int middle, out int middleCount);
        Assert.That(500_000, Is.InRange(middle, middle + middleCount - 1));
    }

    // 알려진 한계: 위치는 RectTransform이 float라 내용 높이 약 1천만 단위까지만 1단위 안이다(줄 높이 84 + 간격 8이면 약 10만 줄).
    [Test]
    public void RowPositions_StayWithinOneUnit_UpToAHundredThousandRows()
    {
        var layout = new ListLayout(84f, 8f, 0f, 0f);
        for (int row = 0; row <= 100_000; row += 997)
            Assert.That(Math.Abs(layout.RowTop(row) - row * 92.0), Is.LessThanOrEqualTo(1.0), $"줄 {row}");
    }

    [Test]
    public void InvalidValues_AreRejected_ByTheConstructorAndTheCheck()
    {
        float[] badHeights = { 0f, -1f, float.NaN, float.PositiveInfinity };
        foreach (float h in badHeights)
            Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(h, 0f, 0f, 0f), $"줄 높이 {h}");
        float[] badOthers = { -1f, float.NaN, float.PositiveInfinity };
        foreach (float v in badOthers)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(10f, v, 0f, 0f), $"간격 {v}");
            Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(10f, 0f, v, 0f), $"위 여백 {v}");
            Assert.Throws<ArgumentOutOfRangeException>(() => new ListLayout(10f, 0f, 0f, v), $"아래 여백 {v}");
        }
        Assert.DoesNotThrow(() => new ListLayout(0.001f, 0f, 0f, 0f), "간격·여백 0은 맞는 값");

        var errors = new List<string>();
        ListLayout.CollectErrors("목록", 0f, -1f, float.NaN, float.NegativeInfinity, errors);
        Assert.AreEqual(4, errors.Count, string.Join("\n", errors));
        errors.Clear();
        ListLayout.CollectErrors("목록", 84f, 0f, 0f, 0f, errors);
        CollectionAssert.IsEmpty(errors);
    }
}
