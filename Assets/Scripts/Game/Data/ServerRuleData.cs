using System;
using Newtonsoft.Json;
using UnityEngine;

// 서버의 경제 규칙(엑셀 ServerRuleDatabase 시트의 설정 행 하나, docs/CONFIG_DESIGN.md, SERVER_DESIGN 8-3).
// 서버 전용이다: 진짜 서버라면 서버가 같은 엑셀 내보내기를 읽고, 클라이언트는 이 값을 읽지 않고 응답으로 받는다(무료 보석 양·시각은
// 서버 상태에 실려 온다). 그래서 클라이언트 쪽 데이터(GameData)에는 없고, 조립 지점이 가짜 서버에만 넘긴다. 앱·가짜 서버 말고는
// 이 형식을 쓰지 않는다(ArchitectureTests). 예전에는 엑셀 밖 설정 에셋(FakeServerSettings)이라 변환 검사·튜닝 덮어쓰기를 받지 않았다.
// 엑셀 열 이름 = 필드 이름. 필드 이름을 바꾸면 엑셀 열과 .asset을 같이 맞출 것(CLAUDE.md "직렬화 함정").
[Serializable]
public class ServerRuleData : IData
{
    public int Key => id;

    [SerializeField] private int id;

    [SerializeField] private long initialGems;            // 계정을 처음 만들 때 주는 보석
    [SerializeField] private long freeGemAmount;          // 무료 보석 한 번의 양
    [SerializeField] private long freeGemIntervalSeconds; // 무료 보석을 다시 받기까지의 간격(초, 서버 시각)

    [JsonProperty("id")]
    public int Id { get => id; private set => id = value; }
    [JsonProperty("initialGems")]
    public long InitialGems { get => initialGems; private set => initialGems = value; }
    [JsonProperty("freeGemAmount")]
    public long FreeGemAmount { get => freeGemAmount; private set => freeGemAmount = value; }
    [JsonProperty("freeGemIntervalSeconds")]
    public long FreeGemIntervalSeconds { get => freeGemIntervalSeconds; private set => freeGemIntervalSeconds = value; }
}
