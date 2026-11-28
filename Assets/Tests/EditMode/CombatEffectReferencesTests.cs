using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// 전투 연출(CombatEffectManager)의 씬 참조(구조 점검 C8). 필수는 조립 지점의 참조 검사(시작·빌드)에 들어가고,
// 선택은 대체해서 그리되 숨기지 않고 알린다. 연결된 프리팹은 선택이어도 필요한 컴포넌트가 있어야 한다.
[TestFixture]
public class CombatEffectReferencesTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object obj in created)
        {
            if (obj != null) Object.DestroyImmediate(obj);
        }
        created.Clear();
    }

    [Test]
    public void Empty_ReportsTheThreeRequired_AndFallsBackForTheFourOptional()
    {
        CombatEffectManager effects = NewEffects();

        List<string> errors = ErrorsOf(effects);
        Assert.AreEqual(3, errors.Count, string.Join("\n", errors));
        Assert.IsTrue(errors.Any(e => e.Contains("damageTextPrefab")));
        Assert.IsTrue(errors.Any(e => e.Contains("hitParticlePrefab")));
        Assert.IsTrue(errors.Any(e => e.Contains("dynamicCanvas")));

        Assert.AreEqual(4, FallbacksOf(effects).Count);
    }

    [Test]
    public void RequiredWired_HasNoErrors_AndOptionalStillFallBack()
    {
        CombatEffectManager effects = NewEffects();
        WireRequired(effects);

        CollectionAssert.IsEmpty(ErrorsOf(effects));
        List<string> fallbacks = FallbacksOf(effects);
        Assert.AreEqual(4, fallbacks.Count, "선택 참조는 오류가 아니라 대체(경고)다");
        Assert.IsTrue(fallbacks.Any(f => f.StartsWith("rewardDropPrefab")));
    }

    [Test]
    public void WiredPrefabWithoutItsComponent_IsAnError_EvenIfOptional()
    {
        CombatEffectManager effects = NewEffects();
        WireRequired(effects);
        Set(effects, "damageTextPrefab", Track(new GameObject("NoDamageText")));
        Set(effects, "playerHitParticlePrefab", Track(new GameObject("NoHitParticle")));
        Set(effects, "rewardDropPrefab", Track(new GameObject("NoRewardDrop")));

        List<string> errors = ErrorsOf(effects);
        Assert.AreEqual(3, errors.Count, string.Join("\n", errors));
        Assert.IsTrue(errors.Any(e => e.Contains("damageTextPrefab(NoDamageText)") && e.Contains(nameof(DamageText))));
        Assert.IsTrue(errors.Any(e => e.Contains("playerHitParticlePrefab(NoHitParticle)") && e.Contains(nameof(HitParticle))));
        Assert.IsTrue(errors.Any(e => e.Contains("rewardDropPrefab(NoRewardDrop)") && e.Contains(nameof(RewardDropEffect))));

        Assert.AreEqual(2, FallbacksOf(effects).Count, "연결된 둘은 대체 목록에 없다(동전·상자 그림만)");
    }

    [Test]
    public void AssemblyPoint_ReportsTheEffectErrors()
    {
        var initializer = Track(new GameObject("Initializer")).AddComponent<GameInitializer>();
        Set(initializer, "effects", NewEffects());

        var errors = new List<string>();
        initializer.CollectReferenceErrors(errors);

        Assert.AreEqual(3, errors.Count(e => e.StartsWith("[CombatEffectManager]")), string.Join("\n", errors));
    }

    private CombatEffectManager NewEffects() => Track(new GameObject("Effects")).AddComponent<CombatEffectManager>();

    private void WireRequired(CombatEffectManager effects)
    {
        Set(effects, "damageTextPrefab", Track(new GameObject("DamageText", typeof(DamageText))));
        Set(effects, "hitParticlePrefab", Track(new GameObject("HitParticle", typeof(HitParticle))));
        Set(effects, "dynamicCanvas", Track(new GameObject("Canvas", typeof(Canvas))).GetComponent<Canvas>());
    }

    private static List<string> ErrorsOf(CombatEffectManager effects)
    {
        var errors = new List<string>();
        effects.CollectReferenceErrors(errors);
        return errors;
    }

    private static List<string> FallbacksOf(CombatEffectManager effects)
    {
        var fallbacks = new List<string>();
        effects.CollectFallbacks(fallbacks);
        return fallbacks;
    }

    private static void Set(Object target, string field, object value) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

    private T Track<T>(T obj) where T : Object
    {
        created.Add(obj is Component component ? component.gameObject : obj);
        return obj;
    }
}
