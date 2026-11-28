using System;
using System.Collections;
using System.Collections.Generic;

// ServerRuleData → ServerRuleDatabase(SO) 동기화. 서버 전용 설정 행 하나뿐이고 엑셀에 없는 값이 없어서 행을 통째로 바꾼다(BalanceDatabaseSyncer와 같다).
// 행이 하나(id 1)인지는 데이터 검사(ServerRuleDatabase.Validate)가 본다.
// ExcelToJsonConverter는 이 클래스를 IDataSyncer 구현체로 리플렉션 탐색해 자동으로 실행한다.
public class ServerRuleDatabaseSyncer : IDataSyncer
{
    // 연결이 비어 있을 때 새로 만들 자리. 쓰는 표는 데이터 한 벌(GameDataAssets)에 연결된 것이다(GameDataRegistry).
    private const string DefaultPath = "Assets/Data/Server/ServerRuleDatabase.asset";

    public Type DataType => typeof(ServerRuleData);

    public void Sync(IList dataList, Action<string> log)
    {
        var db = GameDataRegistry.TableForSync<ServerRuleDatabase>(DefaultPath, log);

        var entries = new List<ServerRuleData>();
        foreach (ServerRuleData data in dataList) entries.Add(data);
        entries.Sort((a, b) => a.Key.CompareTo(b.Key));

        db.ReplaceRows(entries);
        GameDataRegistry.Save(db); // 이 표만 저장한다

        log?.Invoke($"✅ ServerRuleDatabase 동기화 완료: {entries.Count}개");
    }
}
