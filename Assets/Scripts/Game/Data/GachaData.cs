using Newtonsoft.Json;
using UnityEngine;

// 뽑기 상품 하나(엑셀 GachaDatabase 시트, docs/SERVER_DESIGN.md 8-3). 화면에는 행마다 버튼 하나(예: 1회, 10회).
// pullCount번 뽑는 것이 요청 하나이고 보석 차감도 한 번(gemCost)이다.
// 판정은 서버가 한다. 클라이언트의 표는 표시와 미리 판정(보석이 모자라면 보내지 않음)용이고, 서버가 모르는 상품은 서버가 거절한다.
// 엑셀 열 이름 = 필드 이름. 필드 이름을 바꾸면 엑셀 열과 .asset을 같이 맞출 것(CLAUDE.md "직렬화 함정").
[System.Serializable]
public class GachaData : IData
{
    public int Key => id;

    [SerializeField] private int id;
    [SerializeField] private string productName;
    [SerializeField] private int pullCount; // 한 번에 뽑는 수(1 이상)
    [SerializeField] private int gemCost;   // 요청 하나에 드는 보석(1 이상)

    [JsonProperty("id")]
    public int Id { get => id; private set => id = value; }
    [JsonProperty("productName")]
    public string ProductName { get => productName; private set => productName = value; }
    [JsonProperty("pullCount")]
    public int PullCount { get => pullCount; private set => pullCount = value; }
    [JsonProperty("gemCost")]
    public int GemCost { get => gemCost; private set => gemCost = value; }
}
