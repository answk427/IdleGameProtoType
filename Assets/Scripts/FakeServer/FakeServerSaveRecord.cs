using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

// 가짜 서버가 보관하는 계정의 세이브(docs/SERVER_DESIGN.md 8-17, S1a). 서버 쪽 DB의 표 하나라 클라이언트는 이 모양을 모른다
// (응답에는 번호만 실린다). 진짜 서버라면 계정 표의 세이브 칸이다.
// - 세이브는 받은 세이브 형식의 JSON 그대로다(받을 때 PlayerSaveFormat 검사를 통과한 것만).
// - 번호: 받을 때마다 +1(계정마다 1부터). 서버 초기화도 이어서 센다(받아오기 단계에서 "어느 서버 세이브에서 이어졌나"를 이 번호로 본다).
// - 기록: 새 세이브를 받을 때 그 앞의 세이브를 앞쪽에 넣고 HistoryCapacity개까지 둔다. 로컬 세이브가 깨져 새로 시작한 진행도가
//   서버 세이브를 덮어도 그 앞의 진행도가 서버에 남는다(받아오기 단계의 "서버 세이브로 복구"와 문의 대응의 재료).
// - 검사 기준(v2, 8-18): 받은 세이브 가운데 가장 높았던 번 골드·번 경험치와 그 시각, 닿은 가장 높은 스테이지(ProgressCheck가 정한다).
[Serializable]
public class FakeServerSaveRecord
{
    public const int HistoryCapacity = 5;

    public int version = FakeServerSaveFormat.CurrentVersion;
    public long saveNumber;       // 마지막으로 받은 세이브의 번호(0 = 받은 적 없음)
    public bool hasSave;          // 지금 보관한 세이브가 있다(초기화하면 false, 번호는 이어진다)
    public long savedAt;          // 받은 서버 시각(UTC, Unix 밀리초)
    public string saveJson = "";  // 받은 세이브(세이브 형식 JSON)
    public FakeServerSaveEntry[] history = new FakeServerSaveEntry[0]; // 앞의 세이브들(최근이 앞)
    public FakeServerCheckBase checkBase = new FakeServerCheckBase();  // 이상치 검사의 기준(v2부터)

    public FakeServerSaveRecord Clone()
    {
        var copy = (FakeServerSaveRecord)MemberwiseClone();
        copy.checkBase = checkBase?.Clone();
        copy.history = new FakeServerSaveEntry[history != null ? history.Length : 0];
        for (int i = 0; i < copy.history.Length; i++) copy.history[i] = history[i]?.Clone();
        return copy;
    }

    // 새 세이브를 받은 뒤의 기록(이 객체는 바꾸지 않는다).
    public FakeServerSaveRecord Accept(string json, long serverTime)
    {
        FakeServerSaveRecord next = Clone();
        if (hasSave)
        {
            var older = new List<FakeServerSaveEntry> { new FakeServerSaveEntry(saveNumber, savedAt, saveJson) };
            older.AddRange(next.history);
            if (older.Count > HistoryCapacity) older.RemoveRange(HistoryCapacity, older.Count - HistoryCapacity);
            next.history = older.ToArray();
        }
        next.saveNumber = saveNumber + 1;
        next.hasSave = true;
        next.savedAt = serverTime;
        next.saveJson = json;
        return next;
    }
}

// 이상치 검사의 기준(docs/SERVER_DESIGN.md 8-18). 받은 세이브 가운데 가장 높았던 값과 그 서버 시각이다. 올라가기만 하고, 초기화가 지운다.
[Serializable]
public class FakeServerCheckBase
{
    public bool hasBase;          // 기준이 있다(없으면 다음 세이브는 범위만 보고 받는다)
    public double maxEarnedGold;  // 가장 높았던 번 골드(골드 + 업그레이드에 쓴 비용)
    public long maxEarnedGoldAt;  // 그 서버 시각(UTC, Unix 밀리초)
    public double maxEarnedExp;   // 가장 높았던 번 경험치(지난 레벨의 필요 경험치 합 + 지금 경험치)
    public long maxEarnedExpAt;
    public int maxStage;          // 닿은 가장 높은 스테이지(처치 하나의 최대 보상을 정한다)

    public FakeServerCheckBase Clone() => (FakeServerCheckBase)MemberwiseClone();
}

[Serializable]
public class FakeServerSaveEntry
{
    public long saveNumber;
    public long savedAt;
    public string saveJson = "";

    public FakeServerSaveEntry() { }

    public FakeServerSaveEntry(long saveNumber, long savedAt, string saveJson)
    {
        this.saveNumber = saveNumber;
        this.savedAt = savedAt;
        this.saveJson = saveJson;
    }

    public FakeServerSaveEntry Clone() => new FakeServerSaveEntry(saveNumber, savedAt, saveJson);
}

// 계정 세이브 파일의 형식(서버 상태 형식 ServerStateFormat과 같은 규칙): 해석(같은 키 두 번 = 손상) → 버전(필수, 1 이상) → 더 새 버전이면
// 거부 → 그 버전의 모양 → 한 단계씩 변환 → 객체 → 값. 쓰기는 값 검사를 통과한 것만, 현재 버전으로.
//   v1(S1a): 세이브, 번호, 시각, 기록
//   v2(S1b): + 검사 기준(checkBase). v1 → v2는 "기준 없음"(다음 세이브를 범위만 보고 받는다: 옛 기록에는 기준을 만들 재료가 없다)
public static class FakeServerSaveFormat
{
    public const int CurrentVersion = 2;

    private static readonly JsonLoadSettings LoadSettings = new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error };

    public static SaveReadStatus TryRead(string json, out FakeServerSaveRecord record, out string error)
    {
        record = null;
        if (string.IsNullOrEmpty(json)) { error = "내용이 비어 있음"; return SaveReadStatus.Corrupt; }

        JObject root;
        try
        {
            root = JObject.Parse(json, LoadSettings);
        }
        catch (JsonException e)
        {
            error = $"JSON을 해석할 수 없음 ({e.Message})";
            return SaveReadStatus.Corrupt;
        }

        if (!(root[nameof(FakeServerSaveRecord.version)] is JValue versionValue) || !(versionValue.Value is long version) || version < 1)
        {
            error = $"{nameof(FakeServerSaveRecord.version)}: 없거나 1 이상의 정수가 아님";
            return SaveReadStatus.Corrupt;
        }
        if (version > CurrentVersion)
        {
            error = $"더 새로운 형식입니다 (계정 세이브 형식 {version}, 이 서버 {CurrentVersion})";
            return SaveReadStatus.TooNew;
        }

        error = FindShapeError(root, (int)version);
        if (error != null) return SaveReadStatus.Corrupt;

        for (int from = (int)version; from < CurrentVersion; from++) root = Upgrade(root, from);

        FakeServerSaveRecord read = JsonUtility.FromJson<FakeServerSaveRecord>(version == CurrentVersion ? json : root.ToString(Formatting.None));
        error = FindValueError(read);
        if (error != null) return SaveReadStatus.Corrupt;

        read.version = CurrentVersion;
        record = read;
        return SaveReadStatus.Ok;
    }

    public static bool TrySerialize(FakeServerSaveRecord record, bool prettyPrint, out string json, out string error)
    {
        json = null;
        error = FindValueError(record);
        if (error != null) return false;

        FakeServerSaveRecord copy = record.Clone();
        copy.version = CurrentVersion;
        json = JsonUtility.ToJson(copy, prettyPrint);
        return true;
    }

    // 값 검사. 번호·시각은 0 이상, 세이브가 있으면 세이브 형식으로 읽히고, 기록은 정해진 개수까지이고 번호가 지금보다 작게 줄어든다.
    public static string FindValueError(FakeServerSaveRecord record)
    {
        if (record == null) return "기록이 없음";
        if (record.saveNumber < 0) return $"{nameof(FakeServerSaveRecord.saveNumber)}: 0 이상이 아님";
        if (record.savedAt < 0) return $"{nameof(FakeServerSaveRecord.savedAt)}: 0 이상이 아님";
        if (record.hasSave)
        {
            if (record.saveNumber < 1) return $"{nameof(FakeServerSaveRecord.saveNumber)}: 세이브가 있는데 1 이상이 아님";
            if (PlayerSaveFormat.TryRead(record.saveJson, out PlayerSaveData _, out string saveError) != SaveReadStatus.Ok)
                return $"{nameof(FakeServerSaveRecord.saveJson)}: {saveError}";
        }
        string baseError = FindBaseError(record.checkBase);
        if (baseError != null) return baseError;
        if (record.history == null) return $"{nameof(FakeServerSaveRecord.history)}: 없음";
        if (record.history.Length > FakeServerSaveRecord.HistoryCapacity)
            return $"{nameof(FakeServerSaveRecord.history)}: {record.history.Length}개(최대 {FakeServerSaveRecord.HistoryCapacity})";

        long above = record.saveNumber;
        foreach (FakeServerSaveEntry entry in record.history)
        {
            if (entry == null) return $"{nameof(FakeServerSaveRecord.history)}: 빈 항목이 있음";
            if (entry.saveNumber < 1 || entry.saveNumber >= above) return $"{nameof(FakeServerSaveRecord.history)}: 번호 {entry.saveNumber}이(가) 순서에 맞지 않음";
            if (string.IsNullOrEmpty(entry.saveJson)) return $"{nameof(FakeServerSaveRecord.history)}: 세이브 {entry.saveNumber}이(가) 비어 있음";
            above = entry.saveNumber;
        }
        return null;
    }

    private static string FindBaseError(FakeServerCheckBase checkBase)
    {
        const string key = nameof(FakeServerSaveRecord.checkBase);
        if (checkBase == null) return $"{key}: 없음";
        if (!IsFiniteNonNegative(checkBase.maxEarnedGold)) return $"{key}.{nameof(FakeServerCheckBase.maxEarnedGold)}: 0 이상의 유한한 수가 아님";
        if (!IsFiniteNonNegative(checkBase.maxEarnedExp)) return $"{key}.{nameof(FakeServerCheckBase.maxEarnedExp)}: 0 이상의 유한한 수가 아님";
        if (checkBase.maxEarnedGoldAt < 0 || checkBase.maxEarnedExpAt < 0) return $"{key}: 시각이 0 이상이 아님";
        if (checkBase.maxStage < 0) return $"{key}.{nameof(FakeServerCheckBase.maxStage)}: 0 이상이 아님";
        return null;
    }

    private static bool IsFiniteNonNegative(double value) => value >= 0d && !double.IsInfinity(value);

    // from → from + 1. 단계마다 순수 함수이고 시험(옛 원문 → 결과)이 있다.
    private static JObject Upgrade(JObject root, int from)
    {
        switch (from)
        {
            case 1:
                var upgraded = (JObject)root.DeepClone();
                upgraded[nameof(FakeServerSaveRecord.version)] = 2;
                upgraded[nameof(FakeServerSaveRecord.checkBase)] = JObject.FromObject(new
                {
                    hasBase = false, maxEarnedGold = 0d, maxEarnedGoldAt = 0L, maxEarnedExp = 0d, maxEarnedExpAt = 0L, maxStage = 0,
                });
                return upgraded;
            default:
                throw new InvalidOperationException($"계정 세이브 형식 {from} → {from + 1} 변환이 없습니다.");
        }
    }

    // 그 버전의 필수 키와 형식(JsonUtility는 없는 키를 기본값으로 채워 변환한 뒤에는 손상을 알 수 없다).
    private static string FindShapeError(JObject root, int version)
    {
        string error = FindShapeErrorV1(root);
        if (error != null || version < 2) return error;

        if (!(root[nameof(FakeServerSaveRecord.checkBase)] is JObject checkBase)) return $"{nameof(FakeServerSaveRecord.checkBase)}: 없거나 객체가 아님";
        return CheckBool(checkBase, nameof(FakeServerCheckBase.hasBase))
            ?? CheckNumber(checkBase, nameof(FakeServerCheckBase.maxEarnedGold))
            ?? CheckLong(checkBase, nameof(FakeServerCheckBase.maxEarnedGoldAt))
            ?? CheckNumber(checkBase, nameof(FakeServerCheckBase.maxEarnedExp))
            ?? CheckLong(checkBase, nameof(FakeServerCheckBase.maxEarnedExpAt))
            ?? CheckInt(checkBase, nameof(FakeServerCheckBase.maxStage));
    }

    private static string FindShapeErrorV1(JObject root)
    {
        string error = CheckLong(root, nameof(FakeServerSaveRecord.saveNumber))
            ?? CheckLong(root, nameof(FakeServerSaveRecord.savedAt))
            ?? CheckBool(root, nameof(FakeServerSaveRecord.hasSave))
            ?? CheckString(root, nameof(FakeServerSaveRecord.saveJson));
        if (error != null) return error;

        if (!(root[nameof(FakeServerSaveRecord.history)] is JArray history)) return $"{nameof(FakeServerSaveRecord.history)}: 없거나 배열이 아님";
        foreach (JToken item in history)
        {
            if (!(item is JObject entry)) return $"{nameof(FakeServerSaveRecord.history)}: 객체가 아닌 항목이 있음";
            error = CheckLong(entry, nameof(FakeServerSaveEntry.saveNumber))
                ?? CheckLong(entry, nameof(FakeServerSaveEntry.savedAt))
                ?? CheckString(entry, nameof(FakeServerSaveEntry.saveJson));
            if (error != null) return $"{nameof(FakeServerSaveRecord.history)}: {error}";
        }
        return null;
    }

    private static string CheckLong(JObject parent, string key) =>
        parent[key] is JValue value && value.Value is long ? null : $"{key}: 없거나 정수가 아님";

    // int 칸. JsonUtility는 int를 넘는 값을 알리지 않고 감아 읽는다(4294967298 → 2).
    private static string CheckInt(JObject parent, string key) =>
        parent[key] is JValue value && value.Value is long n && n >= int.MinValue && n <= int.MaxValue ? null : $"{key}: 없거나 int 범위의 정수가 아님";

    private static string CheckNumber(JObject parent, string key) =>
        parent[key] is JValue value && (value.Type == JTokenType.Integer || value.Type == JTokenType.Float) ? null : $"{key}: 없거나 수가 아님";

    private static string CheckBool(JObject parent, string key) =>
        parent[key] is JValue value && value.Value is bool ? null : $"{key}: 없거나 참·거짓이 아님";

    private static string CheckString(JObject parent, string key) =>
        parent[key] is JValue value && value.Type == JTokenType.String ? null : $"{key}: 없거나 글이 아님";
}
