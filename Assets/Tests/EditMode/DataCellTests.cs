using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

// 엑셀 칸 하나 → 필드 값(ExcelToJsonConverter.ConvertCell, 튜닝 덮어쓰기도 같은 함수). 형식에 맞지 않으면 null(변환 거부).
// 구조 점검 C6: enum 칸은 정의된 이름 하나만 받는다. 예전에는 Enum.TryParse라 쉼표로 이은 이름이 비트 OR로 합쳐지고
// ("Common, Rare" → Epic, "Character, Skill" → Shop), 숫자("3")도 받았다.
//
// 변환기는 에디터 스크립트(어셈블리 정의 없음, Assembly-CSharp-Editor)라 테스트 어셈블리가 참조할 수 없어서 리플렉션으로 부른다.
[TestFixture]
public class DataCellTests
{
    private static object Convert(object raw, Type type) => ConvertCell.Invoke(null, new[] { raw, type });

    private static readonly MethodInfo ConvertCell = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name == "Assembly-CSharp-Editor")
        .Select(a => a.GetType("ExcelToJsonConverter"))
        .Single(t => t != null)
        .GetMethod("ConvertCell", BindingFlags.Public | BindingFlags.Static);

    // 데이터 행(IData)의 직렬화 필드가 쓰는 enum 전부. 데이터에 enum이 늘면 저절로 들어온다.
    private static IEnumerable<Type> DataEnums() =>
        typeof(IData).Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(IData).IsAssignableFrom(t))
            .SelectMany(t => t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            .Select(f => f.FieldType)
            .Where(t => t.IsEnum)
            .Distinct()
            .OrderBy(t => t.Name);

    [Test]
    public void DataEnums_AreFound()
    {
        CollectionAssert.IsSupersetOf(DataEnums().ToList(), new[] { typeof(EquipmentGrade), typeof(GameContent), typeof(MovePolicy) });
    }

    [TestCaseSource(nameof(DataEnums))]
    public void EnumCell_AcceptsEachDefinedName_IgnoringCaseAndSurroundingSpaces(Type type)
    {
        foreach (string name in Enum.GetNames(type))
        {
            object expected = Enum.Parse(type, name);
            Assert.AreEqual(expected, Convert(name, type), name);
            Assert.AreEqual(expected, Convert(name.ToLowerInvariant(), type), name.ToLowerInvariant());
            Assert.AreEqual(expected, Convert($"  {name.ToUpperInvariant()} ", type), name.ToUpperInvariant());
        }
    }

    [TestCaseSource(nameof(DataEnums))]
    public void EnumCell_RejectsNumbers_AndNameLists(Type type)
    {
        string[] names = Enum.GetNames(type);
        foreach (string first in names)
        {
            foreach (string second in names)
            {
                Assert.IsNull(Convert($"{first}, {second}", type), $"{first}, {second}");
                Assert.IsNull(Convert($"{first},{second}", type), $"{first},{second}");
            }
        }

        foreach (object value in Enum.GetValues(type))
        {
            long number = System.Convert.ToInt64(value);
            Assert.IsNull(Convert(number.ToString(), type), $"글자 칸의 숫자 {number}");
            Assert.IsNull(Convert((double)number, type), $"숫자 칸 {number}");
        }

        Assert.IsNull(Convert("NotAName", type));
        Assert.IsNull(Convert(names[0] + "|" + names[0], type));
    }

    [Test]
    public void EnumCell_TheReportedCombinations_AreRejected()
    {
        Assert.IsNull(Convert("Common, Rare", typeof(EquipmentGrade)), "예전에는 Epic(1 | 2 = 3)");
        Assert.IsNull(Convert("Character, Skill", typeof(GameContent)), "예전에는 Shop(1 | 2 = 3)");
    }
}
