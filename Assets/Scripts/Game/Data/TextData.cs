using Newtonsoft.Json;
using UnityEngine;

// 화면 글 한 줄(엑셀 TextDatabase 시트, 현지화 자리 docs/UI_DESIGN.md 10-11).
// - id: 행 번호(데이터 파이프라인의 정수 키). Unity Localization의 표도 "키 id + 키 이름" 모양이라 패키지로 옮길 때 그대로 간다.
// - key: 코드(TextKeys)·프리팹(TextLabel)·데이터 이름 규칙(DataTextKeys)이 부르는 이름. 소문자와 점(예: save_error.title).
// - ko: 한국어 글. {0}, {1}…은 코드가 넣는 값의 자리다(TextTemplate). 두 번째 언어는 열(en …)로 더한다(그때 패키지).
// 엑셀 열 이름 = 필드 이름. 필드 이름을 바꾸면 엑셀 열과 .asset을 같이 맞출 것(CLAUDE.md "직렬화 함정").
[System.Serializable]
public class TextData : IData
{
    public int Key => id;

    [SerializeField] private int id;
    [SerializeField] private string key;
    [SerializeField] private string ko;

    [JsonProperty("id")]
    public int Id { get => id; private set => id = value; }
    [JsonProperty("key")]
    public string TextKey { get => key; private set => key = value; }
    [JsonProperty("ko")]
    public string Ko { get => ko; private set => ko = value; }
}
