using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

public enum SaveReadStatus
{
    Ok,
    Corrupt, // 해석할 수 없거나 그 버전의 모양이 아님
    TooNew,  // 이 게임보다 새 형식. 읽지 않는다(옛 앱이 읽고 다시 쓰면 새 형식에만 있는 값이 사라진다)
}

// 세이브 형식(player_save.json)의 유일한 입구(docs/SERVER_DESIGN.md 8-8). 세이브 파일, 개발 도구 백업,
// 진행도 교체(Game.LoadSnapshot)가 모두 이것을 지난다.
//
//   읽기: JSON 해석 → 버전(없으면 1) → 이 게임보다 크면 거부 → 그 버전의 검사(SaveDataValidator) → 한 단계씩 현재 버전으로 변환 → 객체
//   쓰기: 현재 버전을 적은 JSON + 읽기와 같은 검사
//
// 버전을 먼저 본다. 더 새 형식은 키가 달라도 손상이 아니라 "더 새 버전"이다.
public static class PlayerSaveFormat
{
    // 형식을 바꾸면(필드 이름·구조, 새 필수 필드) 올린다. 올릴 때 Upgrade에 (이전 → 새) 변환을, SaveDataValidator에 새 버전의 검사를 더한다.
    //   v1: 진행도(스탯, 골드, 스테이지)
    //   v2(2026-11-29, 받아오기 B1): + serverSaveNumber(이어진 서버 세이브의 번호). v1 → v2는 0(서버와 맞춘 적 없음)
    public const int CurrentVersion = 2;

    public static SaveReadStatus TryRead(string json, out PlayerSaveData data, out string error)
    {
        data = null;
        if (!SaveDataValidator.TryParse(json, out JObject root, out error)) return SaveReadStatus.Corrupt;

        error = SaveDataValidator.ReadVersion(root, out int version);
        if (error != null) return SaveReadStatus.Corrupt;
        if (version > CurrentVersion)
        {
            error = $"더 새로운 버전의 게임에서 저장된 세이브입니다 (세이브 형식 {version}, 이 게임 {CurrentVersion})";
            return SaveReadStatus.TooNew;
        }

        error = SaveDataValidator.FindError(root, version);
        if (error != null) return SaveReadStatus.Corrupt;

        // 옛 버전은 한 단계씩 현재 버전으로 바꾼다.
        for (int from = version; from < CurrentVersion; from++)
            root = Upgrade(root, from);

        // 바꾸지 않았으면 받은 JSON을 그대로 변환한다(한 번 더 직렬화하며 수가 달라질 여지를 두지 않는다).
        data = JsonUtility.FromJson<PlayerSaveData>(version == CurrentVersion ? json : root.ToString(Formatting.None));
        data.saveVersion = CurrentVersion;
        return SaveReadStatus.Ok;
    }

    // 쓸 JSON. 현재 버전을 적고, 읽기와 같은 검사를 통과해야 한다(JsonUtility는 NaN/Infinity도 그대로 쓴다.
    // 그런 파일은 다음 실행에서 막히므로 쓰지 않는다). 넘긴 객체는 바꾸지 않는다.
    public static bool TrySerialize(PlayerSaveData data, bool prettyPrint, out string json, out string error)
    {
        json = null;
        if (data == null) { error = "저장할 데이터가 없습니다."; return false; }

        PlayerSaveData copy = data.Clone();
        copy.saveVersion = CurrentVersion;
        string text = JsonUtility.ToJson(copy, prettyPrint);
        if (TryRead(text, out _, out error) != SaveReadStatus.Ok) return false;

        json = text;
        return true;
    }

    // 두 세이브의 진행도가 같은가(서버 세이브 번호와 형식 번호는 보지 않는다: 진행도가 아니다). 서버의 세이브가 이 기기가 올린 것인지,
    // 올린 세이브가 처음 상태인지 볼 때 쓴다(docs/SERVER_DESIGN.md 8-19).
    public static bool SameProgress(PlayerSaveData a, PlayerSaveData b)
    {
        if (a == null || b == null) return false;
        return JsonUtility.ToJson(ProgressOnly(a)) == JsonUtility.ToJson(ProgressOnly(b));
    }

    // 처음 상태(세이브가 없을 때의 새 진행도)인가.
    public static bool IsInitial(PlayerSaveData data) => SameProgress(data, new PlayerSaveData());

    private static PlayerSaveData ProgressOnly(PlayerSaveData data)
    {
        PlayerSaveData copy = data.Clone();
        copy.saveVersion = CurrentVersion;
        copy.serverSaveNumber = 0;
        return copy;
    }

    // from → from + 1. 단계마다 순수 함수이고 테스트가 있어야 한다(옛 세이브 원문 → 변환 결과).
    private static JObject Upgrade(JObject root, int from)
    {
        switch (from)
        {
            case 1:
                // 서버 세이브 번호가 생겼다. 옛 세이브는 서버와 맞춘 적이 없다고 본다(0): 서버에 세이브가 있으면 첫 올리기가 충돌로 알린다.
                var upgraded = (JObject)root.DeepClone();
                upgraded[nameof(PlayerSaveData.saveVersion)] = 2;
                upgraded[nameof(PlayerSaveData.serverSaveNumber)] = 0L;
                return upgraded;
            default:
                throw new System.InvalidOperationException($"세이브 형식 {from} → {from + 1} 변환이 없습니다.");
        }
    }
}
