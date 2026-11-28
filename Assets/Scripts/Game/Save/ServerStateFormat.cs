using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

// 서버 소유 상태 형식(ServerStateData)의 유일한 입구(docs/SERVER_DESIGN.md 8-4, 8-8). 서버 상태 캐시(App), 가짜 서버 DB(FakeServer),
// 서버 응답의 상태 검사가 모두 이것을 지난다. 세이브 형식(PlayerSaveFormat)과 같은 순서로 읽는다:
//
//   읽기: JSON 해석(같은 키 두 번 = 손상) → 버전(필수, 1 이상의 정수) → 이 게임보다 크면 거부 → 그 버전의 모양(키와 형식) → 객체 → 값 검사
//   쓰기: 값 검사를 통과한 것만, 현재 버전을 적은 JSON(넘긴 객체는 바꾸지 않는다)
//
// 이 형식은 처음부터 버전이 있다(세이브와 달리 "없으면 1"이 없다). 지금은 v1뿐이라 변환 함수가 없다.
public static class ServerStateFormat
{
    // 형식을 바꾸면 올린다. 올릴 때 Upgrade에 (이전 → 새) 변환을, FindShapeError에 새 버전의 검사를 더한다.
    public const int CurrentVersion = 1;

    public static SaveReadStatus TryRead(string json, out ServerStateData data, out string error)
    {
        data = null;
        if (string.IsNullOrEmpty(json)) { error = "내용이 비어 있음"; return SaveReadStatus.Corrupt; }
        if (!SaveDataValidator.TryParse(json, out JObject root, out error)) return SaveReadStatus.Corrupt;

        JToken versionToken = root[nameof(ServerStateData.version)];
        if (!IsInteger(versionToken, 1, int.MaxValue))
        {
            error = $"{nameof(ServerStateData.version)}: 없거나 1 이상의 정수가 아님";
            return SaveReadStatus.Corrupt;
        }
        int version = (int)(long)((JValue)versionToken).Value;
        if (version > CurrentVersion)
        {
            error = $"더 새로운 형식입니다 (서버 상태 형식 {version}, 이 게임 {CurrentVersion})";
            return SaveReadStatus.TooNew;
        }

        error = FindShapeError(root, version);
        if (error != null) return SaveReadStatus.Corrupt;

        // 옛 버전은 한 단계씩 현재 버전으로 바꾼다. 지금은 v1뿐이라 도는 일이 없다.
        for (int from = version; from < CurrentVersion; from++)
            root = Upgrade(root, from);

        ServerStateData read = JsonUtility.FromJson<ServerStateData>(version == CurrentVersion ? json : root.ToString(Newtonsoft.Json.Formatting.None));
        error = FindValueError(read);
        if (error != null) return SaveReadStatus.Corrupt;

        read.version = CurrentVersion;
        data = read;
        return SaveReadStatus.Ok;
    }

    public static bool TrySerialize(ServerStateData data, bool prettyPrint, out string json, out string error)
    {
        json = null;
        error = FindValueError(data);
        if (error != null) return false;

        ServerStateData copy = data.Clone();
        copy.version = CurrentVersion;
        json = JsonUtility.ToJson(copy, prettyPrint);
        return true;
    }

    // 객체의 값 검사(파일, 서버 응답 공통). 문제가 없으면 null.
    // 개수는 1 이상(가진 장비만), 장비 id는 한 번씩, 나머지는 0 이상. 상한은 보지 않는다(데이터가 줄어도 정상 상태를 막지 않게).
    public static string FindValueError(ServerStateData data)
    {
        if (data == null) return "상태가 없음";
        if (data.revision < 0) return $"{nameof(ServerStateData.revision)}: 0 이상이 아님";
        if (data.gems < 0) return $"{nameof(ServerStateData.gems)}: 0 이상이 아님";
        if (data.freeGemAmount < 0) return $"{nameof(ServerStateData.freeGemAmount)}: 0 이상이 아님";
        if (data.freeGemReadyAt < 0) return $"{nameof(ServerStateData.freeGemReadyAt)}: 0 이상이 아님";
        if (data.equipment == null) return $"{nameof(ServerStateData.equipment)}: 없음";

        var seen = new HashSet<int>();
        foreach (OwnedEquipmentData owned in data.equipment)
        {
            if (owned == null) return $"{nameof(ServerStateData.equipment)}: 빈 항목이 있음";
            if (owned.count < 1) return $"{nameof(ServerStateData.equipment)}: 장비 {owned.id}의 개수 {owned.count}이(가) 1 이상이 아님";
            if (!seen.Add(owned.id)) return $"{nameof(ServerStateData.equipment)}: 장비 {owned.id}이(가) 두 번 있음";
        }
        return null;
    }

    // 그 버전의 모양: 필수 키와 정수 형식. JsonUtility는 없는 키를 0으로, 형식이 다른 값을 0으로 채워서 변환한 뒤에는 손상을 알 수 없다.
    private static string FindShapeError(JObject root, int version)
    {
        switch (version)
        {
            case 1: return FindShapeErrorV1(root);
            default: throw new System.ArgumentOutOfRangeException(nameof(version), version, "검사가 없는 서버 상태 버전");
        }
    }

    private static string FindShapeErrorV1(JObject root)
    {
        string error = CheckLong(root, nameof(ServerStateData.revision))
            ?? CheckLong(root, nameof(ServerStateData.gems))
            ?? CheckLong(root, nameof(ServerStateData.freeGemAmount))
            ?? CheckLong(root, nameof(ServerStateData.freeGemReadyAt));
        if (error != null) return error;

        if (!(root[nameof(ServerStateData.equipment)] is JArray equipment)) return $"{nameof(ServerStateData.equipment)}: 없거나 배열이 아님";
        foreach (JToken item in equipment)
        {
            if (!(item is JObject owned)) return $"{nameof(ServerStateData.equipment)}: 객체가 아닌 항목이 있음";
            if (!IsInteger(owned[nameof(OwnedEquipmentData.id)], int.MinValue, int.MaxValue)) return $"{nameof(ServerStateData.equipment)}: id가 없거나 정수가 아님";
            if (!IsInteger(owned[nameof(OwnedEquipmentData.count)], long.MinValue, long.MaxValue)) return $"{nameof(ServerStateData.equipment)}: count가 없거나 정수가 아님";
        }
        return null;
    }

    private static string CheckLong(JObject parent, string key) =>
        IsInteger(parent[key], long.MinValue, long.MaxValue) ? null : $"{key}: 없거나 정수가 아님";

    private static bool IsInteger(JToken token, long min, long max) =>
        token is JValue value && value.Value is long number && number >= min && number <= max;

    // from → from + 1. 단계마다 순수 함수이고 테스트가 있어야 한다.
    private static JObject Upgrade(JObject root, int from)
    {
        switch (from)
        {
            default:
                throw new System.InvalidOperationException($"서버 상태 형식 {from} → {from + 1} 변환이 없습니다.");
        }
    }
}
