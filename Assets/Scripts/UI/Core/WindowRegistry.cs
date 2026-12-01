using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// 창 타입 → 프리팹. "어떤 프리팹을 어떻게 가져오나"만 담당한다. 창의 성격(옵션)은 창 클래스의 [Window]에 있다.
[CreateAssetMenu(fileName = "WindowRegistry", menuName = "Game/Window Registry")]
public class WindowRegistry : ScriptableObject, IWindowLoader
{
    [SerializeField] private List<UIWindow> prefabs = new List<UIWindow>();

    public Awaitable<UIWindow> LoadAsync(Type windowType, CancellationToken cancellationToken)
    {
        // 직접 참조라 바로 끝나지만, 로더가 바뀌어도 호출부가 그대로이도록 비동기 모양을 지킨다.
        var source = new AwaitableCompletionSource<UIWindow>();
        Awaitable<UIWindow> awaitable = source.Awaitable;
        source.SetResult(Find(windowType));
        return awaitable;
    }

    // 목록 검사: 빈 칸, 같은 창이 두 번, windowTypes 중 프리팹이 없는 창, 프리팹의 전환 연출(값, 탭에는 두지 않음),
    // 프리팹 안 재사용 목록의 구성(RecyclingList: 값, 세로 스크롤, Content에 레이아웃 그룹 없음),
    // 프리팹(과 그것이 가리키는 셀·슬롯 프리팹)의 직렬화 참조가 비어 있지 않음(UIReferenceCheck).
    // 비어 있으면 정상(UIRoot.CollectReferenceErrors가 부른다. 씬 구성 검사라 빌드를 막는다).
    public void CollectErrors(IEnumerable<Type> windowTypes, List<string> errors)
    {
        var seen = new HashSet<Type>();
        var checkedRoots = new HashSet<GameObject>(); // 참조 검사가 이미 본 프리팹(창들이 같은 셀 프리팹을 가리킨다)
        for (int i = 0; i < prefabs.Count; i++)
        {
            if (prefabs[i] == null)
            {
                errors.Add($"[WindowRegistry] {name}: {i}번째 칸이 비어 있습니다.");
                continue;
            }
            if (!seen.Add(prefabs[i].GetType())) errors.Add($"[WindowRegistry] {name}: {prefabs[i].GetType().Name}이(가) 두 번 있습니다.");
            WindowOptions.CollectErrors(prefabs[i].GetType(), errors); // 창 형식의 [Window](구분, 스택 방식…)
            CollectTransitionErrors(prefabs[i], errors);
            CollectListErrors(prefabs[i], errors);
            // 창과 그 창이 가리키는 셀·슬롯 프리팹의 직렬화 참조가 다 채워졌는가(docs/UI_DESIGN.md 10-12).
            UIReferenceCheck.Collect(prefabs[i].gameObject, $"[WindowRegistry] {prefabs[i].GetType().Name}", errors, checkedRoots);
        }

        foreach (Type type in windowTypes)
        {
            if (seen.Contains(type)) continue;
            errors.Add($"[WindowRegistry] {name}에 {type.Name}의 프리팹이 없습니다. 창 프리팹을 목록에 더하세요.");
            WindowOptions.CollectErrors(type, errors);
        }
    }

    // 탭(Exclusive) 창에는 연출을 두지 않는다: 탭 전환은 즉시여야 하고, 옛 탭의 잔상이 새 탭과 겹친다(docs/UI_DESIGN.md 10-9).
    private static void CollectTransitionErrors(UIWindow prefab, List<string> errors)
    {
        var transition = prefab.GetComponent<WindowTransition>();
        if (transition == null) return;

        string owner = prefab.GetType().Name;
        if (WindowOptions.TryRead(prefab.GetType(), out WindowOptions options) && options.Stack == WindowStackMode.Exclusive)
            errors.Add($"[WindowRegistry] {owner}: 탭(Exclusive) 창에는 전환 연출(WindowTransition)을 두지 않습니다.");
        transition.CollectErrors(owner, errors);
    }

    // 줄 위치의 주인은 RecyclingList 하나다(docs/UI_DESIGN.md 10-10). 구성이 틀리면 목록이 비어 보이거나 줄이 겹친다.
    private static void CollectListErrors(UIWindow prefab, List<string> errors)
    {
        foreach (RecyclingList list in prefab.GetComponentsInChildren<RecyclingList>(true))
            list.CollectErrors($"[WindowRegistry] {prefab.GetType().Name}/{list.name}", errors);
    }

    private UIWindow Find(Type windowType)
    {
        foreach (UIWindow prefab in prefabs)
        {
            if (prefab != null && prefab.GetType() == windowType) return prefab;
        }
        return null;
    }
}
