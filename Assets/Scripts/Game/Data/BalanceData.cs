using System;
using Newtonsoft.Json;
using UnityEngine;

// 게임 전체에 하나인 밸런스 설정(엑셀 BalanceDatabase 시트의 행 하나, id 1, 구조 점검 A6).
// 예전에는 엑셀 밖 설정 에셋(BalanceConfig)이라 변환기 검사·데이터 검사(흐름 시간 말고)·튜닝 덮어쓰기를 받지 않았다.
// 설정마다 행을 두지 않고 형식 있는 열을 둔 이유: 값 열이 하나면 형식도 하나라, 성장 배율(float)과 흐름 시간(double) 중
// 한쪽 계산이 비트 단위로 달라진다. 수 형식은 옛 에셋과 같다.
// 엑셀 열 이름 = 필드 이름. 필드 이름을 바꾸면 엑셀 열과 .asset을 같이 맞출 것(CLAUDE.md "직렬화 함정").
[Serializable]
public class BalanceData : IData
{
    // 설정 행의 id는 SettingsRow.Id(설정 표 공통, SettingsTable). 표에는 이 행 하나만 있어야 한다(BalanceDatabase.Validate).
    public int Key => id;

    [SerializeField] private int id;

    // 스테이지 성장 계수: 최종 배수 = base^스테이지 번호(GameData.TryGetMonster). 모든 스테이지 공통.
    [SerializeField] private float hpGrowthBase;     // 몬스터 체력
    [SerializeField] private float damageGrowthBase; // 몬스터 공격력
    [SerializeField] private float goldGrowthBase;   // 처치 골드

    // 흐름의 대기 시간(초, D24, docs/COMBAT_ARCHITECTURE.md 10-3). 0이면 그 대기가 없다. 시뮬레이션 시간이라 배속에서 같이 빨라진다.
    // double인 이유: 흐름은 대기를 단계 수로 세는데 float면 0.1 같은 값이 한 단계 늘어난다.
    [SerializeField] private double encounterClearDelay; // 인카운터의 적이 모두 죽은 뒤 시체를 남겨 두는 시간
    [SerializeField] private double bossIntroDelay;      // 보스 도전을 받은 뒤 보스가 나오기까지
    [SerializeField] private double transitionDuration;  // 스테이지 전환 전체 길이(가운데에서 스테이지가 바뀐다)

    // 플레이어 공격 간격의 하한(초). 공격 속도 업그레이드가 간격을 줄여도 이 아래로 내려가지 않는다(PlayerStats).
    [SerializeField] private float minAttackInterval;

    [JsonProperty("id")]
    public int Id { get => id; private set => id = value; }
    [JsonProperty("hpGrowthBase")]
    public float HpGrowthBase { get => hpGrowthBase; private set => hpGrowthBase = value; }
    [JsonProperty("damageGrowthBase")]
    public float DamageGrowthBase { get => damageGrowthBase; private set => damageGrowthBase = value; }
    [JsonProperty("goldGrowthBase")]
    public float GoldGrowthBase { get => goldGrowthBase; private set => goldGrowthBase = value; }
    [JsonProperty("encounterClearDelay")]
    public double EncounterClearDelay { get => encounterClearDelay; private set => encounterClearDelay = value; }
    [JsonProperty("bossIntroDelay")]
    public double BossIntroDelay { get => bossIntroDelay; private set => bossIntroDelay = value; }
    [JsonProperty("transitionDuration")]
    public double TransitionDuration { get => transitionDuration; private set => transitionDuration = value; }
    [JsonProperty("minAttackInterval")]
    public float MinAttackInterval { get => minAttackInterval; private set => minAttackInterval = value; }
}
