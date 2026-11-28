using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

// GameObject 풀(그림 쪽). 조립 지점(GameInitializer)이 쓰는 쪽(BattleView, CombatEffectManager)에 넘긴다(정적 조회 없음,
// docs/COMBAT_ARCHITECTURE.md 12절 5-R5). 전투원(시뮬레이션)의 풀은 따로 있다(EnemyRoster).
// 꺼낸 객체의 상태(위치, 회전, 부모)는 꺼낼 때의 인자가 전부 정한다. 지난번 쓰임새(부모 등)가 남지 않는다.
public class PoolManager : MonoBehaviour
{
    // 프리팹을 키값으로, 해당 프리팹의 전용 '유니티 풀'을 값으로 가지는 딕셔너리
    private Dictionary<GameObject, IObjectPool<GameObject>> poolDict = new Dictionary<GameObject, IObjectPool<GameObject>>();

    // 해당 프리팹의 풀. 없으면 null(만들지 않는다. 꺼낼 때는 Spawn이 만들고, 돌려놓을 때는 없으면 파괴한다).
    private IObjectPool<GameObject> GetPool(GameObject prefab) =>
        poolDict.TryGetValue(prefab, out IObjectPool<GameObject> pool) ? pool : null;

    // 풀이 없을 때만 부른다(Spawn).
    private IObjectPool<GameObject> CreatePool(GameObject prefab)
    {
        // 유니티 내장 풀 4대 지침 세팅
        IObjectPool<GameObject> newPool = new ObjectPool<GameObject>(
            createFunc: () => Instantiate(prefab),             // 1. 없을 땐 Instantiate
            actionOnGet: (obj) => obj.SetActive(true),         // 2. 꺼낼 땐 켜기
            actionOnRelease: (obj) => obj.SetActive(false),    // 3. 반납할 땐 끄기
            actionOnDestroy: (obj) => Destroy(obj),            // 4. 용량 꽉 차면 진짜 파괴
            collectionCheck: true,
            defaultCapacity: 10,
            maxSize: 100
        );
        poolDict.Add(prefab, newPool);
        return newPool;
    }

    // parent가 null이면 부모 없이 둔다. 다시 꺼낸 객체가 지난번 부모 밑에 있으면 떼어 낸다(구조 점검 C5:
    // 같은 몬스터 프리팹을 보스(spawnRoot 밑)와 일반(부모 없음)으로 같이 쓰면 일반 몬스터가 보스 부모 밑에 남았다).
    public GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null, bool worldPositionStays = true)
    {
        IObjectPool<GameObject> pool = GetPool(prefab) ?? CreatePool(prefab);
        GameObject obj = pool.Get();

        obj.transform.position = position;
        obj.transform.rotation = rotation;

        // UI 오브젝트 등 캔버스(부모) 설정이 필요할 때를 위한 옵션
        if (parent != null)
        {
            obj.transform.SetParent(parent, worldPositionStays);

            if (obj.transform is RectTransform rect)
            {
                rect.localScale = Vector3.one;
                rect.localRotation = Quaternion.identity;
            }
        }
        else if (obj.transform.parent != null)
        {
            obj.transform.SetParent(null, worldPositionStays);
        }

        return obj;
    }

    public void Despawn(GameObject prefab, GameObject obj)
    {
        if (prefab == null || obj == null) return;

        IObjectPool<GameObject> pool = GetPool(prefab);
        if (pool != null)
        {
            pool.Release(obj);
        }
        else
        {
            // 풀이 이미 비워졌다(ClearPool). 돌려놓을 곳이 없으니 화면에 남지 않게 파괴한다.
            Destroy(obj);
        }
    }

    // 특정 프리팹 Pool 삭제
    public void ClearPool(GameObject prefab)
    {
        if (poolDict.ContainsKey(prefab))
        {
            poolDict[prefab].Clear();
            poolDict.Remove(prefab);
        }
    }

    public void ClearAllPools()
    {
        foreach (var pool in poolDict.Values)
        {
            pool.Clear();
        }
        poolDict.Clear();
    }
}
