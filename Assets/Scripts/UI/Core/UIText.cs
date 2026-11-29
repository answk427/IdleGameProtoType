using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// 화면 글 조회(현지화 자리, docs/UI_DESIGN.md 10-11). 글은 화면 글 표(엑셀 TextDatabase 시트)에서 오고, 부르는 쪽은 키로만 부른다:
// 코드는 TextKeys, 데이터 행의 이름은 DataTextKeys(skill.<id>.name 등), 프리팹의 고정 글은 TextLabel.
// 정적 조회는 없다: 조립 지점이 데이터 한 벌의 글 표로 만들어 UIRoot.Prepare에 넘기고, Presenter는 생성자로 받는다.
//
// - 자리 표시는 {0}, {1:00}(string.Format, 고정 문화권). 숫자 표기(1.2K, 1,000)는 언어와 무관해서 코드가 만들어 넣는다.
// - 없는 키, 자리가 넘긴 값보다 많은 글: "[키]"를 보이고 키마다 에러를 한 번 남긴다. 데이터 검사(키 모양, 자리 문법, 데이터 이름)와
//   구조 테스트(TextKeys ↔ 표 1:1, TextLabel의 키)가 빌드 전에 막으므로 실행 중에는 나오지 않아야 한다.
// - 두 번째 언어가 오면(Unity Localization) 이 클래스의 안만 바뀐다. 키와 부르는 자리는 그대로다.
public sealed class UIText
{
    private readonly Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);

    // texts: 키 → 글. 같은 키는 앞의 것(표의 같은 키는 데이터 검사가 막는다).
    public UIText(IEnumerable<KeyValuePair<string, string>> texts)
    {
        if (texts == null) throw new ArgumentNullException(nameof(texts));
        foreach (KeyValuePair<string, string> pair in texts)
        {
            if (pair.Key != null && pair.Value != null && !this.texts.ContainsKey(pair.Key)) this.texts.Add(pair.Key, pair.Value);
        }
    }

    // 데이터 한 벌의 글 표에서(한국어 열).
    public static UIText From(TextDatabase table)
    {
        if (table == null) throw new ArgumentNullException(nameof(table));
        var pairs = new List<KeyValuePair<string, string>>(table.Entries.Count);
        foreach (TextData row in table.Entries)
        {
            if (row != null) pairs.Add(new KeyValuePair<string, string>(row.TextKey, row.Ko));
        }
        return new UIText(pairs);
    }

    public int Count => texts.Count;

    public bool Has(string key) => key != null && texts.ContainsKey(key);

    public string Get(string key)
    {
        if (key != null && texts.TryGetValue(key, out string text)) return text;
        return ReportMissingKey(key);
    }

    public string Format(string key, object arg0) => FormatWith(key, new[] { arg0 });

    public string Format(string key, object arg0, object arg1) => FormatWith(key, new[] { arg0, arg1 });

    private string FormatWith(string key, object[] args)
    {
        if (key == null || !texts.TryGetValue(key, out string template)) return ReportMissingKey(key);

        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return ReportPlaceholderMismatch(key, template, args.Length);
        }
    }

    // ── 진단(키마다 한 번). 문장은 로그를 남기는 메서드 안에서 만든다(구조 테스트: 화면 어셈블리의 한글은 진단 출구 옆에만) ──

    private static string Shown(string key) => "[" + (key ?? "null") + "]";

    private string ReportMissingKey(string key)
    {
        string shown = Shown(key);
        if (reported.Add(key ?? "")) Debug.LogError($"[UIText] 화면 글 표에 없는 키입니다: {shown}. 엑셀 TextDatabase 시트와 TextKeys를 확인하세요.");
        return shown;
    }

    private string ReportPlaceholderMismatch(string key, string template, int given)
    {
        string shown = Shown(key);
        if (reported.Add(key)) Debug.LogError($"[UIText] {shown}의 글 \"{template}\"에 넘긴 값({given}개)보다 자리가 많습니다. 엑셀 TextDatabase 시트를 확인하세요.");
        return shown;
    }
}
