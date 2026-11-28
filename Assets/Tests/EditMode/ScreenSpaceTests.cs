using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

// UI 요소의 화면 비율 자리(ScreenSpace)는 화면 크기(Screen)가 아니라 그 요소의 최상위 Canvas로 잰다.
// 편집 중 게임 뷰가 그려지지 않으면 Screen이 640×480으로 들어와 바닥이 화면 꼭대기로 갔던 결함(2026-11-28)의 시험이다:
// Canvas의 크기와 배율이 무엇이든 앵커가 정한 비율이 그대로 나와야 한다.
[TestFixture]
public class ScreenSpaceTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    private RectTransform Canvas(Vector2 size, float scale)
    {
        var go = new GameObject("Canvas", typeof(RectTransform));
        created.Add(go);
        go.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        var rect = (RectTransform)go.transform;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one * scale;
        return rect;
    }

    private static RectTransform Child(Transform parent, Vector2 anchorMin, Vector2 anchorMax)
    {
        var rect = new GameObject("Child", typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return rect;
    }

    [TestCase(1080f, 1920f, 1f)]
    [TestCase(1080f, 1920f, 0.01f)]
    [TestCase(640f, 480f, 3f)]
    public void Ratio_FollowsTheAnchors_WhateverTheCanvasSizeOrScale(float width, float height, float scale)
    {
        RectTransform canvas = Canvas(new Vector2(width, height), scale);
        RectTransform bottomUi = Child(canvas, new Vector2(0f, 0f), new Vector2(1f, 0.35f));
        RectTransform tabContent = Child(bottomUi, new Vector2(0f, 0.3f), new Vector2(1f, 1f));

        Assert.IsTrue(ScreenSpace.TryNormalizedRect(bottomUi, out Rect bottom));
        Assert.AreEqual(0.35f, bottom.yMax, 1e-5f);
        Assert.AreEqual(0f, bottom.yMin, 1e-5f);

        Assert.IsTrue(ScreenSpace.TryNormalizedRect(tabContent, out Rect tab));
        Assert.AreEqual(0.105f, tab.yMin, 1e-5f, "0.35 × 0.3");
        Assert.AreEqual(0.35f, tab.yMax, 1e-5f);
        Assert.AreEqual(0f, tab.xMin, 1e-5f);
        Assert.AreEqual(1f, tab.xMax, 1e-5f);
    }

    // 중간에 Canvas가 겹쳐 있어도(HUD의 하위 Canvas) 최상위 Canvas 기준이다.
    [Test]
    public void Ratio_UsesTheRootCanvas_ThroughNestedCanvases()
    {
        RectTransform canvas = Canvas(new Vector2(1080f, 1920f), 1f);
        RectTransform nested = Child(canvas, new Vector2(0f, 0.5f), new Vector2(1f, 1f));
        nested.gameObject.AddComponent<Canvas>();
        RectTransform inner = Child(nested, new Vector2(0f, 0f), new Vector2(1f, 0.5f));

        Assert.IsTrue(ScreenSpace.TryNormalizedRect(inner, out Rect r));
        Assert.AreEqual(0.5f, r.yMin, 1e-5f);
        Assert.AreEqual(0.75f, r.yMax, 1e-5f);
    }

    [Test]
    public void NoCanvas_OrNoSize_CannotBeMeasured()
    {
        Assert.IsFalse(ScreenSpace.TryNormalizedRect(null, out _));

        var loose = new GameObject("Loose", typeof(RectTransform));
        created.Add(loose);
        Assert.IsFalse(ScreenSpace.TryNormalizedRect((RectTransform)loose.transform, out _), "Canvas 밖");

        RectTransform empty = Canvas(Vector2.zero, 1f);
        Assert.IsFalse(ScreenSpace.TryNormalizedRect(Child(empty, Vector2.zero, Vector2.one), out _), "크기 없는 Canvas");
    }
}
