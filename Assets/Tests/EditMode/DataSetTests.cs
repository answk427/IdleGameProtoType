using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// 데이터 한 벌과 씬 구성(docs/COMBAT_ARCHITECTURE.md 12절 D46):
// - 표의 조회 캐시는 행이 바뀌는 어떤 길(스크립트, 인스펙터식 편집, Instantiate한 튜닝 사본)에서도 낡지 않는다.
// - 모든 표가 공통 기반(GameDataTable)을 쓴다(캐시 코드를 표마다 복사하던 것이 결함의 원인이었다).
// - 실제 데이터 한 벌은 하나뿐이고, 모든 자리가 연결돼 있고, 데이터 규칙을 통과한다.
// - 빌드 씬의 구성(조립 지점, 실행기, UI, 창 목록)이 다 있고, 씬이 그 데이터 한 벌을 가리킨다.
[TestFixture]
public class DataSetTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    private T Make<T>() where T : ScriptableObject
    {
        var o = ScriptableObject.CreateInstance<T>();
        created.Add(o);
        return o;
    }

    private static MonsterEntry Monster(int id) => new MonsterEntry
    {
        data = JsonConvert.DeserializeObject<MonsterData>($"{{\"id\":{id},\"monsterName\":\"m{id}\"}}"),
    };

    // ── 조회 캐시 ──

    [Test]
    public void ReplaceRows_RebuildsLookup()
    {
        var table = Make<MonsterDatabase>();
        table.ReplaceRows(new[] { Monster(1), Monster(2) });
        Assert.IsNotNull(table.GetById(2)); // 캐시를 만든다

        table.ReplaceRows(new[] { Monster(1), Monster(3) });

        Assert.IsNull(table.GetById(2), "지운 행이 캐시에 남지 않는다");
        Assert.IsNotNull(table.GetById(3), "더한 행이 보인다");
    }

    // 인스펙터 편집과 되돌리기, 파일 다시 읽기는 Unity가 직렬화 값을 써 넣는 길이다(SerializedObject가 같은 길을 지난다).
    [Test]
    public void SerializedWrite_ClearsLookup()
    {
        var table = Make<GachaDatabase>();
        table.ReplaceRows(new[] { Product(1), Product(2) });
        Assert.IsNotNull(table.GetById(2));

        var serialized = new SerializedObject(table);
        serialized.FindProperty("entries").GetArrayElementAtIndex(1).FindPropertyRelative("id").intValue = 7;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        Assert.IsNull(table.GetById(2));
        Assert.IsNotNull(table.GetById(7));
    }

    // 튜닝 덮어쓰기는 Instantiate한 사본을 쓴다(DataTuning.Prepare). 사본의 캐시는 원본의 것을 물려받지 않는다.
    [Test]
    public void InstantiatedCopy_HasItsOwnLookup()
    {
        var source = Make<GachaDatabase>();
        source.ReplaceRows(new[] { Product(1) });
        Assert.IsNotNull(source.GetById(1));

        var copy = Object.Instantiate(source);
        created.Add(copy);
        copy.ReplaceRows(new[] { Product(5) });

        Assert.IsNotNull(copy.GetById(5));
        Assert.IsNull(copy.GetById(1));
        Assert.IsNotNull(source.GetById(1), "사본을 바꿔도 원본은 그대로");
        Assert.IsNull(source.GetById(5));
    }

    [Test]
    public void CommonRowChecks_FindEmptyRowsAndDuplicateKeys()
    {
        var table = Make<MonsterDatabase>();
        table.ReplaceRows(new[] { Monster(1), null, Monster(1), new MonsterEntry() });

        var errors = new List<string>();
        table.CollectRowErrors(errors);

        Assert.AreEqual(3, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("1번째 행이 비어 있습니다", errors[0]);
        StringAssert.Contains("키 1가 두 번", errors[1]);
        StringAssert.Contains("3번째 행이 비어 있습니다", errors[2], "데이터가 없는 항목도 빈 행이다");
    }

    // 새 표가 캐시 코드를 다시 복사하지 않게: 표(IDataTable인 ScriptableObject)는 모두 공통 기반을 쓴다.
    [Test]
    public void EveryTable_DerivesFromTheCommonBase()
    {
        List<Type> tables = typeof(GameDataTable<>).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ScriptableObject).IsAssignableFrom(t) && typeof(IDataTable).IsAssignableFrom(t))
            .ToList();

        Assert.GreaterOrEqual(tables.Count, 8);
        foreach (Type t in tables)
            Assert.IsTrue(DerivesFromGeneric(t, typeof(GameDataTable<,>)), $"{t.Name}이 GameDataTable을 쓰지 않는다");
    }

    // ── 데이터 한 벌 ──

    [Test]
    public void EmptyDataSet_ReportsEverySlot_AndDoesNotPrepare()
    {
        var set = Make<GameDataAssets>();
        var errors = new List<string>();

        Assert.IsNull(set.Prepare(errors));
        Assert.AreEqual(Slots().Count(), errors.Count, string.Join("\n", errors));
    }

    // 설정 표(밸런스, 서버 규칙)는 설정 행 하나가 필수 데이터다(구조 점검 A6, docs/CONFIG_DESIGN.md): 표가 있어도 설정 행이 없으면
    // 준비하지 않는다(기본값으로 대신하지 않는다). 설정 표마다 따로 알린다.
    [Test]
    public void DataSet_WithoutASettingsRow_DoesNotPrepare()
    {
        var set = Make<GameDataAssets>();
        foreach (FieldInfo slot in Slots())
        {
            var table = (ScriptableObject)ScriptableObject.CreateInstance(slot.FieldType);
            created.Add(table);
            slot.SetValue(set, table);
        }
        var errors = new List<string>();

        Assert.IsNull(set.Prepare(errors), "빈 설정 표 둘");
        Assert.AreEqual(2, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("balance", errors[0]);
        StringAssert.Contains("serverRules", errors[1]);
        foreach (string error in errors) StringAssert.Contains("설정 행", error);

        var balance = (BalanceDatabase)Slots().Single(s => s.FieldType == typeof(BalanceDatabase)).GetValue(set);
        var serverRules = (ServerRuleDatabase)Slots().Single(s => s.FieldType == typeof(ServerRuleDatabase)).GetValue(set);
        balance.ReplaceRows(new[] { TestTables.BalanceRow(id: 2) });
        serverRules.ReplaceRows(new[] { TestTables.ServerRuleRow() });
        errors.Clear();
        Assert.IsNull(set.Prepare(errors), "밸런스에 id가 1이 아닌 행");
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));

        balance.ReplaceRows(new[] { TestTables.BalanceRow() });
        serverRules.ReplaceRows(new[] { TestTables.ServerRuleRow(id: 2) });
        errors.Clear();
        Assert.IsNull(set.Prepare(errors), "서버 규칙에 id가 1이 아닌 행");
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));

        serverRules.ReplaceRows(new[] { TestTables.ServerRuleRow() });
        errors.Clear();
        Assert.IsNotNull(set.Prepare(errors), string.Join("\n", errors));
    }

    [Test]
    public void RealDataSet_IsTheOnlyOne_HasEverySlotLinked_AndPassesTheDataRules()
    {
        string[] guids = AssetDatabase.FindAssets("t:" + nameof(GameDataAssets));
        Assert.AreEqual(1, guids.Length, "데이터 한 벌은 하나뿐이다(에디터 도구가 이것으로 표를 찾는다)");

        var set = AssetDatabase.LoadAssetAtPath<GameDataAssets>(AssetDatabase.GUIDToAssetPath(guids[0]));
        foreach (FieldInfo slot in Slots())
            Assert.IsNotNull(slot.GetValue(set) as Object, $"{slot.Name} 자리가 비어 있다");

        var missing = new List<string>();
        GameTables tables = set.Prepare(missing);
        Assert.IsNotNull(tables, string.Join("\n", missing));
        CollectionAssert.IsEmpty(GameDataChecks.Validate(tables));
    }

    // ── 씬 구성 ──

    [Test]
    public void RealWindowRegistry_HasEveryWindowOnce()
    {
        var registry = AssetDatabase.LoadAssetAtPath<WindowRegistry>("Assets/Data/UI/WindowRegistry.asset");
        Assert.IsNotNull(registry);

        var errors = new List<string>();
        registry.CollectErrors(UIRoot.WindowTypes(), errors);
        CollectionAssert.IsEmpty(errors);
        Assert.GreaterOrEqual(UIRoot.WindowTypes().Count(), 5, "창 형식을 찾는다(시험용 창은 빠진다)");
        Assert.IsFalse(UIRoot.WindowTypes().Any(t => t.Assembly != typeof(UIWindow).Assembly));
    }

    [Test]
    public void WindowRegistry_ReportsMissingDuplicateAndEmptyEntries()
    {
        var real = AssetDatabase.LoadAssetAtPath<WindowRegistry>("Assets/Data/UI/WindowRegistry.asset");
        FieldInfo prefabsField = typeof(WindowRegistry).GetField("prefabs", BindingFlags.Instance | BindingFlags.NonPublic);
        var realPrefabs = (List<UIWindow>)prefabsField.GetValue(real);
        UIWindow first = realPrefabs[0];

        var registry = Make<WindowRegistry>();
        prefabsField.SetValue(registry, new List<UIWindow> { first, first, null });

        var errors = new List<string>();
        registry.CollectErrors(UIRoot.WindowTypes(), errors);

        Assert.IsTrue(errors.Any(e => e.Contains("2번째 칸이 비어 있습니다")), string.Join("\n", errors));
        Assert.IsTrue(errors.Any(e => e.Contains($"{first.GetType().Name}이(가) 두 번")), string.Join("\n", errors));
        int missing = UIRoot.WindowTypes().Count(t => t != first.GetType());
        Assert.AreEqual(missing, errors.Count(e => e.Contains("프리팹이 없습니다")));
    }

    // 빌드되는 씬마다: 조립 지점이 하나이고, 그 구성 검사(런타임 Start·Prepare와 같은 것)가 비어 있고, 데이터 한 벌을 가리킨다.
    [Test]
    public void BuildScenes_AreComplete()
    {
        string onlySet = AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets("t:" + nameof(GameDataAssets)).Single());
        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        Assert.IsNotEmpty(scenes);

        int gameScenes = 0;
        foreach (string path in scenes)
        {
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                GameInitializer[] initializers = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<GameInitializer>(true)).ToArray();
                if (initializers.Length == 0) continue;
                gameScenes++;
                Assert.AreEqual(1, initializers.Length, $"{path}: 조립 지점은 하나");

                var errors = new List<string>();
                initializers[0].CollectCompositionErrors(errors);
                CollectionAssert.IsEmpty(errors, path);

                Object linked = new SerializedObject(initializers[0]).FindProperty("gameData").objectReferenceValue;
                Assert.AreEqual(onlySet, AssetDatabase.GetAssetPath(linked), $"{path}: 씬이 데이터 한 벌을 가리킨다");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
        Assert.GreaterOrEqual(gameScenes, 1, "게임 씬이 빌드에 있다");
    }

    private static GachaData Product(int id) =>
        JsonConvert.DeserializeObject<GachaData>($"{{\"id\":{id},\"productName\":\"p{id}\",\"pullCount\":1,\"gemCost\":1}}");

    private static IEnumerable<FieldInfo> Slots() =>
        typeof(GameDataAssets).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => typeof(ScriptableObject).IsAssignableFrom(f.FieldType) && f.IsDefined(typeof(SerializeField), true));

    private static bool DerivesFromGeneric(Type type, Type generic)
    {
        for (Type t = type; t != null; t = t.BaseType)
        {
            if (t.IsGenericType && t.GetGenericTypeDefinition() == generic) return true;
        }
        return false;
    }
}
