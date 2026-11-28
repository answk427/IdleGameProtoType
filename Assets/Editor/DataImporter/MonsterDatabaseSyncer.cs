using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// MonsterData → MonsterDatabase(SO) 동기화 담당.
// monsterName 기준으로 프리팹을 자동 매칭해서 MonsterEntry.prefab을 채운다.
// groundOffset은 자동 매칭 대상이 아니므로(스프라이트 피벗에 따라 디자이너가 수동 조정),
// 기존에 설정되어 있던 값은 재동기화 시에도 보존한다.
// ExcelToJsonConverter는 이 클래스를 IDataSyncer 구현체로 리플렉션 탐색해 자동으로 실행한다.
public class MonsterDatabaseSyncer : IDataSyncer
{
    // 연결이 비어 있을 때 새로 만들 자리. 쓰는 표는 데이터 한 벌(GameDataAssets)에 연결된 것이다(GameDataRegistry).
    private const string DefaultPath = "Assets/Data/Monster/MonsterDatabase.asset";

    public Type DataType => typeof(MonsterData);

    public void Sync(IList dataList, Action<string> log)
    {
        var db = GameDataRegistry.TableForSync<MonsterDatabase>(DefaultPath, log);

        // 기존 entry를 id 기준으로 백업 (groundOffset 보존용)
        var existingById = new Dictionary<int, MonsterEntry>();
        foreach (var e in db.Entries)
        {
            if (e?.data != null) existingById[e.data.Id] = e;
        }

        var newEntries = new List<MonsterEntry>();
        int matchedPrefab = 0;
        int preserved = 0;

        foreach (MonsterData data in dataList)
        {
            string prefabPath = $"{DatabaseSyncUtility.MonsterPrefabFolder}/{data.MonsterName}.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            existingById.TryGetValue(data.Id, out var existing);

            if (prefab != null) matchedPrefab++;
            else if (existing?.prefab != null)
            {
                // 이름으로 찾지 못하면 기존 연결을 유지한다(동기화로 몬스터 프리팹이 사라지지 않게).
                prefab = existing.prefab;
                log?.Invoke($"[SO 동기화 경고] '{data.MonsterName}' 프리팹을 {prefabPath} 에서 찾지 못해 기존 연결({prefab.name})을 유지합니다. monsterName과 프리팹 이름을 맞추세요.");
            }
            else log?.Invoke($"[SO 동기화 경고] '{data.MonsterName}' 프리팹을 {prefabPath} 에서 찾지 못했습니다.");

            float groundOffset = 0f;
            if (existing != null)
            {
                groundOffset = existing.groundOffset;
                preserved++;
            }

            ActionTimelineSet timelines = DatabaseSyncUtility.ResolveTimelines(existing?.timelines, data.MonsterName, log);
            newEntries.Add(new MonsterEntry { data = data, prefab = prefab, groundOffset = groundOffset, timelines = timelines });
        }

        db.ReplaceRows(newEntries);
        GameDataRegistry.Save(db); // 이 표만 저장한다

        log?.Invoke($"\u2705 MonsterDatabase 동기화 완료: {newEntries.Count}개 (프리팹 매칭 {matchedPrefab}개, groundOffset 유지 {preserved}개)");
    }
}
