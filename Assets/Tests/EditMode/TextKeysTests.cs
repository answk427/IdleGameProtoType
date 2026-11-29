using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

// 코드·프리팹의 키와 실제 화면 글 표가 맞는가(현지화 자리, docs/UI_DESIGN.md 10-11).
// - TextKeys의 상수 ↔ 표의 화면 글 행(데이터 이름 skill.<id>.name 등을 뺀 것)은 1:1: 상수가 표에 없으면 화면에 "[키]"가 나오고,
//   표의 행을 부르는 상수가 없으면 안 쓰는 글이 쌓인다.
// - 종류(enum) → 키: 모든 값에 키가 있다(탭, 업그레이드, 장비 능력치).
// - 프리팹·씬의 고정 글(TextLabel)의 키는 TextKeys의 상수다.
[TestFixture]
public class TextKeysTests
{
    private static List<(string member, string key)> KeyConstants()
    {
        var keys = new List<(string, string)>();
        void Collect(Type type)
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.IsLiteral && field.FieldType == typeof(string)) keys.Add(($"{type.Name}.{field.Name}", (string)field.GetRawConstantValue()));
            }
            foreach (Type nested in type.GetNestedTypes(BindingFlags.Public)) Collect(nested);
        }
        Collect(typeof(TextKeys));
        return keys;
    }

    private static HashSet<string> TableKeys() => new HashSet<string>(TestText.Table.Entries.Where(r => r != null).Select(r => r.TextKey));

    [Test]
    public void KeyConstants_AreWellFormed_Unique_AndNotDataNames()
    {
        List<(string member, string key)> keys = KeyConstants();
        Assert.Greater(keys.Count, 50, "상수를 읽었는가");
        foreach ((string member, string key) in keys)
        {
            Assert.IsTrue(TextDatabase.IsValidKey(key), $"{member}: '{key}'의 모양");
            Assert.IsFalse(DataTextKeys.TryParseName(key, out _, out _), $"{member}: '{key}'는 데이터 이름 규칙의 키와 겹친다");
        }
        var duplicates = keys.GroupBy(k => k.key).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(k => k.member))}");
        CollectionAssert.IsEmpty(duplicates, "같은 키를 두 상수가 가리킨다(뜻이 같으면 상수도 하나)");
    }

    [Test]
    public void KeyConstants_AndTheTable_AreOneToOne()
    {
        HashSet<string> table = TableKeys();
        var constants = new HashSet<string>(KeyConstants().Select(k => k.key));

        var missing = constants.Where(k => !table.Contains(k)).OrderBy(k => k);
        CollectionAssert.IsEmpty(missing, "TextKeys에 있는데 화면 글 표(엑셀 TextDatabase)에 없는 키(화면에 \"[키]\"가 나온다)");

        var unused = table.Where(k => !constants.Contains(k) && !DataTextKeys.TryParseName(k, out _, out _)).OrderBy(k => k);
        CollectionAssert.IsEmpty(unused, "화면 글 표에 있는데 부르는 상수가 없는 행(안 쓰는 글이면 지우고, 쓰면 TextKeys에 더한다)");
    }

    [Test]
    public void EveryEnumValue_HasAKey_InTheTable()
    {
        HashSet<string> table = TableKeys();
        foreach (UITabType tab in Enum.GetValues(typeof(UITabType)))
        {
            if (tab == UITabType.None) { Assert.IsNull(TextKeys.TabName(tab)); continue; }
            Assert.IsTrue(table.Contains(TextKeys.TabName(tab) ?? ""), $"탭 {tab}의 이름");
        }
        foreach (UpgradeStatType type in Enum.GetValues(typeof(UpgradeStatType)))
            Assert.IsTrue(table.Contains(TextKeys.UpgradeName(type) ?? ""), $"업그레이드 {type}의 이름");
        foreach (EquipmentStat stat in Enum.GetValues(typeof(EquipmentStat)))
            Assert.IsTrue(table.Contains(TextKeys.EquipmentStatName(stat) ?? ""), $"장비 능력치 {stat}의 이름");
    }

    [Test]
    public void PrefabAndSceneLabels_UseKeyConstants()
    {
        var constants = new HashSet<string>(KeyConstants().Select(k => k.key));
        var labels = new List<(string where, string key)>();

        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/UI", "Assets/Prefabs" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            foreach (TextLabel label in prefab.GetComponentsInChildren<TextLabel>(true))
            {
                labels.Add(($"{path}: {label.name}", label.Key));
                Assert.IsNotNull(label.GetComponent<TMP_Text>(), $"{path}: {label.name}에 글(TMP_Text)이 없다");
            }
        }

        // 씬에 직접 놓인 고정 글과 프리팹 인스턴스의 키 덮어쓰기(지금은 없다: 씬의 고정 글은 HUD 프리팹 안에 있다).
        var temp = new GameObject("TextLabelScript", typeof(RectTransform), typeof(TextMeshProUGUI));
        try
        {
            MonoScript script = MonoScript.FromMonoBehaviour(temp.AddComponent<TextLabel>());
            Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(script, out string scriptGuid, out long _));
            foreach (string scenePath in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" }).Select(AssetDatabase.GUIDToAssetPath))
            {
                string yaml = File.ReadAllText(scenePath);
                foreach (string block in Regex.Split(yaml, @"\n--- "))
                {
                    if (!block.Contains("guid: " + scriptGuid)) continue;
                    Match key = Regex.Match(block, @"\n  key: (.*)");
                    labels.Add(($"{scenePath}(씬의 TextLabel)", key.Success ? key.Groups[1].Value.Trim() : null));
                }
                foreach (Match modification in Regex.Matches(yaml, @"propertyPath: key\s*\n\s*value: (.*)"))
                    labels.Add(($"{scenePath}(키 덮어쓰기)", modification.Groups[1].Value.Trim()));
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(temp);
        }

        Assert.Greater(labels.Count, 0, "고정 글을 찾았는가");
        var offenders = labels.Where(l => string.IsNullOrEmpty(l.key) || !constants.Contains(l.key)).Select(l => $"{l.where}: '{l.key}'");
        CollectionAssert.IsEmpty(offenders, "고정 글(TextLabel)의 키는 TextKeys의 상수여야 한다");
    }

    // 고정 글은 창을 만들 때(WindowHost) 한 번 채워진다: 프리팹에 적힌 자리 글이 아니라 표의 글이 보인다.
    [Test]
    public void ApplyAll_WritesTheTableText_IncludingInactiveChildren()
    {
        var root = new GameObject("Root", typeof(RectTransform));
        try
        {
            var child = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            child.transform.SetParent(root.transform, false);
            child.SetActive(false);
            var label = child.AddComponent<TextLabel>();
            var so = new SerializedObject(label);
            so.FindProperty("key").stringValue = TextKeys.Shop.GemsLabel;
            so.ApplyModifiedPropertiesWithoutUndo();
            child.GetComponent<TMP_Text>().text = "자리 글";

            TextLabel.ApplyAll(root, TestText.Real);

            Assert.AreEqual("보석", child.GetComponent<TMP_Text>().text);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }
}
