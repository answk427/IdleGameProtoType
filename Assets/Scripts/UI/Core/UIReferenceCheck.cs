using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// 화면 UI의 직렬화 참조 검사(docs/UI_DESIGN.md 10-12). 창·HUD·셀 프리팹의 화면 컴포넌트가 가진 참조 칸은 모두 채워져 있어야 한다.
// 비워도 되는 칸은 [OptionalReference]로 표시한다. 창 목록 검사(WindowRegistry.CollectErrors)와 UIRoot의 참조 검사가 부르므로
// 빌드 전(씬 구성 검사: 실패하면 빌드가 멈춘다), 시작할 때(Prepare), 시험이 같은 검사를 쓴다.
//
// 이유: 씬과 데이터는 구성 검사가 빠진 연결을 막는데, 프리팹 안의 참조는 보는 곳이 없어서 View마다 `if (x != null)`로 참고 넘어갔다.
// 그러면 연결이 빠진 프리팹이 에러 없이 빈 화면이 된다. 검사가 막으면 View는 참조가 있다고 믿고 쓴다(없으면 바로 드러난다).
//
// - 보는 컴포넌트: 이 어셈블리(화면 UI)의 MonoBehaviour. 유니티·TMP 컴포넌트의 칸(버튼의 Navigation 등)은 보지 않는다.
// - 보는 칸: 유니티가 직렬화하는 칸(public 또는 [SerializeField], static·readonly·[NonSerialized] 아님) 가운데 UnityEngine.Object를 가리키는 것,
//   그 배열·목록, 이 어셈블리의 [Serializable] 묶음 안의 같은 칸(업그레이드 줄 정의, 탭 정의).
// - 칸이 다른 프리팹(셀, 슬롯, 탭 버튼)을 가리키면 그 프리팹도 본다(같은 것을 두 번 보지 않는다).
// - 스크립트가 빠진 컴포넌트(Missing Script)도 오류다.
public static class UIReferenceCheck
{
    private const BindingFlags DeclaredFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Assembly ScreenAssembly = typeof(UIReferenceCheck).Assembly;

    // root 아래(꺼진 것 포함)의 빈 참조를 errors에 더한다. owner는 문장의 머리(누구의 것인지).
    // visited: 이미 본 루트. 한 번의 검사(창 목록 전체, HUD)에서 같은 것을 넘겨 같은 프리팹을 두 번 보지 않게 한다.
    public static void Collect(GameObject root, string owner, List<string> errors, HashSet<GameObject> visited)
    {
        if (errors == null) throw new ArgumentNullException(nameof(errors));
        if (visited == null) throw new ArgumentNullException(nameof(visited));
        if (root == null || !visited.Add(root)) return;

        GameObject top = root.transform.root.gameObject;
        foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component == null)
            {
                errors.Add($"{owner}: {root.name} 아래에 스크립트가 빠진 컴포넌트(Missing Script)가 있습니다.");
                continue;
            }

            Type type = component.GetType();
            if (type.Assembly != ScreenAssembly) continue;

            string where = $"{owner}: {type.Name}({PathOf(component.transform, root.transform)})";
            CollectFields(component, type, where, owner, top, errors, visited);
        }
    }

    // target의 직렬화 칸을 본다(이 어셈블리에서 선언한 것만: 유니티 기반 형식의 칸은 보지 않는다).
    private static void CollectFields(object target, Type type, string where, string owner, GameObject top, List<string> errors,
        HashSet<GameObject> visited)
    {
        for (Type declaring = type; declaring != null && declaring.Assembly == ScreenAssembly; declaring = declaring.BaseType)
        {
            foreach (FieldInfo field in declaring.GetFields(DeclaredFields))
            {
                if (!IsSerialized(field)) continue;

                bool optional = field.IsDefined(typeof(OptionalReferenceAttribute), false);
                CollectValue(field.GetValue(target), field.FieldType, $"{where}.{field.Name}", optional, owner, top, errors, visited);
            }
        }
    }

    private static void CollectValue(object value, Type declared, string label, bool optional, string owner, GameObject top, List<string> errors,
        HashSet<GameObject> visited)
    {
        if (typeof(UnityEngine.Object).IsAssignableFrom(declared))
        {
            var reference = value as UnityEngine.Object;
            if (reference == null) // 유니티의 == (연결이 없거나 가리키던 것이 사라짐)
            {
                if (!optional) errors.Add($"{label}이(가) 비어 있습니다. 프리팹에서 연결하세요(비워도 되는 칸이면 [OptionalReference]).");
                return;
            }
            Follow(reference, owner, top, errors, visited);
            return;
        }

        Type element = ElementTypeOf(declared);
        if (element != null)
        {
            if (!(value is IList list) || !IsChecked(element)) return;
            for (int i = 0; i < list.Count; i++) CollectValue(list[i], element, $"{label}[{i}]", optional, owner, top, errors, visited);
            return;
        }

        if (value != null && IsSerializableBundle(declared)) CollectFields(value, declared, label, owner, top, errors, visited);
    }

    // 가리키는 것이 지금 보는 것 바깥의 프리팹이면(셀, 슬롯, 탭 버튼) 그것도 본다.
    private static void Follow(UnityEngine.Object reference, string owner, GameObject top, List<string> errors, HashSet<GameObject> visited)
    {
        GameObject target = reference is Component component ? component.gameObject : reference as GameObject;
        if (target == null) return; // 그림, 소리, 글꼴 같은 에셋

        GameObject targetTop = target.transform.root.gameObject;
        if (targetTop != top) Collect(targetTop, $"{owner} → {targetTop.name}", errors, visited);
    }

    private static bool IsSerialized(FieldInfo field) =>
        !field.IsStatic && !field.IsInitOnly && !field.IsLiteral && !field.IsNotSerialized &&
        (field.IsPublic || field.IsDefined(typeof(SerializeField), false));

    // 배열·List<T>의 원소 형식. 아니면 null.
    private static Type ElementTypeOf(Type type)
    {
        if (type.IsArray) return type.GetElementType();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) return type.GetGenericArguments()[0];
        return null;
    }

    private static bool IsChecked(Type type) => typeof(UnityEngine.Object).IsAssignableFrom(type) || IsSerializableBundle(type);

    // 이 어셈블리의 [Serializable] 묶음(클래스·구조체). 안의 참조 칸을 본다.
    private static bool IsSerializableBundle(Type type) =>
        type.Assembly == ScreenAssembly && !type.IsEnum && !type.IsPrimitive && type.IsSerializable &&
        !typeof(UnityEngine.Object).IsAssignableFrom(type);

    // root부터 그 오브젝트까지의 이름 길(프리팹에서 찾을 수 있게).
    private static string PathOf(Transform transform, Transform root)
    {
        string path = transform.name;
        while (transform != root && transform.parent != null)
        {
            transform = transform.parent;
            path = transform.name + "/" + path;
        }
        return path;
    }
}
