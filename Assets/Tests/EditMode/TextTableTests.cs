using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

// 화면 글 표의 규칙과 조회(현지화 자리, docs/UI_DESIGN.md 10-11). 지금 글이 아니라 규칙을 극단값으로 본다.
// - 자리 표시 문법(TextTemplate): 0부터 빈틈없이, 괄호 짝, 형식 부분, 괄호 그대로.
// - 데이터 이름 규칙(DataTextKeys): <표>.<id>.name 의 왕복과 아닌 것.
// - 데이터 검사(TextDatabase.Validate): 키 모양·같은 키·빈 글·자리 문법·데이터 행마다 이름·주인 없는 이름.
// - 조회(UIText): 없는 키·자리가 넘긴 값보다 많은 글은 "[키]"와 키마다 한 번의 에러.
[TestFixture]
public class TextTableTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) Object.DestroyImmediate(o);
        created.Clear();
    }

    private static TextData Row(int id, string key, string ko) =>
        new JObject { ["id"] = id, ["key"] = key, ["ko"] = ko }.ToObject<TextData>();

    private TextDatabase Table(params TextData[] rows)
    {
        var table = ScriptableObject.CreateInstance<TextDatabase>();
        created.Add(table);
        table.ReplaceRows(rows);
        return table;
    }

    private T Make<T>() where T : ScriptableObject
    {
        var t = ScriptableObject.CreateInstance<T>();
        created.Add(t);
        return t;
    }

    private List<string> Validate(TextDatabase table, SkillDatabase skills = null, EquipmentDatabase equipment = null, GachaDatabase gacha = null) =>
        TextDatabase.Validate(table, skills ?? Make<SkillDatabase>(), equipment ?? Make<EquipmentDatabase>(), gacha ?? Make<GachaDatabase>());

    // ── 자리 표시 문법 ──

    [TestCase("", 0)]
    [TestCase("확인", 0)]
    [TestCase("Lv.{0}", 1)]
    [TestCase("{1} / {0}", 2)]
    [TestCase("보스 {0}:{1:00}", 2)]
    [TestCase("{0}{0}{0}", 1)]
    [TestCase("괄호 {{그대로}}", 0)]
    [TestCase("{{{0}}}", 1)]
    [TestCase("{9}{8}{7}{6}{5}{4}{3}{2}{1}{0}", 10)]
    public void Template_ValidShapes(string template, int expected)
    {
        Assert.IsTrue(TextTemplate.TryParse(template, out int count, out string error), error);
        Assert.AreEqual(expected, count);
    }

    [TestCase("{1}", "{0} 자리가 없습니다")]
    [TestCase("{0} {2}", "{1} 자리가 없습니다")]
    [TestCase("{", "닫히지 않았습니다")]
    [TestCase("}", "여는 괄호가 없습니다")]
    [TestCase("값 {0", "닫히지 않았습니다")]
    [TestCase("{a}", "잘못됐습니다")]
    [TestCase("{}", "잘못됐습니다")]
    [TestCase("{-1}", "잘못됐습니다")]
    [TestCase("{0,5}", "잘못됐습니다")]
    [TestCase("{ 0}", "잘못됐습니다")]
    [TestCase("{0{1}}", "잘못됐습니다")]
    [TestCase("{99999999999}", "잘못됐습니다")]
    public void Template_InvalidShapes_AreRejectedWithAReason(string template, string reason)
    {
        Assert.IsFalse(TextTemplate.TryParse(template, out _, out string error));
        StringAssert.Contains(reason, error);
    }

    [Test]
    public void Template_Null_IsRejected()
    {
        Assert.IsFalse(TextTemplate.TryParse(null, out _, out string error));
        Assert.IsNotEmpty(error);
    }

    // ── 데이터 이름 규칙 ──

    [TestCase(1)]
    [TestCase(0)]
    [TestCase(int.MaxValue)]
    public void DataNameKeys_RoundTrip(int id)
    {
        foreach ((string key, string table) in new[]
        {
            (DataTextKeys.SkillName(id), DataTextKeys.Skill),
            (DataTextKeys.EquipmentName(id), DataTextKeys.Equipment),
            (DataTextKeys.GachaProductName(id), DataTextKeys.Gacha),
        })
        {
            Assert.IsTrue(TextDatabase.IsValidKey(key), key);
            Assert.IsTrue(DataTextKeys.TryParseName(key, out string parsedTable, out int parsedId), key);
            Assert.AreEqual(table, parsedTable);
            Assert.AreEqual(id, parsedId);
        }
    }

    [TestCase("skill.level_too_low")]
    [TestCase("skill.name")]
    [TestCase("skill..name")]
    [TestCase("skill.01.name")]
    [TestCase("skill.-1.name")]
    [TestCase("skill.1.title")]
    [TestCase("monster.1.name")]
    [TestCase("equipment.stat.attack")]
    [TestCase("skill.99999999999.name")]
    [TestCase("")]
    [TestCase(null)]
    public void DataNameKeys_OtherKeysAreNotDataNames(string key)
    {
        Assert.IsFalse(DataTextKeys.TryParseName(key, out _, out _), key);
    }

    // ── 데이터 검사 ──

    [Test]
    public void Validate_AValidTable_HasNoErrors()
    {
        CollectionAssert.IsEmpty(Validate(Table(Row(1, "common.confirm", "확인"), Row(2, "hud.boss_time", "보스 {0}:{1:00}"))));
    }

    [TestCase("")]
    [TestCase("confirm")]
    [TestCase("Common.Confirm")]
    [TestCase("save error.title")]
    [TestCase("a..b")]
    [TestCase("1a.b")]
    [TestCase(".a.b")]
    [TestCase("a.b.")]
    [TestCase("화면.글")]
    public void Validate_BadKeyShape_IsAnError(string key)
    {
        List<string> errors = Validate(Table(Row(1, key, "글")));
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("key", errors[0]);
    }

    [Test]
    public void Validate_SameKeyTwice_IsAnError()
    {
        List<string> errors = Validate(Table(Row(1, "common.ok", "확인"), Row(2, "common.ok", "예")));
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("두 번", errors[0]);
    }

    [TestCase(null)]
    [TestCase("")]
    public void Validate_EmptyText_IsAnError(string ko)
    {
        List<string> errors = Validate(Table(Row(1, "common.ok", ko)));
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("비어", errors[0]);
    }

    [Test]
    public void Validate_BadPlaceholder_IsAnError_WithTheKey()
    {
        List<string> errors = Validate(Table(Row(1, "tab.locked.level", "Lv.{1}부터 열립니다")));
        Assert.AreEqual(1, errors.Count, string.Join("\n", errors));
        StringAssert.Contains("tab.locked.level", errors[0]);
        StringAssert.Contains("{0} 자리가 없습니다", errors[0]);
    }

    [Test]
    public void Validate_EveryDataRowNeedsItsName_AndNamesNeedTheirRow()
    {
        var skills = Make<SkillDatabase>();
        skills.ReplaceRows(new[] { TestSkills.CreateEntry(id: 1), TestSkills.CreateEntry(id: 2) });
        var equipment = Make<EquipmentDatabase>();
        equipment.ReplaceRows(new[] { TestServer.Equip(7, weight: 1, value: 1, stat: EquipmentStat.Attack) });
        var gacha = Make<GachaDatabase>();
        gacha.ReplaceRows(new[] { TestServer.Product(3, 1, 1) });

        List<string> errors = Validate(Table(
            Row(1, DataTextKeys.SkillName(1), "강타"),
            Row(2, DataTextKeys.SkillName(99), "없는 스킬"),        // 주인 없음
            Row(3, DataTextKeys.EquipmentName(7), "검"),
            Row(4, DataTextKeys.GachaProductName(4), "없는 상품")),  // 주인 없음
            skills, equipment, gacha);

        Assert.AreEqual(4, errors.Count, string.Join("\n", errors));
        Assert.IsTrue(errors.Any(e => e.Contains("skill.99.name") && e.Contains("주인")), "주인 없는 스킬 이름");
        Assert.IsTrue(errors.Any(e => e.Contains("gacha.4.name") && e.Contains("주인")), "주인 없는 상품 이름");
        Assert.IsTrue(errors.Any(e => e.Contains("스킬 2") && e.Contains("skill.2.name")), "이름 없는 스킬");
        Assert.IsTrue(errors.Any(e => e.Contains("뽑기 상품 3") && e.Contains("gacha.3.name")), "이름 없는 상품");
    }

    [Test]
    public void Validate_MissingTable_IsAnError()
    {
        List<string> errors = TextDatabase.Validate(null, null, null, null);
        Assert.AreEqual(1, errors.Count);
    }

    // ── 조회 ──

    [Test]
    public void Text_GetsAndFormats()
    {
        UIText text = UIText.From(Table(Row(1, "common.level", "Lv.{0}"), Row(2, "hud.boss_time", "보스 {0}:{1:00}"), Row(3, "common.ok", "확인")));

        Assert.AreEqual(3, text.Count);
        Assert.AreEqual("확인", text.Get("common.ok"));
        Assert.AreEqual("Lv.12", text.Format("common.level", 12));
        Assert.AreEqual("보스 1:05", text.Format("hud.boss_time", 1, 5));
        Assert.AreEqual("Lv.-1", text.Format("common.level", -1), "값은 그대로 넣는다(판정은 부르는 쪽)");
        Assert.AreEqual("Lv.{x}", text.Format("common.level", "{x}"), "넣는 값의 괄호는 글이 아니다");
    }

    [Test]
    public void Text_MissingKey_ShowsTheKey_AndReportsOncePerKey()
    {
        UIText text = UIText.From(Table(Row(1, "common.ok", "확인")));

        LogAssert.Expect(LogType.Error, new Regex(@"\[UIText\].*\[nothing\.here\]"));
        Assert.AreEqual("[nothing.here]", text.Get("nothing.here"));
        Assert.AreEqual("[nothing.here]", text.Format("nothing.here", 1), "두 번째는 로그 없이");
        LogAssert.Expect(LogType.Error, new Regex(@"\[UIText\].*\[null\]"));
        Assert.AreEqual("[null]", text.Get(null));
        LogAssert.NoUnexpectedReceived();
    }

    [Test]
    public void Text_MorePlaceholdersThanValues_ShowsTheKey_AndReports()
    {
        UIText text = UIText.From(Table(Row(1, "character.exp", "EXP {0} / {1}")));

        LogAssert.Expect(LogType.Error, new Regex(@"\[UIText\].*character\.exp"));
        Assert.AreEqual("[character.exp]", text.Format("character.exp", 1));
        Assert.AreEqual("EXP 1 / 2", text.Format("character.exp", 1, 2));
        Assert.AreEqual("EXP 1 / 2", text.Format("character.exp", 1, 2), "맞게 부르면 그대로");
        LogAssert.NoUnexpectedReceived();
    }

    [Test]
    public void Text_SameKeyTwice_KeepsTheFirst_AndSkipsEmptyRows()
    {
        var pairs = new[]
        {
            new KeyValuePair<string, string>("common.ok", "확인"),
            new KeyValuePair<string, string>("common.ok", "예"),
            new KeyValuePair<string, string>(null, "키 없음"),
            new KeyValuePair<string, string>("common.none", null),
        };
        var text = new UIText(pairs);
        Assert.AreEqual(1, text.Count);
        Assert.AreEqual("확인", text.Get("common.ok"));
        Assert.IsFalse(text.Has("common.none"));
    }
}
