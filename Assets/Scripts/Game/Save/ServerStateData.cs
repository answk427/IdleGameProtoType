using System;

// 서버 소유 상태의 저장 모양(docs/SERVER_DESIGN.md 8-4). 서버 응답, 서버 상태 캐시(server_cache.json), 가짜 서버 DB(fake_server.json)가
// 같은 모양이다. JSON과 오가는 길(버전, 검사)은 ServerStateFormat 하나다.
// 바깥에 보이는 상태는 ServerOwnedState(반응형)이고, 이것은 경계를 넘는 사본이다(받으면 복사해 쥐고, 줄 때는 사본을 준다, D49).
// 필드 이름이 JSON 키다(JsonUtility). 이름을 바꾸면 형식 버전을 올린다(CLAUDE.md "저장 시스템" ⚠️와 같다).
[Serializable]
public class ServerStateData
{
    // 형식 번호. 쓸 때 ServerStateFormat이 현재 버전을 적는다.
    public int version = ServerStateFormat.CurrentVersion;
    // 서버가 이 상태를 바꿀 때마다 +1. 클라이언트는 이번 실행에서 받은 것보다 작은 응답을 버린다(8-4 순서 규칙).
    public long revision;
    // 보석(서버 소유 재화, 정수). GameNumber가 아니다(서버가 정산하는 정확한 정수, 8-13).
    public long gems;
    // 가진 장비만(개수 1 이상), 장비 id마다 하나.
    public OwnedEquipmentData[] equipment = new OwnedEquipmentData[0];
    // 다음 무료 보석의 양과 받을 수 있는 서버 시각(UTC, Unix 밀리초).
    public long freeGemAmount;
    public long freeGemReadyAt;

    public ServerStateData Clone()
    {
        var copy = (ServerStateData)MemberwiseClone();
        if (equipment != null)
        {
            copy.equipment = new OwnedEquipmentData[equipment.Length];
            for (int i = 0; i < equipment.Length; i++) copy.equipment[i] = equipment[i]?.Clone();
        }
        return copy;
    }
}

// 가진 장비 하나: 장비 표(EquipmentDatabase)의 id와 개수.
[Serializable]
public class OwnedEquipmentData
{
    public int id;
    public long count;

    public OwnedEquipmentData() { }

    public OwnedEquipmentData(int id, long count)
    {
        this.id = id;
        this.count = count;
    }

    public OwnedEquipmentData Clone() => new OwnedEquipmentData(id, count);
}
