using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// 고정 높이 세로 목록의 재사용 스크롤(docs/UI_DESIGN.md 10-10). ScrollRect와 같은 오브젝트에 붙인다.
// 줄이 몇 개든 셀은 화면에 걸릴 수 있는 만큼(ListLayout.Capacity)만 만들고, 스크롤로 밖에 나간 셀을 새로 들어온 줄로 옮겨 다시 묶는다.
// 그래서 여는 비용과 다시 그리는 비용이 데이터 크기가 아니라 화면 크기를 따른다.
//
// - 줄 위치의 주인은 이것 하나다. 줄 높이·간격·여백은 이 프리팹 필드이고, 내용(Content)의 앵커·높이와 셀의 자리·크기를 이것이 정한다
//   (셀 프리팹의 높이는 덮어쓴다). Content에 레이아웃 그룹·크기 맞춤을 두지 않는다: 위치의 주인이 둘이 된다(창 목록 검사가 막는다).
// - 셀은 상태를 갖지 않는다. 묶을 때(bind) 그 줄의 표시값을 전부 다시 쓴다. 재사용된 셀에 앞 줄의 상태가 남지 않게.
//   줄의 값은 창(View)이 들고 있다가 bind에서 읽는다.
// - 갱신 신호는 ScrollRect.onValueChanged 하나다. ScrollRect가 LateUpdate에서 위치·내용 경계·뷰 경계 중 하나가 바뀌면 부르므로
//   스크롤과 뷰포트 크기 변화(SafeArea, 회전)를 같이 받는다(uGUI 소스와 시험으로 확인). 이것에는 Update가 없다(창 규칙).
// - 계산은 Content·Viewport의 로컬 단위라 창 전환 연출의 크기 변화(WindowTransition)와 무관하다.
// - 줄을 지나는 스크롤에서 할당이 없다(셀을 새로 만들 때만, 시험).
[RequireComponent(typeof(ScrollRect))]
[DisallowMultipleComponent]
public sealed class RecyclingList : MonoBehaviour
{
    private const int Unbound = -1;

    [Tooltip("줄 하나의 높이(목록 내용의 로컬 단위, 0보다 크다). 셀 프리팹의 높이는 이 값으로 덮어쓴다")]
    [SerializeField] private float rowHeight = 100f;
    [Tooltip("줄 사이 간격(0 이상)")]
    [SerializeField] private float spacing;
    [Tooltip("내용 가장자리의 여백(0 이상). 위·아래는 첫 줄 위와 끝 줄 아래, 왼쪽·오른쪽은 줄의 양옆")]
    [SerializeField] private RectOffset padding = new RectOffset();

    private ScrollRect scrollRect;
    private RectTransform content;
    private RectTransform viewport;
    private ListLayout layout;
    private Component cellPrefab;
    private Action<Component, int> bind;
    private bool broken; // 구성이 틀려 시작하지 못했다(에러를 남겼다). 목록은 비어 보인다.

    // 만든 셀, 셀의 View, 셀이 묶인 줄(Unbound = 쉬는 중). 같은 번호가 같은 셀이다.
    private readonly List<RectTransform> cells = new List<RectTransform>();
    private readonly List<Component> cellViews = new List<Component>();
    private readonly List<int> cellRows = new List<int>();

    private int rowCount;
    private int boundFirst;
    private int boundCount;

    public int RowCount => rowCount;
    // 만든 셀 수(진단·시험). 줄 수와 무관하게 Capacity를 넘지 않는다.
    public int CellCount => cells.Count;

    // 창의 OnInitialize에서 한 번. bindCell(셀, 줄)은 그 줄의 표시값을 셀에 전부 쓴다.
    public void Initialize<TCell>(TCell prefab, Action<TCell, int> bindCell) where TCell : Component
    {
        if (bind != null || broken) throw new InvalidOperationException($"[RecyclingList] {name}: Initialize는 한 번만 부른다.");
        if (prefab == null) throw new ArgumentNullException(nameof(prefab));
        if (bindCell == null) throw new ArgumentNullException(nameof(bindCell));

        var errors = new List<string>();
        CollectErrors($"[RecyclingList] {name}", errors);
        if (errors.Count > 0)
        {
            broken = true;
            foreach (string error in errors) Debug.LogError(error, this);
            return;
        }

        scrollRect = GetComponent<ScrollRect>();
        content = scrollRect.content;
        viewport = ViewportOf(scrollRect);
        layout = new ListLayout(rowHeight, spacing, padding.top, padding.bottom);
        cellPrefab = prefab;
        bind = (cell, row) => bindCell((TCell)cell, row);

        // 내용은 뷰포트 맨 위에 붙어 아래로 자란다: anchoredPosition.y = 스크롤 위치(ListLayout의 scrollTop).
        content.anchorMin = new Vector2(content.anchorMin.x, 1f);
        content.anchorMax = new Vector2(content.anchorMax.x, 1f);
        content.pivot = new Vector2(content.pivot.x, 1f);
        SetContentHeight();
        scrollRect.onValueChanged.AddListener(OnScrolled);
    }

    // 데이터가 바뀌었다: 줄 수를 정하고, 묶인 줄은 값이 바뀌었을 수 있어 전부 다시 묶는다. 스크롤 위치는 그대로다
    // (줄이 줄어 끝을 넘으면 ScrollRect가 다음 LateUpdate에 끌어오고, 그 신호로 다시 맞춘다).
    public void SetCount(int count)
    {
        if (!Ready()) return;
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "줄 수는 0 이상이다.");

        rowCount = count;
        SetContentHeight();
        UpdateBinding(rebindAll: true);
    }

    // 줄 하나의 값이 바뀌었다: 그 줄이 묶여 있으면(화면에 걸려 있으면) 다시 묶는다. 아니면 할 일이 없다(나중에 묶을 때 읽는다).
    public void Rebind(int row)
    {
        if (!Ready()) return;
        int cell = CellOf(row);
        if (cell >= 0) bind(cellViews[cell], row);
    }

    // 스크롤 위치·뷰포트 크기에 맞춰 묶을 줄을 다시 정한다. ScrollRect.onValueChanged가 부른다(시험은 직접 부른다).
    public void Refresh()
    {
        if (!Ready()) return;
        UpdateBinding(rebindAll: false);
    }

    // 구성 검사(창 목록 검사 WindowRegistry.CollectErrors와 Initialize가 부른다. 씬 구성 검사라 빌드를 막는다).
    public void CollectErrors(string owner, List<string> errors)
    {
        ListLayout.CollectErrors(owner, rowHeight, spacing, padding.top, padding.bottom, errors);
        if (padding.left < 0 || padding.right < 0) errors.Add($"{owner}: 왼쪽·오른쪽 여백({padding.left}, {padding.right})은 0 이상이어야 합니다.");

        var scroll = GetComponent<ScrollRect>();
        if (scroll == null)
        {
            errors.Add($"{owner}: 같은 오브젝트에 ScrollRect가 없습니다.");
            return;
        }
        if (scroll.horizontal || !scroll.vertical) errors.Add($"{owner}: 세로로만 스크롤해야 합니다(ScrollRect의 Horizontal 끔, Vertical 켬).");
        if (scroll.content == null)
        {
            errors.Add($"{owner}: ScrollRect의 Content가 비어 있습니다.");
            return;
        }
        if (scroll.content.parent != ViewportOf(scroll)) errors.Add($"{owner}: Content는 뷰포트의 바로 아래 자식이어야 합니다(스크롤 위치 = Content의 위치).");
        if (scroll.content.GetComponent<ILayoutController>() != null)
            errors.Add($"{owner}: Content에 레이아웃 그룹·크기 맞춤(ContentSizeFitter 등)을 두지 않습니다. 줄 위치는 RecyclingList가 정합니다.");
    }

    private static RectTransform ViewportOf(ScrollRect scroll) => scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;

    private void OnScrolled(Vector2 _) => Refresh();

    private bool Ready()
    {
        if (broken) return false;
        if (bind == null) throw new InvalidOperationException($"[RecyclingList] {name}: Initialize 전에 불렸다.");
        return true;
    }

    private void SetContentHeight()
    {
        content.sizeDelta = new Vector2(content.sizeDelta.x, layout.ContentHeight(rowCount));
    }

    private void UpdateBinding(bool rebindAll)
    {
        layout.GetBoundRange(rowCount, content.anchoredPosition.y, viewport.rect.height, out int first, out int count);
        if (!rebindAll && first == boundFirst && count == boundCount) return;
        boundFirst = first;
        boundCount = count;
        int end = first + count;

        // 1) 범위 밖 줄의 셀은 쉬게 한다(아래에서 새 줄에 쓴다).
        for (int i = 0; i < cells.Count; i++)
        {
            if (cellRows[i] != Unbound && (cellRows[i] < first || cellRows[i] >= end)) cellRows[i] = Unbound;
        }

        // 2) 범위 안 줄마다: 이미 묶인 셀이 있으면 그대로(데이터가 바뀌었으면 다시 묶기), 없으면 쉬는 셀이나 새 셀에 묶는다.
        int nextFree = 0;
        for (int row = first; row < end; row++)
        {
            int cell = CellOf(row);
            if (cell >= 0)
            {
                if (rebindAll) bind(cellViews[cell], row);
                continue;
            }

            cell = TakeFreeCell(ref nextFree);
            cellRows[cell] = row;
            cells[cell].anchoredPosition = new Vector2((padding.left - padding.right) * 0.5f, -layout.RowTop(row));
            SetActive(cell, true);
            bind(cellViews[cell], row);
        }

        // 3) 남은 쉬는 셀은 끈다.
        for (int i = 0; i < cells.Count; i++)
        {
            if (cellRows[i] == Unbound) SetActive(i, false);
        }
    }

    // 셀은 수가 적어(화면에 걸리는 줄 + 여유) 차례로 찾는다.
    private int CellOf(int row)
    {
        for (int i = 0; i < cellRows.Count; i++)
        {
            if (cellRows[i] == row) return i;
        }
        return -1;
    }

    // 쉬는 셀을 앞에서부터 찾고, 없으면 만든다. 같은 갱신 안에서는 앞쪽을 다시 볼 필요가 없어 위치(nextFree)를 이어 간다.
    private int TakeFreeCell(ref int nextFree)
    {
        for (; nextFree < cells.Count; nextFree++)
        {
            if (cellRows[nextFree] == Unbound) return nextFree++;
        }

        Component view = Instantiate(cellPrefab, content);
        var rect = (RectTransform)view.transform;
        // 위쪽에 붙고 가로는 여백 안을 채운다. 높이는 줄 높이.
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(-(padding.left + padding.right), layout.RowHeight);

        cells.Add(rect);
        cellViews.Add(view);
        cellRows.Add(Unbound);
        nextFree = cells.Count;
        return cells.Count - 1;
    }

    private void SetActive(int cell, bool active)
    {
        GameObject go = cells[cell].gameObject;
        if (go.activeSelf != active) go.SetActive(active);
    }
}
