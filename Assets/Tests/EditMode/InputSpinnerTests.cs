using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// 입력 차단의 스피너(docs/UI_DESIGN.md 7장, CONFIG_DESIGN 3단계): 모양은 프리팹(InputSpinner), 언제 보일지는 InputBlocker.
// 편집 모드에서는 화면 시간이 흐르지 않아서 "지연 전에는 숨음"과 "새 차단의 첫 프레임"만 본다(지연 뒤에 보이는 것은 사본 플레이에서 확인).
[TestFixture]
public class InputSpinnerTests
{
    private readonly List<Object> created = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in created) if (o != null) Object.DestroyImmediate(o);
        created.Clear();
    }

    private GameObject Make(string name, params System.Type[] components)
    {
        var go = new GameObject(name, components);
        created.Add(go);
        return go;
    }

    private InputSpinner Prefab() => Make("SpinnerPrefab", typeof(RectTransform), typeof(Image), typeof(InputSpinner)).GetComponent<InputSpinner>();

    [Test]
    public void Blocker_MakesOneSpinnerFromThePrefab_HiddenBeforeTheDelay()
    {
        GameObject root = Make("Root", typeof(RectTransform));
        var blocker = new InputBlocker(root.transform, 0.3f, Prefab());

        InputSpinner[] spinners = root.GetComponentsInChildren<InputSpinner>(true);
        Assert.AreEqual(1, spinners.Length, "차단 층에 하나");
        Assert.IsFalse(spinners[0].Visible);

        using (blocker.Acquire("시험"))
        {
            blocker.Tick();
            Assert.IsFalse(spinners[0].Visible, "지연 전에는 보이지 않는다");
        }
    }

    // 차단이 다 풀리면 스피너도 숨는다: 지난 차단에서 보였던 스피너가 다음 차단이 걸린 첫 프레임(Tick 전)에 보이지 않는다.
    [Test]
    public void Release_HidesTheSpinner_SoTheNextBlockStartsHidden()
    {
        GameObject root = Make("Root", typeof(RectTransform));
        var blocker = new InputBlocker(root.transform, 0.3f, Prefab());
        InputSpinner spinner = root.GetComponentInChildren<InputSpinner>(true);

        using (blocker.Acquire("첫 차단")) spinner.Visible = true; // 지연을 넘겨 보였던 상태
        Assert.IsFalse(spinner.Visible, "풀리면 숨는다");
        using (blocker.Acquire("다음 차단"))
        {
            Assert.IsFalse(spinner.Visible);
        }
    }

    [Test]
    public void WithoutAPrefab_TheBlockerStillBlocks()
    {
        GameObject root = Make("Root", typeof(RectTransform));
        var blocker = new InputBlocker(root.transform, 0.3f);
        using (blocker.Acquire("시험"))
        {
            blocker.Tick();
            Assert.IsTrue(blocker.IsBlocked.Value);
        }
        Assert.IsFalse(blocker.IsBlocked.Value);
        Assert.AreEqual(0, root.GetComponentsInChildren<InputSpinner>(true).Length);
    }

    [Test]
    public void Spin_TurnsClockwiseAtThePrefabsSpeed()
    {
        InputSpinner spinner = Prefab(); // 기본 180도/초
        spinner.Spin(0.5f);
        Assert.AreEqual(270f, spinner.transform.localEulerAngles.z, 0.01f, "-90도");
    }
}
