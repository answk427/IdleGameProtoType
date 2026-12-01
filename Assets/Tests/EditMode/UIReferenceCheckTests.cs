using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// 화면 UI의 직렬화 참조 검사(docs/UI_DESIGN.md 10-12): 창·HUD·셀 프리팹의 참조 칸은 모두 채워져 있어야 하고, 비워도 되는 칸만
// [OptionalReference]다. View가 `if (x != null)`로 참고 넘어가던 것을 검사 하나로 바꿨다(빠진 연결이 에러 없이 빈 화면이 되지 않게).
// - 무엇을 잡는가: 빈 칸, 배열의 빈 원소, [Serializable] 묶음 안의 빈 칸, 가리키는 프리팹 안의 빈 칸.
// - 무엇을 보지 않는가: 유니티·TMP 컴포넌트의 칸, 선택 표시가 있는 칸.
// - 지금의 프리팹 전부와 창 목록이 통과한다. 프리팹의 칸 하나를 비우면 창 목록 검사(빌드를 막는 검사)가 실패한다.
[TestFixture]
public class UIReferenceCheckTests
{
    private const string PrefabFolder = "Assets/UI/Prefabs";
    private const string RegistryPath = "Assets/Data/UI/WindowRegistry.asset";

    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created)
        {
            if (o != null) Object.DestroyImmediate(o);
        }
        created.Clear();
    }

    private GameObject NewObject(string name, Transform parent = null)
    {
        var go = new GameObject(name, typeof(RectTransform));
        if (parent != null) go.transform.SetParent(parent, false);
        else created.Add(go);
        return go;
    }

    private static void SetReference(Object target, string field, Object value)
    {
        var serialized = new SerializedObject(target);
        SerializedProperty property = serialized.FindProperty(field);
        Assert.IsNotNull(property, $"{target.GetType().Name}.{field}");
        property.objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static List<string> Check(GameObject root)
    {
        var errors = new List<string>();
        UIReferenceCheck.Collect(root, "[시험]", errors, new HashSet<GameObject>());
        return errors;
    }

    // ── 무엇을 잡는가 ──

    [Test]
    public void EmptyReferences_AreReported_OnePerField_AndNoneWhenAllAreWired()
    {
        GameObject root = NewObject("Slot");
        SkillSlotWidget widget = root.AddComponent<SkillSlotWidget>();

        List<string> errors = Check(root);
        Assert.AreEqual(3, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("SkillSlotWidget(Slot).button", errors[0]);
        Assert.IsTrue(errors.Any(e => e.Contains(".iconImage")));
        Assert.IsTrue(errors.Any(e => e.Contains(".cooldownOverlay")));

        SetReference(widget, "button", NewObject("Button", root.transform).AddComponent<UIButton>());
        SetReference(widget, "iconImage", NewObject("Icon", root.transform).AddComponent<Image>());
        Assert.AreEqual(1, Check(root).Count, "남은 것은 쿨다운 그림 하나");

        SetReference(widget, "cooldownOverlay", NewObject("Cooldown", root.transform).AddComponent<Image>());
        CollectionAssert.IsEmpty(Check(root));
    }

    [Test]
    public void ComponentsDeeperInTheHierarchy_AndInactiveOnes_AreChecked_WithTheirPath()
    {
        GameObject root = NewObject("Window");
        GameObject panel = NewObject("Panel", root.transform);
        GameObject row = NewObject("Row", panel.transform);
        row.SetActive(false);
        row.AddComponent<ShopProductItem>();

        List<string> errors = Check(root);
        Assert.AreEqual(3, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("ShopProductItem(Window/Panel/Row).button", errors[0]);
    }

    [Test]
    public void ArrayElements_AndBundles_AreChecked()
    {
        // 배열: 세이브 오류 창의 버튼 자리(빈 원소 하나).
        GameObject window = NewObject("SaveError");
        SaveErrorWindow saveError = window.AddComponent<SaveErrorWindow>();
        TMP_Text text = NewObject("Text", window.transform).AddComponent<TextMeshProUGUI>();
        UIButton button = NewObject("Button", window.transform).AddComponent<UIButton>();
        foreach (string field in new[] { "titleText", "bodyText", "reasonText" }) SetReference(saveError, field, text);
        var serialized = new SerializedObject(saveError);
        SerializedProperty buttons = serialized.FindProperty("buttons");
        buttons.arraySize = 2;
        buttons.GetArrayElementAtIndex(0).objectReferenceValue = button;
        buttons.GetArrayElementAtIndex(1).objectReferenceValue = null;
        SerializedProperty labels = serialized.FindProperty("buttonLabels");
        labels.arraySize = 2;
        labels.GetArrayElementAtIndex(0).objectReferenceValue = text;
        labels.GetArrayElementAtIndex(1).objectReferenceValue = text;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        List<string> errors = Check(window);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains(".buttons[1]", errors[0]);

        // 묶음([Serializable]): 캐릭터 탭의 업그레이드 줄 정의 안의 아이콘.
        GameObject tab = NewObject("CharacterTab");
        CharacterTabWindow character = tab.AddComponent<CharacterTabWindow>();
        var characterSerialized = new SerializedObject(character);
        SerializedProperty upgrades = characterSerialized.FindProperty("upgrades");
        upgrades.arraySize = 2;
        characterSerialized.ApplyModifiedPropertiesWithoutUndo();

        errors = Check(tab);
        Assert.AreEqual(2, errors.Count(e => e.Contains(".upgrades[")), string.Join("\n", errors));
        Assert.IsTrue(errors.Any(e => e.Contains(".upgrades[0].icon")));
        Assert.IsTrue(errors.Any(e => e.Contains(".upgrades[1].icon")));
    }

    [Test]
    public void ReferencedPrefabs_AreFollowed_Once()
    {
        // 창이 가리키는 셀 프리팹(다른 루트)의 빈 칸도 잡는다. 두 창이 같은 프리팹을 가리켜도 한 번만 본다.
        GameObject cell = NewObject("CellPrefab");
        cell.AddComponent<EquipmentListItem>(); // 이름·개수·효과 글 3칸이 비어 있다

        GameObject first = NewObject("First");
        GameObject second = NewObject("Second");
        foreach (GameObject window in new[] { first, second })
        {
            EquipmentTabWindow tab = window.AddComponent<EquipmentTabWindow>();
            SetReference(tab, "totalText", NewObject("Total", window.transform).AddComponent<TextMeshProUGUI>());
            GameObject scroll = NewObject("Scroll", window.transform);
            scroll.AddComponent<ScrollRect>();
            SetReference(tab, "list", scroll.AddComponent<RecyclingList>());
            SetReference(tab, "itemPrefab", cell.GetComponent<EquipmentListItem>());
        }

        var errors = new List<string>();
        var visited = new HashSet<GameObject>();
        UIReferenceCheck.Collect(first, "[첫 창]", errors, visited);
        UIReferenceCheck.Collect(second, "[둘째 창]", errors, visited);

        Assert.AreEqual(3, errors.Count, string.Join("\n", errors));
        Assert.IsTrue(errors.All(e => e.StartsWith("[첫 창] → CellPrefab: EquipmentListItem(CellPrefab).")), string.Join("\n", errors));
    }

    // ── 무엇을 보지 않는가 ──

    [Test]
    public void UnityComponentsFields_AndOptionalReferences_AreNotReported()
    {
        // 버튼의 Navigation·SpriteState 같은 유니티 쪽 칸은 비어 있는 것이 보통이다. UIButton이 더한 칸에는 참조가 없다.
        GameObject root = NewObject("Root");
        root.AddComponent<UIButton>();
        root.AddComponent<Image>();
        NewObject("Label", root.transform).AddComponent<TextMeshProUGUI>();
        CollectionAssert.IsEmpty(Check(root));

        // 선택 표시: 탭 정의의 아이콘은 비워도 된다(탭 버튼 프리팹의 그림 그대로). 탭바의 다른 칸은 채워야 한다.
        GameObject bar = NewObject("TabBar");
        TabBar tabBar = bar.AddComponent<TabBar>();
        var serialized = new SerializedObject(tabBar);
        SerializedProperty tabs = serialized.FindProperty("tabs");
        tabs.arraySize = 3;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        List<string> errors = Check(bar);
        Assert.AreEqual(2, errors.Count, string.Join("\n", errors));
        Assert.IsTrue(errors.Any(e => e.Contains(".tabButtonPrefab")));
        Assert.IsTrue(errors.Any(e => e.Contains(".tabContainer")));
        Assert.IsFalse(errors.Any(e => e.Contains("icon")), "아이콘은 선택이다");
    }

    // ── 지금의 에셋 ──

    [Test]
    public void EveryUIPrefab_HasAllItsReferencesWired()
    {
        string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { PrefabFolder });
        Assert.Greater(guids.Length, 15, "UI 프리팹을 찾았다");

        var errors = new List<string>();
        var visited = new HashSet<GameObject>();
        foreach (string guid in guids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            UIReferenceCheck.Collect(prefab, path, errors, visited);
        }
        CollectionAssert.IsEmpty(errors, string.Join("\n", errors));
    }

    [Test]
    public void WindowRegistry_Passes_AndFails_WhenAPrefabReferenceIsEmptied()
    {
        var registry = AssetDatabase.LoadAssetAtPath<WindowRegistry>(RegistryPath);
        Assert.IsNotNull(registry, RegistryPath);
        var errors = new List<string>();
        registry.CollectErrors(UIRoot.WindowTypes(), errors);
        CollectionAssert.IsEmpty(errors, string.Join("\n", errors));

        // 상점 탭 프리팹의 사본에서 보석 글 연결을 끊고, 그 사본만 든 창 목록을 검사한다(에셋은 건드리지 않는다).
        var shopPrefab = AssetDatabase.LoadAssetAtPath<ShopTabWindow>(PrefabFolder + "/Panels/ShopTabWindow.prefab");
        Assert.IsNotNull(shopPrefab);
        ShopTabWindow broken = Object.Instantiate(shopPrefab);
        created.Add(broken.gameObject);
        SetReference(broken, "gemsText", null);

        var testRegistry = ScriptableObject.CreateInstance<WindowRegistry>();
        created.Add(testRegistry);
        var serialized = new SerializedObject(testRegistry);
        SerializedProperty prefabs = serialized.FindProperty("prefabs");
        prefabs.arraySize = 1;
        prefabs.GetArrayElementAtIndex(0).objectReferenceValue = broken;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        errors.Clear();
        testRegistry.CollectErrors(new[] { typeof(ShopTabWindow) }, errors);
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("[WindowRegistry] ShopTabWindow", errors[0]);
        StringAssert.Contains(".gemsText", errors[0]);
    }
}
