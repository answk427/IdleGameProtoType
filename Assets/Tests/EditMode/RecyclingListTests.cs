using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints; // AllocatingGCMemory(할당 0 시험)
using UnityEngine.UI;
using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

// 재사용 스크롤(docs/UI_DESIGN.md 10-10)을 실제 ScrollRect로 본다. 지금 값이 아니라 불변식:
// 셀 수는 줄 수가 아니라 창을 따르고, 어느 위치에서도 보이는 줄은 정확히 한 셀에 제자리·제 값으로 묶이며(재사용된 셀에 앞 줄의 값이 남지 않음),
// 줄을 지나는 스크롤은 할당이 없고, 스크롤과 뷰포트 크기 변화는 ScrollRect의 신호 하나로 들어온다. 그리고 실제 창 프리팹 둘이 이것을 쓴다.
[TestFixture]
public class RecyclingListTests
{
    private const float RowHeight = 100f;
    private const float Spacing = 10f;
    private const int PadLeft = 3, PadRight = 9, PadTop = 5, PadBottom = 7;
    private const float ViewWidth = 400f, ViewHeight = 500f;

    private static readonly ListLayout Layout = new ListLayout(RowHeight, Spacing, PadTop, PadBottom);

    private readonly List<Object> created = new List<Object>();
    private RectTransform canvasRect;
    private ScrollRect scroll;
    private RectTransform viewport;
    private RectTransform content;
    private RecyclingList list;
    private RectTransform cellTemplate;

    // 셀 → 묶인 줄과 그때 쓴 값. 값은 줄의 데이터(data)에서 온다: 셀이 앞 줄의 값을 들고 있으면 data와 어긋난다.
    private readonly Dictionary<RectTransform, int> boundRow = new Dictionary<RectTransform, int>();
    private readonly Dictionary<RectTransform, int> shownValue = new Dictionary<RectTransform, int>();
    private int[] data = new int[0];
    private int bindCalls;

    [SetUp]
    public void SetUp()
    {
        var canvasObject = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
        created.Add(canvasObject);
        canvasObject.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        canvasRect = (RectTransform)canvasObject.transform;
        canvasRect.sizeDelta = new Vector2(ViewWidth, ViewHeight);

        var listObject = new GameObject("List", typeof(RectTransform));
        listObject.transform.SetParent(canvasRect, false);
        Stretch((RectTransform)listObject.transform);
        viewport = Child("Viewport", listObject.transform);
        Stretch(viewport);
        content = Child("Content", viewport);

        scroll = listObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped; // 두 창 프리팹과 같다
        scroll.inertia = false;

        list = listObject.AddComponent<RecyclingList>();
        Configure(list, RowHeight, Spacing, new RectOffset(PadLeft, PadRight, PadTop, PadBottom));

        cellTemplate = Child("CellTemplate", canvasRect);
        cellTemplate.gameObject.SetActive(false);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
        boundRow.Clear();
        shownValue.Clear();
        bindCalls = 0;
    }

    // ── 셀 수, 자리, 값 ──

    [Test]
    public void TenThousandRows_MakeOnlyTheCellsTheViewNeeds_AndEachVisibleRowSitsInOneCell()
    {
        Start(10_000);
        int capacity = Layout.Capacity(ViewHeight);
        Assert.That(list.CellCount, Is.InRange(1, capacity));
        Assert.AreEqual(Layout.ContentHeight(10_000), content.sizeDelta.y, "내용 높이 = 줄 수의 높이");
        Assert.AreEqual(1f, content.pivot.y, "내용은 뷰포트 맨 위에 붙어 아래로 자란다");

        float end = Layout.ContentHeight(10_000) - ViewHeight;
        for (float top = 0f; top <= end; top += 37f)
        {
            ScrollTo(top);
            AssertBinding(10_000);
        }
        ScrollTo(end);
        AssertBinding(10_000);
        Assert.That(list.CellCount, Is.LessThanOrEqualTo(capacity), "끝까지 내려도 셀은 늘지 않는다");
    }

    // 탄성으로 넘친 위치와 무작위 위치. 셀은 재사용되므로 값이 맞는다 = 앞 줄의 값이 남지 않는다.
    [Test]
    public void AnyScrollPosition_ShowsEveryVisibleRow_WithItsOwnValue()
    {
        Start(1_000);
        float contentHeight = Layout.ContentHeight(1_000);
        var random = new System.Random(5);
        foreach (float top in new[] { -300f, -1f, 0f, contentHeight - ViewHeight, contentHeight - ViewHeight + 1f, contentHeight + 300f })
        {
            ScrollTo(top);
            AssertBinding(1_000);
        }
        for (int i = 0; i < 300; i++)
        {
            ScrollTo((float)(random.NextDouble() * contentHeight));
            AssertBinding(1_000);
        }
    }

    [Test]
    public void CountChanges_ReuseTheCells_AndRebindEveryBoundRow()
    {
        Start(10_000);
        ScrollTo(5_000f);
        int cells = list.CellCount;

        for (int i = 0; i < data.Length; i++) data[i] = -i; // 데이터가 바뀌었다
        bindCalls = 0;
        list.SetCount(10_000);
        Assert.AreEqual(ActiveCells().Count, bindCalls, "묶인 줄은 전부 다시 묶는다");
        AssertBinding(10_000);

        ScrollTo(0f);
        SetData(3);
        list.SetCount(3);
        Assert.AreEqual(3, ActiveCells().Count, "남는 셀은 끈다");
        Assert.AreEqual(Layout.ContentHeight(3), content.sizeDelta.y);
        AssertBinding(3);

        SetData(0);
        list.SetCount(0);
        Assert.AreEqual(0, ActiveCells().Count);
        Assert.AreEqual((float)(PadTop + PadBottom), content.sizeDelta.y, "줄이 없으면 여백뿐");

        SetData(10_000);
        list.SetCount(10_000);
        AssertBinding(10_000);
        Assert.AreEqual(cells, list.CellCount, "다시 늘려도 만든 셀을 쓴다");
    }

    [Test]
    public void Rebind_TouchesOnlyARowThatIsBound()
    {
        Start(10_000);
        bindCalls = 0;

        data[1] = 12345;
        list.Rebind(1);
        Assert.AreEqual(1, bindCalls);
        Assert.AreEqual(12345, shownValue[CellOfRow(1)]);

        list.Rebind(9_000);
        Assert.AreEqual(1, bindCalls, "화면에 없는 줄은 나중에 묶을 때 읽는다");
    }

    // 셀이 들어오고 나가는 스크롤(매 프레임 도는 길)은 할당이 없다. 셀을 처음 만들 때는 빼고 잰다.
    [Test]
    public void ScrollingThroughRows_AllocatesNothing()
    {
        Start(10_000);
        float end = Layout.ContentHeight(10_000) - ViewHeight;
        for (float top = 0f; top <= end; top += 53f) ScrollTo(top); // 준비: 셀을 다 만든다

        Assert.That(() =>
        {
            for (float top = end; top >= 0f; top -= 53f) ScrollTo(top);
            for (float top = 0f; top <= end; top += 53f) ScrollTo(top);
        }, UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory());
    }

    // ── 신호: ScrollRect.onValueChanged 하나 ──
    // ScrollRect는 LateUpdate에서 위치·내용 경계·뷰 경계가 바뀌면 onValueChanged를 부른다(uGUI 소스). 플레이 중에는 엔진이
    // LateUpdate를 부르고, 여기서는 그 함수를 직접 부른다. 뷰포트가 커지면(SafeArea, 회전) 셀이 늘고, 스크롤하면 줄이 따라온다.
    [Test]
    public void ViewportGrowthAndScrolling_ReachTheList_ThroughTheScrollRectSignal()
    {
        Start(10_000);
        LateUpdate(); // 처음 경계를 기록한다
        int before = list.CellCount;

        canvasRect.sizeDelta = new Vector2(ViewWidth, ViewHeight * 2f);
        LateUpdate();
        Assert.That(list.CellCount, Is.GreaterThan(before), "뷰포트가 커지면 셀이 는다");
        Assert.That(list.CellCount, Is.LessThanOrEqualTo(Layout.Capacity(ViewHeight * 2f)));
        AssertBinding(10_000);

        content.anchoredPosition = new Vector2(0f, 4_321f);
        LateUpdate();
        AssertBinding(10_000);
    }

    // ── 구성 ──

    [Test]
    public void Misconfiguration_IsReported()
    {
        var errors = new List<string>();
        list.CollectErrors("목록", errors);
        CollectionAssert.IsEmpty(errors, "시험의 구성은 맞다");

        Configure(list, 0f, -1f, new RectOffset(-1, 0, 0, -2));
        scroll.horizontal = true;
        content.gameObject.AddComponent<VerticalLayoutGroup>();
        list.CollectErrors("목록", errors);
        Assert.AreEqual(6, errors.Count, string.Join("\n", errors)); // 줄 높이, 간격, 아래 여백, 왼쪽 여백, 가로 스크롤, 레이아웃 그룹
        Assert.IsTrue(errors.Any(e => e.Contains("레이아웃 그룹")));

        errors.Clear();
        Configure(list, RowHeight, Spacing, new RectOffset());
        scroll.horizontal = false;
        Object.DestroyImmediate(content.GetComponent<VerticalLayoutGroup>());
        content.gameObject.AddComponent<ContentSizeFitter>();
        list.CollectErrors("목록", errors);
        Assert.AreEqual(1, errors.Count, "크기 맞춤도 위치의 주인이다: " + string.Join("\n", errors));

        errors.Clear();
        Object.DestroyImmediate(content.GetComponent<ContentSizeFitter>());
        content.SetParent(canvasRect, false);
        list.CollectErrors("목록", errors);
        Assert.AreEqual(1, errors.Count, "Content는 뷰포트의 바로 아래: " + string.Join("\n", errors));

        errors.Clear();
        scroll.content = null;
        list.CollectErrors("목록", errors);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
    }

    // 구성이 틀리면 에러를 남기고 목록은 비어 보인다(예외로 창을 깨지 않는다). 빌드는 창 목록 검사가 먼저 막는다.
    [Test]
    public void BrokenList_LogsErrors_AndStaysEmpty()
    {
        content.gameObject.AddComponent<VerticalLayoutGroup>();
        LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("레이아웃 그룹"));
        list.Initialize(cellTemplate, Bind);

        Assert.DoesNotThrow(() => list.SetCount(100));
        Assert.DoesNotThrow(() => list.Refresh());
        Assert.AreEqual(0, list.CellCount);
    }

    [Test]
    public void CallsBeforeInitialize_AndASecondInitialize_Throw()
    {
        Assert.Throws<InvalidOperationException>(() => list.SetCount(1));
        list.Initialize(cellTemplate, Bind);
        Assert.Throws<InvalidOperationException>(() => list.Initialize(cellTemplate, Bind));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.SetCount(-1));
    }

    [Test]
    public void WindowRegistry_ChecksTheListsInsideWindowPrefabs()
    {
        var window = new GameObject("TestPanelWindow", typeof(RectTransform));
        created.Add(window);
        UIWindow prefab = window.AddComponent<TestPanelWindow>();
        list.transform.SetParent(window.transform, false);
        content.gameObject.AddComponent<ContentSizeFitter>();

        var registry = ScriptableObject.CreateInstance<WindowRegistry>();
        created.Add(registry);
        var serialized = new SerializedObject(registry);
        SerializedProperty prefabs = serialized.FindProperty("prefabs");
        prefabs.arraySize = 1;
        prefabs.GetArrayElementAtIndex(0).objectReferenceValue = prefab;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        var errors = new List<string>();
        registry.CollectErrors(new[] { typeof(TestPanelWindow) }, errors);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("TestPanelWindow/List", errors[0]);
    }

    // ── 실제 창 프리팹 ──

    [Test]
    public void EquipmentTab_ShowsTenThousandRows_WithAFewCells()
    {
        var window = InstantiateWindow<EquipmentTabWindow>("Assets/UI/Prefabs/Panels/EquipmentTabWindow.prefab");
        RecyclingList windowList = window.GetComponentInChildren<RecyclingList>(true);
        Assert.IsNotNull(windowList, "장비 탭의 목록은 재사용 스크롤이다");

        var rows = new List<EquipmentRow>();
        for (int i = 0; i < 10_000; i++) rows.Add(new EquipmentRow(i, "장비 " + i, EquipmentGrade.Common, "x" + i, "", i % 2 == 0));
        window.SetRows(rows);
        rows.Clear(); // View는 사본을 쓴다

        int cells = window.GetComponentsInChildren<EquipmentListItem>(true).Length;
        Assert.That(cells, Is.InRange(1, 20), "만 줄이어도 셀은 화면에 걸리는 만큼");

        RectTransform windowContent = windowList.GetComponent<ScrollRect>().content;
        windowContent.anchoredPosition = new Vector2(0f, windowContent.sizeDelta.y);
        windowList.Refresh();
        string[] shown = window.GetComponentsInChildren<EquipmentListItem>(false)
            .SelectMany(item => item.GetComponentsInChildren<TextMeshProUGUI>()).Select(t => t.text).ToArray();
        CollectionAssert.Contains(shown, "장비 9999", "끝까지 내리면 끝 줄이 보인다");
        CollectionAssert.DoesNotContain(shown, "장비 0", "첫 줄의 셀은 다른 줄에 쓰였다");
        Assert.AreEqual(cells, window.GetComponentsInChildren<EquipmentListItem>(true).Length);
    }

    // 스킬 관리 창: Presenter처럼 줄마다 상태를 준다. 셀은 그 줄의 상태(배움, 배울 수 있음, 선택)를 보인다.
    // 선택한 줄의 셀이 다른 줄에 다시 쓰이면 선택 표시는 따라가지 않는다(셀은 상태를 갖지 않는다).
    [Test]
    public void SkillManage_ShowsTenThousandRows_AndStateFollowsTheRow_NotTheCell()
    {
        var window = InstantiateWindow<SkillManageWindow>("Assets/UI/Prefabs/Panels/SkillManagePopup.prefab", new Vector2(1080f, 2340f));
        RecyclingList windowList = window.GetComponentInChildren<RecyclingList>(true);
        Assert.IsNotNull(windowList, "스킬 관리 창의 목록은 재사용 스크롤이다");

        var rows = new List<SkillRowModel>();
        for (int i = 1; i <= 10_000; i++) rows.Add(new SkillRowModel(i, null, "스킬 " + i, "Lv." + i));
        window.SetSkills(rows);
        for (int i = 1; i <= 10_000; i++) window.SetSkillLearned(i, i % 2 == 0);
        for (int i = 1; i <= 10_000; i++) window.SetSkillLearnable(i, i % 3 == 0);
        window.SetSelectedSkill(1);

        Assert.That(window.GetComponentsInChildren<SkillListItem>(true).Length, Is.InRange(1, 20), "만 줄이어도 셀은 화면에 걸리는 만큼");
        SkillListItem[] atTop = window.GetComponentsInChildren<SkillListItem>(false);
        Assert.IsTrue(atTop.Any(item => item.SkillId == 1), "맨 위에서는 첫 줄이 보인다");
        AssertRowState(atTop, selectedSkillId: 1);

        RectTransform windowContent = windowList.GetComponent<ScrollRect>().content;
        windowContent.anchoredPosition = new Vector2(0f, windowContent.sizeDelta.y);
        windowList.Refresh();
        SkillListItem[] atEnd = window.GetComponentsInChildren<SkillListItem>(false);
        Assert.IsTrue(atEnd.Any(item => item.SkillId == 10_000), "끝까지 내리면 끝 줄이 보인다");
        Assert.IsFalse(atEnd.Any(item => item.SkillId == 1));
        AssertRowState(atEnd, selectedSkillId: 1); // 첫 줄의 선택이 그 셀을 다시 쓴 줄로 따라가지 않는다

        windowContent.anchoredPosition = Vector2.zero;
        windowList.Refresh();
        AssertRowState(window.GetComponentsInChildren<SkillListItem>(false), selectedSkillId: 1);
    }

    // 시험의 줄 상태: 짝수 id는 배움(아이콘 흰색, 아니면 회색), 3의 배수는 배울 수 있음(레드닷), 선택은 하나.
    private static void AssertRowState(IEnumerable<SkillListItem> items, int selectedSkillId)
    {
        foreach (SkillListItem item in items)
        {
            int id = item.SkillId;
            Assert.AreEqual(id == selectedSkillId, IsSelected(item), $"스킬 {id}의 선택 표시");
            Assert.AreEqual(id % 3 == 0, IsLearnableBadgeOn(item), $"스킬 {id}의 레드닷");
            Assert.AreEqual(id % 2 == 0 ? Color.white : Color.gray, ((Image)Field(item, "iconImage")).color, $"스킬 {id}의 배움 표시");
        }
    }

    // ── 도우미 ──

    private void Start(int rows)
    {
        SetData(rows);
        list.Initialize(cellTemplate, Bind);
        list.SetCount(rows);
    }

    private void SetData(int rows)
    {
        data = new int[rows];
        for (int i = 0; i < rows; i++) data[i] = i * 3 + 1;
    }

    private void Bind(RectTransform cell, int row)
    {
        boundRow[cell] = row;
        shownValue[cell] = data[row];
        bindCalls++;
    }

    private void ScrollTo(float top)
    {
        content.anchoredPosition = new Vector2(0f, top);
        list.Refresh();
    }

    private void LateUpdate()
    {
        typeof(ScrollRect).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(scroll, null);
    }

    private List<RectTransform> ActiveCells()
    {
        var cells = new List<RectTransform>();
        foreach (Transform child in content)
            if (child.gameObject.activeSelf) cells.Add((RectTransform)child);
        return cells;
    }

    private RectTransform CellOfRow(int row) => ActiveCells().Single(c => boundRow[c] == row);

    // 묶인 셀이 정의와 맞는가: 보이는 줄은 모두 셀 하나에, 셀은 제자리·제 크기, 값은 그 줄의 데이터.
    private void AssertBinding(int rowCount)
    {
        float top = content.anchoredPosition.y;
        float height = viewport.rect.height;
        List<RectTransform> cells = ActiveCells();
        var rowsShown = new HashSet<int>();
        foreach (RectTransform cell in cells)
        {
            int row = boundRow[cell];
            Assert.That(row, Is.InRange(0, rowCount - 1));
            Assert.IsTrue(rowsShown.Add(row), $"줄 {row}이 두 셀에 있다");
            Assert.AreEqual(data[row], shownValue[cell], $"줄 {row}의 셀은 그 줄의 값을 보인다");
            Assert.AreEqual(-Layout.RowTop(row), cell.anchoredPosition.y, 1e-3f, $"줄 {row}의 자리");
            Assert.AreEqual((PadLeft - PadRight) * 0.5f, cell.anchoredPosition.x, 1e-3f);
            Assert.AreEqual(new Vector2(-(PadLeft + PadRight), RowHeight), cell.sizeDelta);
            Assert.AreEqual(new Vector2(0f, 1f), cell.anchorMin);
            Assert.AreEqual(new Vector2(1f, 1f), cell.anchorMax);
        }
        for (int row = 0; row < rowCount; row++)
        {
            double rowTop = Layout.RowTop(row);
            bool visible = rowTop + RowHeight > top && rowTop < top + height;
            if (visible) Assert.IsTrue(rowsShown.Contains(row), $"스크롤 {top}: 보이는 줄 {row}이 묶이지 않았다");
        }
    }

    // 창 루트를 캔버스에 꽉 채운다. 기본 크기는 탭 내용 영역과 비슷하다(1080 × 약 570).
    private TWindow InstantiateWindow<TWindow>(string path, Vector2? canvasSize = null) where TWindow : UIWindow
    {
        var prefab = AssetDatabase.LoadAssetAtPath<TWindow>(path);
        Assert.IsNotNull(prefab, path);
        canvasRect.sizeDelta = canvasSize ?? new Vector2(1080f, 570f);
        TWindow window = Object.Instantiate(prefab, canvasRect);
        var rect = (RectTransform)window.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        typeof(UIWindow).GetMethod("NotifyInitialized", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(window, new object[] { TestUISettings.Create() });
        return window;
    }

    private static bool IsSelected(SkillListItem item) => ((Image)Field(item, "selectedHighlight")).enabled;

    private static bool IsLearnableBadgeOn(SkillListItem item) => ((GameObject)Field(item, "learnableBadge")).activeSelf;

    private static object Field(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);

    private RectTransform Child(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private static void Configure(RecyclingList target, float rowHeight, float spacing, RectOffset padding)
    {
        var serialized = new SerializedObject(target);
        serialized.FindProperty("rowHeight").floatValue = rowHeight;
        serialized.FindProperty("spacing").floatValue = spacing;
        SerializedProperty pad = serialized.FindProperty("padding");
        pad.FindPropertyRelative("m_Left").intValue = padding.left;
        pad.FindPropertyRelative("m_Right").intValue = padding.right;
        pad.FindPropertyRelative("m_Top").intValue = padding.top;
        pad.FindPropertyRelative("m_Bottom").intValue = padding.bottom;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
