using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// 데이터 한 벌의 원천을 에디터 도구가 찾는 한 곳(docs/COMBAT_ARCHITECTURE.md 12절 D46).
//
// 게임은 씬의 GameInitializer.gameData → GameDataAssets → 표를 쓴다. 에디터 도구(엑셀 변환, 데이터 검사, 튜닝 창)도 같은 사슬로 찾는다:
// 프로젝트의 GameDataAssets는 하나뿐이어야 하고(씬 구성 검사가 씬의 연결이 그것인지 본다), 표는 그 에셋에 연결된 것이다.
// 예전에는 변환이 경로 상수로, 검사는 "그 형식의 첫 에셋"으로, 튜닝 창은 Assets/Data의 첫 표로 따로 찾았다.
public static class GameDataRegistry
{
    // 프로젝트에 하나뿐인 데이터 한 벌. 없거나 둘 이상이면 null과 이유.
    public static GameDataAssets Find(out string error)
    {
        string[] paths = AssetDatabase.FindAssets("t:" + nameof(GameDataAssets)).Select(AssetDatabase.GUIDToAssetPath).ToArray();
        if (paths.Length == 0)
        {
            error = "[GameData] 데이터 한 벌(GameDataAssets) 에셋이 없습니다.";
            return null;
        }
        if (paths.Length > 1)
        {
            error = $"[GameData] 데이터 한 벌(GameDataAssets)이 {paths.Length}개 있습니다. 하나만 두세요: {string.Join(", ", paths)}";
            return null;
        }

        error = null;
        return AssetDatabase.LoadAssetAtPath<GameDataAssets>(paths[0]);
    }

    // 데이터 클래스(dataType)의 표. 튜닝 창이 쓴다. 없으면 null.
    public static ScriptableObject TableFor(Type dataType)
    {
        GameDataAssets set = Find(out _);
        if (set == null || dataType == null) return null;

        foreach (FieldInfo slot in Slots())
        {
            if (slot.GetValue(set) is ScriptableObject table && table is IDataTable data && data.DataType == dataType) return table;
        }
        return null;
    }

    // 변환(Syncer)이 쓸 표: 데이터 한 벌에 연결된 것. 연결이 비어 있으면 defaultPath의 에셋(없으면 새로 만든 것)을 연결한다.
    // 데이터 한 벌에 이 형식의 자리가 없으면 예외: 코드(GameDataAssets, GameTables)에 자리를 먼저 만든다.
    public static T TableForSync<T>(string defaultPath, Action<string> log) where T : ScriptableObject
    {
        GameDataAssets set = Find(out string error);
        if (set == null) throw new InvalidOperationException(error);

        FieldInfo slot = Slots().FirstOrDefault(f => f.FieldType == typeof(T));
        if (slot == null)
            throw new InvalidOperationException($"[GameData] GameDataAssets에 {typeof(T).Name}의 자리가 없습니다. GameDataAssets와 GameTables에 먼저 더하세요.");

        if (slot.GetValue(set) is T linked && linked != null) return linked;

        T table = AssetDatabase.LoadAssetAtPath<T>(defaultPath);
        if (table == null)
        {
            string directory = Path.GetDirectoryName(defaultPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory)) Directory.CreateDirectory(directory);
            table = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(table, defaultPath);
            log?.Invoke($"[SO 생성] {defaultPath} 가 없어 새로 만들었습니다.");
        }

        var serialized = new SerializedObject(set);
        serialized.FindProperty(slot.Name).objectReferenceValue = table;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssetIfDirty(set);
        log?.Invoke($"[GameData] 데이터 한 벌의 {slot.Name} 자리가 비어 있어 {defaultPath} 를 연결했습니다.");
        return table;
    }

    // 그 에셋만 저장한다. AssetDatabase.SaveAssets는 바뀐 에셋 전부(사용자가 저장하지 않은 편집, 플레이로 채워진 폰트 아틀라스)를 저장한다.
    public static void Save(UnityEngine.Object asset)
    {
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssetIfDirty(asset);
    }

    // GameDataAssets의 직렬화되는 에셋 자리(표와 설정 에셋)
    private static IEnumerable<FieldInfo> Slots() =>
        typeof(GameDataAssets).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => typeof(ScriptableObject).IsAssignableFrom(f.FieldType) && (f.IsPublic || f.IsDefined(typeof(SerializeField), true)));
}
