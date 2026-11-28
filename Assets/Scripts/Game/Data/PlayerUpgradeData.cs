using System;
using Newtonsoft.Json;
using UnityEngine;

// 업그레이드 한 종류의 효과와 비용(엑셀 PlayerUpgradeDatabase 시트, 구조 점검 A6). 키 = 업그레이드 종류.
// 예전에는 엑셀 밖 설정 에셋(PlayerUpgradeConfig)이라 변환기 검사·데이터 검사·튜닝 덮어쓰기를 받지 않았다.
// 수 형식은 그 에셋과 같다(증가량·비용 배율 float, 기본 비용 int): 같은 값이면 능력치와 비용이 비트 단위로 같다.
// 엑셀 열 이름 = 필드 이름. 필드 이름을 바꾸면 엑셀 열과 .asset을 같이 맞출 것(CLAUDE.md "직렬화 함정").
[Serializable]
public class PlayerUpgradeData : IData
{
    public int Key => (int)stat;

    [SerializeField] private UpgradeStatType stat;
    // 한 단계에 바뀌는 양. HP·공격력은 더하는 값, 공격 속도는 공격 간격(초)을 줄이는 양(하한은 BalanceData.minAttackInterval).
    [SerializeField] private float amountPerLevel;
    // 비용 = baseCost × costMultiplier^지금 단계(반올림).
    [SerializeField] private int baseCost;
    [SerializeField] private float costMultiplier;
    // 최대 단계. 0이면 제한이 없다.
    [SerializeField] private int maxLevel;

    [JsonProperty("stat")]
    public UpgradeStatType Stat { get => stat; private set => stat = value; }
    [JsonProperty("amountPerLevel")]
    public float AmountPerLevel { get => amountPerLevel; private set => amountPerLevel = value; }
    [JsonProperty("baseCost")]
    public int BaseCost { get => baseCost; private set => baseCost = value; }
    [JsonProperty("costMultiplier")]
    public float CostMultiplier { get => costMultiplier; private set => costMultiplier = value; }
    [JsonProperty("maxLevel")]
    public int MaxLevel { get => maxLevel; private set => maxLevel = value; }

    // 지금 단계(level)에서 한 단계 올리는 비용. 지수적으로 커지므로 int가 아니라 GameNumber다(int는 약 21억에서 넘친다).
    public GameNumber CostAt(int level) => GameNumber.Round(baseCost * Math.Pow(costMultiplier, level));

    // 이 단계에서 더 올릴 수 없는가(최대 단계 0 = 제한 없음).
    public bool IsMaxedAt(int level) => maxLevel > 0 && level >= maxLevel;
}
