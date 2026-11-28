using UnityEditor;

// 여러 IDataSyncer 구현체가 공통으로 쓰는 헬퍼. 쓸 표를 찾고 저장하는 것은 GameDataRegistry다(데이터 한 벌이 원천).
public static class DatabaseSyncUtility
{
    // 데이터의 이름·경로로 자동 연결하는 자산의 자리. Resources 밖이다(구조 점검 A7): 런타임에 이름으로 읽는 코드가 없고,
    // 데이터 에셋이 직접 참조하는 것만 빌드에 들어간다.
    public const string MonsterPrefabFolder = "Assets/Prefabs/Monsters";   // <monsterName>.prefab
    public const string CharacterPrefabFolder = "Assets/Prefabs/Player";   // <characterName>.prefab
    public const string AssetRoot = "Assets";                              // 스테이지 bgTexturePath = Assets 아래 경로(확장자 없음) → <경로>.png

    // 행동 시간표 연결(엑셀에 없는 값, docs/COMBAT_ARCHITECTURE.md 12절 D50): 기존 연결을 보존하고, 없으면 이름으로 찾는다.
    // 못 찾으면 null(경고). 데이터 검사(GameDataValidator)가 에디터와 빌드에서 에러로 막는다.
    public const string TimelineFolder = "Assets/Data/Combat/Timelines";

    public static ActionTimelineSet ResolveTimelines(ActionTimelineSet existing, string name, System.Action<string> log)
    {
        if (existing != null) return existing;

        string path = $"{TimelineFolder}/{name}.asset";
        var found = AssetDatabase.LoadAssetAtPath<ActionTimelineSet>(path);
        if (found == null) log?.Invoke($"[SO 동기화 경고] '{name}'의 행동 시간표를 {path} 에서 찾지 못했습니다. 데이터베이스 항목의 timelines에 직접 연결하세요.");
        return found;
    }
}
