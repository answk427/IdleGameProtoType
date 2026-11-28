using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

// GameObject 풀(PoolManager): 꺼낸 객체의 상태는 꺼낼 때의 인자가 전부 정한다(구조 점검 C5).
// 같은 몬스터 프리팹을 보스(spawnRoot 밑)와 일반(부모 없음)으로 같이 쓰면, 예전에는 다시 꺼낸 일반 몬스터가 보스 부모 밑에 남았다.
[TestFixture]
public class PoolManagerTests
{
    private readonly List<Object> created = new List<Object>();
    private PoolManager pools;
    private GameObject prefab;
    private Transform bossRoot;

    [SetUp]
    public void SetUp()
    {
        pools = Track(new GameObject("Pools")).AddComponent<PoolManager>();
        prefab = Track(new GameObject("MonsterPrefab"));
        prefab.SetActive(false);
        bossRoot = Track(new GameObject("BossRoot")).transform;
        bossRoot.position = new Vector3(5f, 2f, 0f);
    }

    [TearDown]
    public void TearDown()
    {
        // 풀의 Clear는 Destroy(플레이 전용)를 쓰므로 부르지 않고 직접 지운다.
        foreach (Object obj in created)
        {
            if (obj != null) Object.DestroyImmediate(obj);
        }
        created.Clear();
    }

    [Test]
    public void ReusedWithoutParent_LeavesThePreviousParent_AndKeepsTheWorldPosition()
    {
        GameObject boss = Spawn(new Vector3(3f, 1f, 0f), bossRoot);
        Assert.AreSame(bossRoot, boss.transform.parent);
        pools.Despawn(prefab, boss);

        var position = new Vector3(-7f, 0.5f, 0f);
        GameObject normal = Spawn(position, null);

        Assert.AreSame(boss, normal, "풀에서 다시 꺼낸 같은 객체");
        Assert.IsNull(normal.transform.parent, "부모 없이 꺼내면 지난번 부모(보스 자리)를 떼어 낸다");
        Assert.AreEqual(position, normal.transform.position);
        Assert.IsTrue(normal.activeSelf);
    }

    [Test]
    public void ReusedWithParent_TakesTheNewParent()
    {
        GameObject first = Spawn(Vector3.zero, null);
        pools.Despawn(prefab, first);

        var position = new Vector3(1f, 2f, 0f);
        GameObject again = Spawn(position, bossRoot);

        Assert.AreSame(first, again);
        Assert.AreSame(bossRoot, again.transform.parent);
        Assert.AreEqual(position, again.transform.position, "부모를 붙여도 월드 위치는 꺼낼 때의 값");
    }

    private GameObject Spawn(Vector3 position, Transform parent) =>
        Track(pools.Spawn(prefab, position, Quaternion.identity, parent));

    private T Track<T>(T obj) where T : Object
    {
        if (!created.Contains(obj)) created.Add(obj);
        return obj;
    }
}
