using System;
using System.Collections.Generic;
using UnityEngine;

// 엑셀 시트 하나에 대응하는 데이터베이스(ScriptableObject)의 공통 기반(docs/COMBAT_ARCHITECTURE.md 12절 D46).
//
// - 행 목록(entries)과 키 조회 캐시를 갖는다. 행이 바뀌는 길은 둘뿐이고 둘 다 캐시를 비운다:
//     스크립트: ReplaceRows(변환의 Syncer, 테스트). 행 목록은 바깥에 읽기 전용으로만 낸다.
//     Unity의 직렬화: OnAfterDeserialize(인스펙터 편집, 되돌리기, 파일 다시 읽기, Instantiate로 만든 튜닝 사본).
//   예전에는 표마다 같은 코드를 복사해 두었고 캐시를 비우는 길이 인스펙터 편집(OnValidate)뿐이라,
//   엑셀을 변환한 뒤 다시 컴파일하기 전까지 데이터 검사가 옛 행을 봤다(docs/TODO.md "데이터").
// - 공통 검사(빈 행, 같은 키)는 여기, 표마다의 값 검사는 각 표와 GameDataChecks에 있다.
//
// 행 목록의 필드 이름(entries)은 .asset의 YAML 키다. 바꾸지 않는다(CLAUDE.md "직렬화 함정").
// 이 필드가 표 클래스에서 이 기반으로 옮겨 왔지만 YAML은 그대로다(같은 모양의 일반 클래스와 본문이 같음을 확인했다).
public abstract class GameDataTable<TEntry, TRow> : ScriptableObject, IDataTable, ISerializationCallbackReceiver
    where TEntry : class
    where TRow : class, IData
{
    [SerializeField] private List<TEntry> entries = new List<TEntry>();

    private Dictionary<int, TEntry> byKey;

    public IReadOnlyList<TEntry> Entries => entries;

    // 행을 통째로 바꾼다. 행을 바꾸는 스크립트의 유일한 길이다.
    public void ReplaceRows(IEnumerable<TEntry> rows)
    {
        entries = rows != null ? new List<TEntry>(rows) : new List<TEntry>();
        byKey = null;
    }

    // 조회 캐시를 지금 만든다. 처음 조회가 전투 중이면 그때 할당하므로 데이터 한 벌을 준비할 때 부른다(GameTables, R6).
    public void EnsureLookup()
    {
        if (byKey != null) return;

        // 다 만든 뒤 바꿔 끼운다(직렬화 콜백이 다른 스레드에서 비워도 반쯤 만든 캐시가 남지 않게).
        var map = new Dictionary<int, TEntry>(entries.Count);
        foreach (TEntry entry in entries)
        {
            TRow row = entry != null ? RowOf(entry) : null;
            if (row != null) map[row.Key] = entry; // 같은 키는 뒤의 것(공통 검사가 막는다)
        }
        byKey = map;
    }

    // 공통 검사: 빈 행, 같은 키. 비어 있으면 정상.
    public void CollectRowErrors(List<string> errors)
    {
        var keys = new HashSet<int>();
        for (int i = 0; i < entries.Count; i++)
        {
            TRow row = entries[i] != null ? RowOf(entries[i]) : null;
            if (row == null)
            {
                errors.Add($"[GameData] {TableName}: {i}번째 행이 비어 있습니다.");
                continue;
            }
            if (!keys.Add(row.Key)) errors.Add($"[GameData] {TableName}: 키 {row.Key}가 두 번 있습니다.");
        }
    }

    // 항목 → 데이터 행(키가 있는 것). 그림 자산을 같이 갖는 항목(MonsterEntry 등)은 그 안의 데이터, 아니면 항목 자신.
    protected abstract TRow RowOf(TEntry entry);

    // 키로 찾는다. 없으면 null.
    protected TEntry GetEntry(int key)
    {
        EnsureLookup();
        return byKey.TryGetValue(key, out TEntry entry) ? entry : null;
    }

    // 오류 문장의 표 이름(테스트가 만든 표는 에셋 이름이 비어 있다).
    private string TableName => string.IsNullOrEmpty(name) ? GetType().Name : name;

    Type IDataTable.DataType => typeof(TRow);
    int IDataTable.RowCount => entries.Count;
    IData IDataTable.GetRow(int index) => entries[index] != null ? RowOf(entries[index]) : null;

    void ISerializationCallbackReceiver.OnBeforeSerialize() { }
    void ISerializationCallbackReceiver.OnAfterDeserialize() => byKey = null;
}

// 항목이 곧 데이터 행인 표(레벨, 해금, 장비, 뽑기 상품).
public abstract class GameDataTable<TRow> : GameDataTable<TRow, TRow> where TRow : class, IData
{
    protected sealed override TRow RowOf(TRow entry) => entry;
}
