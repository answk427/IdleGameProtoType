using System;
using System.Collections.Generic;
using System.Globalization;

// 화면 글의 자리 표시 문법(docs/UI_DESIGN.md 10-11). string.Format과 같은 규칙이고, 글 표의 데이터 검사(TextDatabase)가 쓴다.
// - 자리: {번호} 또는 {번호:형식}(예: {1:00}). 번호는 0부터 빈틈없이(번역에서 자리 하나가 빠지면 값이 사라지므로 잡는다).
// - 괄호 그대로: {{ 와 }}.
// Unity Localization의 Smart String도 {0} 자리를 같은 뜻으로 읽는다(패키지로 옮겨도 글은 그대로).
public static class TextTemplate
{
    // 자리 수(가장 큰 번호 + 1, 자리가 없으면 0). 문법이 틀리면 false와 이유.
    public static bool TryParse(string template, out int placeholderCount, out string error)
    {
        placeholderCount = 0;
        error = null;
        if (template == null)
        {
            error = "글이 없습니다";
            return false;
        }

        var seen = new HashSet<int>();
        int max = -1;
        for (int i = 0; i < template.Length; i++)
        {
            char c = template[i];
            if (c == '}')
            {
                if (i + 1 < template.Length && template[i + 1] == '}') { i++; continue; }
                error = $"{i + 1}번째 글자의 '}}'에 여는 괄호가 없습니다(괄호 그대로는 '}}}}')";
                return false;
            }
            if (c != '{') continue;
            if (i + 1 < template.Length && template[i + 1] == '{') { i++; continue; }

            int close = template.IndexOf('}', i + 1);
            if (close < 0)
            {
                error = $"{i + 1}번째 글자의 '{{'가 닫히지 않았습니다(괄호 그대로는 '{{{{')";
                return false;
            }

            string inside = template.Substring(i + 1, close - i - 1);
            int digits = 0;
            while (digits < inside.Length && inside[digits] >= '0' && inside[digits] <= '9') digits++;
            if (digits == 0 || (digits < inside.Length && inside[digits] != ':') || inside.IndexOf('{') >= 0
                || !int.TryParse(inside.Substring(0, digits), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                error = $"자리 '{{{inside}}}'가 잘못됐습니다({{0}} 또는 {{0:00}} 모양)";
                return false;
            }

            seen.Add(index);
            max = Math.Max(max, index);
            i = close;
        }

        for (int n = 0; n <= max; n++)
        {
            if (seen.Contains(n)) continue;
            error = $"{{{n}}} 자리가 없습니다(자리는 0부터 빈틈없이)";
            return false;
        }

        // 형식 부분(:00 등)까지 string.Format이 받아들이는지 정수로 한 번 넣어 본다.
        var args = new object[max + 1];
        for (int n = 0; n < args.Length; n++) args[n] = 0;
        try
        {
            string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException e)
        {
            error = $"형식이 잘못됐습니다: {e.Message}";
            return false;
        }

        placeholderCount = max + 1;
        return true;
    }
}
