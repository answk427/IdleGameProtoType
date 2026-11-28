using Newtonsoft.Json;
using UnityEngine;

// 장비 등급(docs/SERVER_DESIGN.md 8-3). 화면의 색과 정렬에 쓴다.
// 값은 .asset에 정수로 저장되므로 번호를 바꾸지 않는다(CLAUDE.md "직렬화 함정"). 엑셀에는 이름으로 쓴다.
public enum EquipmentGrade
{
    Common = 1,
    Rare = 2,
    Epic = 3,
}

// 장비가 올리는 능력치(보유 효과, 8-13 S1). 값은 .asset에 정수로 저장되므로 번호를 바꾸지 않는다.
public enum EquipmentStat
{
    MaxHp = 1,
    Attack = 2,
}

// 장비 하나(엑셀 EquipmentDatabase 시트, docs/SERVER_DESIGN.md 8-3). 장착하지 않고 가지고만 있어도 효과가 있고(보유 효과),
// 같은 장비를 여러 개 가지면 효과가 쌓인다. 무엇을 몇 개 가졌는지는 서버 소유 상태다(이 표가 아니다).
// 뽑기 판정은 서버가 한다. 클라이언트의 표는 표시와 미리 판정용이다.
// 엑셀 열 이름 = 필드 이름. 필드 이름을 바꾸면 엑셀 열과 .asset을 같이 맞출 것(CLAUDE.md "직렬화 함정").
[System.Serializable]
public class EquipmentData : IData
{
    public int Key => id;

    [SerializeField] private int id;
    [SerializeField] private string equipmentName;
    [SerializeField] private EquipmentGrade grade;
    [SerializeField] private EquipmentStat statType;
    [SerializeField] private int statValue;   // 장비 하나의 효과(최대 HP 또는 공격력에 더한다). 0 이상
    [SerializeField] private int gachaWeight; // 뽑기 가중치(0 이상). 0이면 뽑기에 나오지 않는다. 확률은 GachaOdds가 계산한다

    [JsonProperty("id")]
    public int Id { get => id; private set => id = value; }
    [JsonProperty("equipmentName")]
    public string EquipmentName { get => equipmentName; private set => equipmentName = value; }
    [JsonProperty("grade")]
    public EquipmentGrade Grade { get => grade; private set => grade = value; }
    [JsonProperty("statType")]
    public EquipmentStat StatType { get => statType; private set => statType = value; }
    [JsonProperty("statValue")]
    public int StatValue { get => statValue; private set => statValue = value; }
    [JsonProperty("gachaWeight")]
    public int GachaWeight { get => gachaWeight; private set => gachaWeight = value; }
}
