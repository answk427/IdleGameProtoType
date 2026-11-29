using System.Collections.Generic;

// 시험용 화면 글(docs/UI_DESIGN.md 10-11). Presenter 시험은 실제 글 표(데이터 한 벌의 TextDatabase)를 읽어서 게임과 같은 문장을 본다.
// 시험이 만든 데이터 행(장비 99 등)의 이름처럼 실제 표에 없는 글은 With로 더한다(같은 키면 더한 쪽이 이긴다).
public static class TestText
{
    public static TextDatabase Table
    {
        get
        {
            var errors = new List<string>();
            GameTables tables = HeadlessGame.Load<GameDataAssets>().Prepare(errors);
            if (tables == null) throw new System.InvalidOperationException(string.Join("\n", errors));
            return tables.Texts;
        }
    }

    public static UIText Real => UIText.From(Table);

    public static UIText With(params (string key, string text)[] extra)
    {
        var pairs = new List<KeyValuePair<string, string>>();
        foreach ((string key, string text) in extra) pairs.Add(new KeyValuePair<string, string>(key, text));
        foreach (TextData row in Table.Entries)
        {
            if (row != null) pairs.Add(new KeyValuePair<string, string>(row.TextKey, row.Ko));
        }
        return new UIText(pairs);
    }

    // 표 없이 쓰는 빈 글(창 시스템 시험처럼 글을 보지 않는 곳). 부르면 "[키]"와 에러가 나므로 글을 보는 시험에는 쓰지 않는다.
    public static UIText Empty => new UIText(new KeyValuePair<string, string>[0]);
}
