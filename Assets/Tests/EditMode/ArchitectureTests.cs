using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using NUnit.Framework;

// 어셈블리 경계의 규칙(docs/COMBAT_ARCHITECTURE.md 13절)을 컴파일된 어셈블리로 확인한다.
// - 참조 방향: Core ← Simulation ← Game ← View ← UI ← App. Core·Simulation은 Unity를 참조하지 않는다.
//   asmdef가 강제하지만 asmdef는 손으로 고칠 수 있어서, 실제로 컴파일된 참조(쓰는 것만 남는다)를 본다.
// - 읽기 전용 접점(13-6, D52): 바깥(View, UI, App, DevTools)은 전투를 진행하는 구체 형식을 필드·속성·인자·반환형·사건으로 쥐지 않는다.
//   메서드 안의 형 변환은 보지 못한다(리뷰 몫).
// - 화면이 없는 층(Core, Simulation, Game)에는 MonoBehaviour 같은 Unity 컴포넌트가 없다.
// - 진행도의 경계(구조 점검 C2): 진행도 형식의 공개 면은 읽기 전용 상태와 검사된 명령(GameSession)뿐이다. 검사 없는 쓰기는
//   internal이라 컴파일러가 막고, 여기서는 그것이 다시 공개되지 않는지와 친구 접근(테스트, 개발자 도구)의 범위를 본다.
//   개발자 도구가 쓰는 게임 층의 internal 멤버는 보상 경로 하나다(도구 어셈블리의 IL을 읽는다).
// - 서버(docs/SERVER_DESIGN.md 8-10): 가짜 서버는 "다른 기계"라 따로 둔 어셈블리(FakeServer)다. Core·Simulation·Game만 참조하고
//   App·DevTools(·테스트)만 그것을 참조한다. 서버 소유 상태의 공개 면도 진행도와 같다(읽기 전용 상태, 적용은 internal).
//   적용 함수가 internal이어도 서버 응답을 만드는 길(명령 서비스 + 서버 접점)이 열려 있으면 화면 쪽이 상태를 바꿀 수 있다:
//   명령 서비스를 만드는 것은 조립 지점(App)뿐이고 서버 접점(IGameServer)을 구현하는 것은 FakeServer뿐이다(IL과 형식으로 본다).
// - 로그: 정보 로그는 개발용 GameLog.Trace(릴리스 빌드에서 호출째 빠짐)뿐이다. 게임 어셈블리에서 Debug.Log를 직접 부르는 곳은
//   로그를 받는 UnityLogSink 하나다(릴리스에 개발용 로그가 다시 상시로 남지 않게, TODO "코드 품질").
// - 설정의 원천(docs/CONFIG_DESIGN.md): 게임 값은 엔진 설정에서 오지 않는다. 엔진의 시간 설정을 읽는 곳은 관계 검사 하나다.
//   서버 전용 표(서버 규칙)는 데이터 한 벌을 지나지만 조립 지점과 가짜 서버만 쓴다(클라이언트는 서버 응답으로 받는다).
[TestFixture]
public class ArchitectureTests
{
    private const string Prefix = "IdleGameProtoType.";

    private static readonly Assembly Core = typeof(GameNumber).Assembly;
    private static readonly Assembly Simulation = typeof(Combatant).Assembly;
    private static readonly Assembly GameLayer = typeof(Game).Assembly;
    private static readonly Assembly View = typeof(BattleView).Assembly;
    private static readonly Assembly UI = typeof(UIRoot).Assembly;
    private static readonly Assembly App = typeof(GameInitializer).Assembly;
    private static readonly Assembly Tools = typeof(DevTools).Assembly;
    private static readonly Assembly FakeServer = typeof(FakeGameServer).Assembly;

    // 전투를 만들고 진행하는 구체 형식. 주인(Game)과 시뮬레이션만 쥔다.
    private static readonly Type[] OwnerOnly =
    {
        typeof(Combatant), typeof(CombatWorld), typeof(EncounterDirector), typeof(SimulationLoop), typeof(SimClock),
        typeof(SkillLoadout), typeof(Skill), typeof(CombatActions), typeof(ActionRunner), typeof(CombatScheduler), typeof(EnemyRoster),
    };

    [Test]
    public void Assemblies_AreWhereTheLayersSayTheyAre()
    {
        string[] expected = { "Core", "Simulation", "Game", "View", "UI", "App", "DevTools", "FakeServer" };
        Assembly[] actual = { Core, Simulation, GameLayer, View, UI, App, Tools, FakeServer };
        for (int i = 0; i < expected.Length; i++) Assert.AreEqual(Prefix + expected[i], actual[i].GetName().Name);
    }

    [Test]
    public void References_GoOneWay_AndCoreAndSimulationHaveNoEngine()
    {
        var allowed = new Dictionary<Assembly, string[]>
        {
            [Core] = new string[0],
            [Simulation] = new[] { "Core" },
            [GameLayer] = new[] { "Core", "Simulation" },
            [View] = new[] { "Core", "Simulation", "Game" },
            [UI] = new[] { "Core", "Simulation", "Game", "View" },
            [App] = new[] { "Core", "Simulation", "Game", "View", "UI", "FakeServer" },
            // 가짜 서버는 게임 규칙(표, 뽑기 확률, 저장 형식)까지만 안다. 화면 쪽 층은 가짜 서버를 모른다(위 목록에 없다).
            [FakeServer] = new[] { "Core", "Simulation", "Game" },
        };

        foreach (KeyValuePair<Assembly, string[]> pair in allowed)
        {
            string name = pair.Key.GetName().Name;
            foreach (AssemblyName reference in pair.Key.GetReferencedAssemblies())
            {
                if (!reference.Name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                string layer = reference.Name.Substring(Prefix.Length);
                Assert.Contains(layer, pair.Value, $"{name}이(가) {reference.Name}을(를) 참조한다(한 방향 위반)");
            }
        }

        foreach (Assembly engineFree in new[] { Core, Simulation })
        {
            string[] engine = engineFree.GetReferencedAssemblies().Select(r => r.Name)
                .Where(n => n.StartsWith("UnityEngine", StringComparison.Ordinal) || n.StartsWith("UnityEditor", StringComparison.Ordinal)).ToArray();
            CollectionAssert.IsEmpty(engine, $"{engineFree.GetName().Name}이(가) Unity를 참조한다");
        }
    }

    [Test]
    public void LayersWithoutScreens_HaveNoUnityComponents()
    {
        foreach (Assembly assembly in new[] { Core, Simulation, GameLayer, FakeServer })
        {
            string[] components = assembly.GetTypes().Where(t => typeof(UnityEngine.Component).IsAssignableFrom(t)).Select(t => t.FullName).ToArray();
            CollectionAssert.IsEmpty(components, $"{assembly.GetName().Name}에 Unity 컴포넌트가 있다");
        }
    }

    [Test]
    public void Observers_HoldOnlyReadOnlySurfaces()
    {
        var violations = new List<string>();
        foreach (Assembly assembly in new[] { View, UI, App, Tools, FakeServer })
        {
            foreach (Type type in assembly.GetTypes()) CollectViolations(type, violations);
        }

        CollectionAssert.IsEmpty(violations, "바깥은 읽기 전용 접점(IReadOnlyCombatWorld, IEncounterFlow, IReadOnlyCombatant)만 쥔다:\n" + string.Join("\n", violations));
    }

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static void CollectViolations(Type type, List<string> into)
    {
        void Check(Type used, string where)
        {
            Type owner = FindOwnerOnly(used);
            if (owner != null) into.Add($"{type.FullName}.{where}: {owner.Name}");
        }

        foreach (FieldInfo field in type.GetFields(Declared)) Check(field.FieldType, field.Name);
        foreach (PropertyInfo property in type.GetProperties(Declared)) Check(property.PropertyType, property.Name);
        foreach (EventInfo e in type.GetEvents(Declared)) Check(e.EventHandlerType, e.Name);
        foreach (MethodInfo method in type.GetMethods(Declared))
        {
            Check(method.ReturnType, method.Name + " 반환");
            foreach (ParameterInfo parameter in method.GetParameters()) Check(parameter.ParameterType, $"{method.Name}({parameter.Name})");
        }
        foreach (ConstructorInfo constructor in type.GetConstructors(Declared))
        {
            foreach (ParameterInfo parameter in constructor.GetParameters()) Check(parameter.ParameterType, $"생성자({parameter.Name})");
        }
    }

    // 형식 안(배열, 참조, 제네릭 인자)까지 본다.
    private static Type FindOwnerOnly(Type type)
    {
        if (type == null) return null;
        if (type.HasElementType) return FindOwnerOnly(type.GetElementType());
        if (Array.IndexOf(OwnerOnly, type) >= 0) return type;
        if (type.IsGenericType)
        {
            foreach (Type argument in type.GetGenericArguments())
            {
                Type found = FindOwnerOnly(argument);
                if (found != null) return found;
            }
        }
        return null;
    }

    // ── 진행도의 경계 (구조 점검 C2) ──────────────────────────

    // 바깥이 쥐는 진행도 형식(과 같은 모양의 서버 소유 상태). 명령(결과를 돌려주는 메서드)은 주인인 세션에만 있다.
    private static readonly Type[] ProgressSurfaces = { typeof(GameSession), typeof(PlayerStats), typeof(ContentUnlocks), typeof(ServerOwnedState) };

    // 예전에 공개였던 검사 없는 쓰기와 그 짝. 어느 진행도 형식에서도 공개가 아니어야 한다.
    private static readonly string[] UncheckedWrites =
    {
        "Apply", "ToSaveData", "SetCurrentStageNumber", "GrantReward", "RecomputeFromData", "Recompute",
        "Initialize", "LoadSave", "AddExp", "AddGold", "LoadGold", "TrySpendGold", "Upgrade", "GetSaveData",
        "ApplyInitial", "ApplyResponse", "Set",
    };

    // 형식째 게임 층 안에만 있는 것: 골드 지갑, 업그레이드 단계 칸(저장 데이터를 직접 올린다).
    private static readonly Type[] GameLayerOnly =
    {
        typeof(GoldWallet), typeof(IUpgradeStat), typeof(HpUpgradeStat), typeof(AttackUpgradeStat), typeof(AttackSpeedUpgradeStat),
    };

    private const BindingFlags PublicDeclared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Test]
    public void Progress_PublicSurface_IsReadOnlyState_AndCheckedCommandsOnTheSession()
    {
        var violations = new List<string>();
        foreach (Type type in ProgressSurfaces)
        {
            // 서버 소유 상태는 예외다(docs/SERVER_DESIGN.md 8-20): 조립 지점이 게임보다 먼저 빈 상태를 만들어 명령 서비스가 계정 받기로 채운다.
            // 빈 상태를 만드는 것으로는 값을 바꿀 수 없다(채우는 길은 응답 하나: 아래의 ApplyInitial·ApplyResponse가 공개가 아님을 본다).
            if (type != typeof(ServerOwnedState) && type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).Length > 0)
                violations.Add($"{type.Name}: 공개 생성자(만드는 길은 Game.TryCreate 하나)");

            foreach (MethodInfo method in type.GetMethods(PublicDeclared))
            {
                if (method.IsSpecialName) continue; // 속성 접근자는 아래에서 본다
                if (method.ReturnType == typeof(void))
                    violations.Add($"{type.Name}.{method.Name}: 공개 void 메서드(결과 없는 쓰기)");
                bool isCommand = method.ReturnType.IsEnum && method.ReturnType.Name.EndsWith("Result", StringComparison.Ordinal);
                if (isCommand && type != typeof(GameSession))
                    violations.Add($"{type.Name}.{method.Name}: 공개 명령은 GameSession에만 있다");
                if (Array.IndexOf(UncheckedWrites, method.Name) >= 0)
                    violations.Add($"{type.Name}.{method.Name}: 검사 없는 쓰기가 공개다");
            }

            foreach (PropertyInfo property in type.GetProperties(PublicDeclared))
            {
                if (property.SetMethod != null && property.SetMethod.IsPublic) violations.Add($"{type.Name}.{property.Name}: 공개 setter");
                if (FindGameLayerOnly(property.PropertyType) != null) violations.Add($"{type.Name}.{property.Name}: 안에만 있어야 할 형식을 낸다");
            }

            foreach (FieldInfo field in type.GetFields(PublicDeclared))
                violations.Add($"{type.Name}.{field.Name}: 공개 필드");
        }

        foreach (Type hidden in GameLayerOnly)
        {
            if (hidden.IsVisible) violations.Add($"{hidden.Name}: 공개 형식(게임 층 안에만 있어야 한다)");
        }

        CollectionAssert.IsEmpty(violations, "진행도는 바깥에 읽기 전용 상태와 검사된 명령만 낸다:\n" + string.Join("\n", violations));
    }

    // 친구 접근은 둘뿐이다: 테스트, 개발자 도구(에디터·개발 빌드만). 시뮬레이션과 다른 층에는 없다(D52).
    [Test]
    public void FriendAccess_IsOnlyTheGameLayers_ForTestsAndDevTools()
    {
        foreach (Assembly assembly in new[] { Core, Simulation, View, UI, App, Tools, FakeServer })
        {
            CollectionAssert.IsEmpty(assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Select(a => a.AssemblyName).ToArray(),
                $"{assembly.GetName().Name}이(가) 친구 접근을 준다");
        }

        string[] friends = GameLayer.GetCustomAttributes<InternalsVisibleToAttribute>().Select(a => a.AssemblyName)
            .OrderBy(n => n, StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(new[] { Prefix + "DevTools", Prefix + "EditModeTests" }, friends);
    }

    // 개발자 도구가 쓰는 게임 층의 internal 멤버는 보상 경로(처치 보상과 같은 함수) 하나다(docs/DEV_TOOLS.md 2장 원칙 2).
    // 그래서 진행도를 통째로 바꾸는 것은 Game.LoadSnapshot(공개, 검사 + 재시작)을 지나고, 이후 서버 상태의 internal 적용 함수도
    // 도구에서 부르지 않는다(docs/SERVER_DESIGN.md 8-10). 메서드 본문(람다·지역 함수의 생성된 형식 포함)의 IL에서 참조하는 멤버를 모두 읽는다.
    private static readonly string[] DevToolsMayUse = { "GameSession.GrantReward" };

    [Test]
    public void DevTools_UseOnlyTheRewardPath_OfTheGameLayersInternals()
    {
        var used = new SortedSet<string>(StringComparer.Ordinal);
        var unreadable = new List<string>();
        foreach (Type type in Tools.GetTypes())
        {
            IEnumerable<MethodBase> bodies = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
            foreach (MethodBase method in bodies)
            {
                foreach (MemberInfo member in ReferencedMembers(method, unreadable))
                {
                    string name = GameLayerInternalName(member);
                    if (name != null) used.Add(name);
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL의 참조를 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.Contains(used, "GameSession.GrantReward", "도구의 \"더하기\"는 보상 경로를 쓴다(이 검사가 실제로 IL을 읽는지도 본다)");
        CollectionAssert.IsSubsetOf(used, DevToolsMayUse, "도구가 게임 층의 internal을 더 쓴다: " + string.Join(", ", used));
    }

    // ── 서버 응답을 만드는 길 (8-10) ─────────────────────────

    [Test]
    public void ServerResponses_ComeOnlyThroughTheCompositionRoot_AndTheFakeServer()
    {
        var violations = new List<string>();
        var unreadable = new List<string>();
        ConstructorInfo[] serviceConstructors = typeof(ServerCommandService).GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        foreach (Assembly assembly in new[] { Core, Simulation, GameLayer, View, UI, App, Tools, FakeServer })
        {
            foreach (Type type in assembly.GetTypes())
            {
                // 서버 접점의 구현은 FakeServer에만(진짜 서버로 바꿀 때도 그 구현이 하나 더 생길 뿐 화면 쪽에는 생기지 않는다).
                if (typeof(IGameServer).IsAssignableFrom(type) && type != typeof(IGameServer) && assembly != FakeServer)
                    violations.Add($"{type.FullName}: IGameServer 구현(FakeServer에만)");

                if (assembly == App) continue;
                IEnumerable<MethodBase> bodies = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
                foreach (MethodBase method in bodies)
                {
                    foreach (MemberInfo member in ReferencedMembers(method, unreadable))
                    {
                        if (member is ConstructorInfo ctor && Array.IndexOf(serviceConstructors, ctor) >= 0)
                            violations.Add($"{type.FullName}.{method.Name}: 명령 서비스를 만든다(조립 지점 App에서만)");
                    }
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL의 참조를 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.IsEmpty(violations, "서버 소유 상태를 바꾸는 응답은 조립 지점이 고른 서버에서만 온다:\n" + string.Join("\n", violations));

        // 이 검사가 실제로 IL을 읽는지: 조립 지점은 명령 서비스를 만든다.
        bool appConstructs = typeof(GameInitializer).GetMethods(Declared).Cast<MethodBase>()
            .Any(m => ReferencedMembers(m, unreadable).OfType<ConstructorInfo>().Any(c => Array.IndexOf(serviceConstructors, c) >= 0));
        Assert.IsTrue(appConstructs, "GameInitializer가 명령 서비스를 만드는 IL을 찾지 못했다");
    }

    // ── 로그 ─────────────────────────────────────────────

    [Test]
    public void InfoLogs_AreDevelopmentTraces_ThatReleaseBuildsDrop()
    {
        string[] conditions = typeof(GameLog).GetMethod(nameof(GameLog.Trace))
            .GetCustomAttributes<System.Diagnostics.ConditionalAttribute>().Select(c => c.ConditionString).OrderBy(c => c, StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(new[] { "DEVELOPMENT_BUILD", "UNITY_EDITOR" }, conditions, "에디터와 개발 빌드에만 있어야 한다");

        var violations = new List<string>();
        var unreadable = new List<string>();
        bool sinkSeen = false;
        foreach (Assembly assembly in new[] { Core, Simulation, GameLayer, View, UI, App, FakeServer })
        {
            foreach (Type type in assembly.GetTypes())
            {
                IEnumerable<MethodBase> bodies = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
                foreach (MethodBase method in bodies)
                {
                    foreach (MemberInfo member in ReferencedMembers(method, unreadable))
                    {
                        if (!(member is MethodInfo called) || called.DeclaringType != typeof(UnityEngine.Debug)) continue;
                        if (called.Name != "Log" && called.Name != "LogFormat") continue;
                        if (type == typeof(UnityLogSink)) { sinkSeen = true; continue; }
                        violations.Add($"{type.FullName}.{method.Name}: Debug.{called.Name}");
                    }
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL의 참조를 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.IsEmpty(violations, "정보 로그는 GameLog.Trace로 남긴다(릴리스에서 빠진다):\n" + string.Join("\n", violations));
        Assert.IsTrue(sinkSeen, "이 검사가 실제로 IL을 읽는지: 로그 받는 쪽(UnityLogSink)은 Debug.Log를 부른다");
    }

    // ── 시험의 할당 측정 ─────────────────────────────────

    // 할당 0 시험은 Unity의 기록기(UnityEngine.TestTools.Constraints.Is.Not.AllocatingGCMemory, 프로파일러 "GC.Alloc")로 잰다.
    // 이 프로젝트의 Unity 런타임(6000.4, Mono)에서 GC.GetAllocatedBytesForCurrentThread는 101KB를 할당해도 0을 돌려줬다
    // (2026-11-29 사본 에디터에서 같은 할당을 두 방법으로 잼: 0 / 기록기 표본 1,011). 그것으로 잰 "할당 0" 시험은 언제나 통과해서
    // 아무것도 지키지 못한다(U4의 창 연출 Tick, 레드닷 판정 시험이 그랬다, docs/UI_DESIGN.md 10-10).
    [Test]
    public void AllocationTests_UseTheUnityRecorder_NotTheThreadCounter()
    {
        Assembly tests = typeof(ArchitectureTests).Assembly;
        MethodInfo threadCounter = typeof(GC).GetMethod(nameof(GC.GetAllocatedBytesForCurrentThread));
        var violations = new List<string>();
        var unreadable = new List<string>();
        bool recorderSeen = false;
        foreach (Type type in tests.GetTypes())
        {
            IEnumerable<MethodBase> bodies = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
            foreach (MethodBase method in bodies)
            {
                foreach (MemberInfo member in ReferencedMembers(method, unreadable))
                {
                    if (!(member is MethodInfo called)) continue;
                    if (called == threadCounter) violations.Add($"{type.FullName}.{method.Name}");
                    if (called.Name == "AllocatingGCMemory" && called.DeclaringType?.Namespace == "UnityEngine.TestTools.Constraints") recorderSeen = true;
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL의 참조를 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.IsEmpty(violations, "할당은 Is.Not.AllocatingGCMemory()로 잰다(GC.GetAllocatedBytesForCurrentThread는 이 런타임에서 늘 0):\n" + string.Join("\n", violations));
        Assert.IsTrue(recorderSeen, "이 검사가 실제로 IL을 읽는지: 전투의 할당 0 시험은 기록기를 쓴다");
    }

    // ── 설정의 원천 ──────────────────────────────────────

    // 고정 단계 길이와 한 프레임 상한은 정의(SimClock.StandardStepLength, SimulationLoop.StandardMaxFrameSeconds)다. 엔진 설정
    // Fixed Timestep은 아무도 읽지 않는다(게임은 물리·FixedUpdate를 쓰지 않는다). Maximum Allowed Timestep은 Unity가 Time.deltaTime을
    // 먼저 자르는 값이라, 조립 지점의 구성 검사만 "루프 상한 이상"인지 보려고 읽는다(엔진과 게임 값의 관계는 검사로 둔다).
    [Test]
    public void EngineTimeSettings_AreNotTheSourceOfGameValues()
    {
        var violations = new List<string>();
        var unreadable = new List<string>();
        bool relationSeen = false;
        foreach (Assembly assembly in new[] { Core, Simulation, GameLayer, View, UI, App, Tools, FakeServer })
        {
            foreach (Type type in assembly.GetTypes())
            {
                IEnumerable<MethodBase> bodies = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
                foreach (MethodBase method in bodies)
                {
                    foreach (MemberInfo member in ReferencedMembers(method, unreadable))
                    {
                        if (!(member is MethodInfo called) || called.DeclaringType != typeof(UnityEngine.Time)) continue;
                        if (called.Name == "get_fixedDeltaTime" || called.Name == "set_fixedDeltaTime")
                            violations.Add($"{type.FullName}.{method.Name}: Time.fixedDeltaTime");
                        else if (called.Name == "get_maximumDeltaTime" || called.Name == "set_maximumDeltaTime")
                        {
                            if (type == typeof(GameInitializer) && method.Name == nameof(GameInitializer.CollectReferenceErrors) && called.Name.StartsWith("get_"))
                                relationSeen = true;
                            else
                                violations.Add($"{type.FullName}.{method.Name}: Time.maximumDeltaTime");
                        }
                    }
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL의 참조를 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.IsEmpty(violations, "엔진 시간 설정을 게임 값의 원천으로 쓰지 않는다(정의는 SimClock·SimulationLoop의 상수):\n" + string.Join("\n", violations));
        Assert.IsTrue(relationSeen, "이 검사가 실제로 IL을 읽는지: 조립 지점의 구성 검사는 Maximum Allowed Timestep과 루프 상한의 관계를 본다");
    }

    // 서버 전용 표(서버 규칙: 처음 지급 보석, 무료 보석)는 같은 엑셀·같은 데이터 한 벌을 지나지만 클라이언트는 읽지 않는다. 그 값은 서버
    // 응답으로만 온다. 표 형식이 게임 데이터 층에 있는 것은 엑셀 변환(에디터 스크립트)이 FakeServer 어셈블리를 볼 수 없어서다(자동 참조 끔).
    // 그래서 컴파일러 대신 여기서 본다: 형식·필드·속성·인자·IL에서 서버 전용 표를 쓰는 곳은 앱(조립 지점), 가짜 서버,
    // 게임 층의 데이터 한 벌(GameDataAssets, GameTables, GameDataChecks, 그 표 자신)뿐이다.
    private static readonly Type[] ServerOnlyTypes = { typeof(ServerRuleData), typeof(ServerRuleDatabase) };

    [Test]
    public void ServerOnlyTables_AreReadOnlyByTheCompositionRootAndTheFakeServer()
    {
        var allowedInGame = new HashSet<Type> { typeof(GameDataAssets), typeof(GameTables), typeof(GameDataChecks), typeof(ServerRuleData), typeof(ServerRuleDatabase) };
        var violations = new List<string>();
        var unreadable = new List<string>();
        bool appSeen = false;
        foreach (Assembly assembly in new[] { Core, Simulation, GameLayer, View, UI, App, Tools, FakeServer })
        {
            foreach (Type type in assembly.GetTypes())
            {
                bool allowed = assembly == App || assembly == FakeServer || (assembly == GameLayer && allowedInGame.Contains(OutermostType(type)));
                foreach (string use in ServerOnlyUses(type, unreadable))
                {
                    if (type == typeof(GameInitializer)) appSeen = true;
                    if (!allowed) violations.Add($"{type.FullName}: {use}");
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL의 참조를 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.IsEmpty(violations, "서버 전용 표는 조립 지점과 가짜 서버만 쓴다(클라이언트는 서버 응답으로 받는다):\n" + string.Join("\n", violations));
        Assert.IsTrue(appSeen, "이 검사가 실제로 IL을 읽는지: 조립 지점은 서버 규칙을 가짜 서버에 넘긴다");
    }

    private static Type OutermostType(Type type)
    {
        while (type.DeclaringType != null) type = type.DeclaringType;
        return type;
    }

    private static IEnumerable<string> ServerOnlyUses(Type type, List<string> unreadable) => UsesOf(type, ServerOnlyTypes, unreadable);

    // 형식 하나가 targets(와 그 배열·제네릭)를 쓰는 곳: 필드·속성·반환형·인자의 형식과 IL이 참조하는 멤버.
    private static IEnumerable<string> UsesOf(Type type, Type[] targets, List<string> unreadable)
    {
        bool Is(Type t) => IsAnyOf(t, targets);

        foreach (FieldInfo field in type.GetFields(Declared))
            if (Is(field.FieldType)) yield return $"필드 {field.Name}";
        foreach (PropertyInfo property in type.GetProperties(Declared))
            if (Is(property.PropertyType)) yield return $"속성 {property.Name}";

        IEnumerable<MethodBase> bodies = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
        foreach (MethodBase method in bodies)
        {
            if (method is MethodInfo info && Is(info.ReturnType)) yield return $"{method.Name} 반환형";
            foreach (ParameterInfo parameter in method.GetParameters())
                if (Is(parameter.ParameterType)) yield return $"{method.Name} 인자 {parameter.Name}";

            foreach (MemberInfo member in ReferencedMembers(method, unreadable))
            {
                bool uses = member is Type referenced ? Is(referenced)
                    : Is(member.DeclaringType)
                      || (member is FieldInfo f && Is(f.FieldType))
                      || (member is MethodInfo m && (Is(m.ReturnType) || m.GetParameters().Any(p => Is(p.ParameterType))));
                if (uses) yield return $"{method.Name}: {member.DeclaringType?.Name}.{member.Name}";
            }
        }
    }

    private static bool IsAnyOf(Type type, Type[] targets)
    {
        if (type == null || type.IsGenericParameter) return false;
        if (type.HasElementType) return IsAnyOf(type.GetElementType(), targets);
        if (targets.Contains(type)) return true;
        return type.IsGenericType && type.GetGenericArguments().Any(argument => IsAnyOf(argument, targets));
    }

    // 화면 글 표(docs/UI_DESIGN.md 10-11)는 같은 엑셀·같은 데이터 한 벌을 지나지만 게임 쪽 데이터(GameData)에 싣지 않는다. 읽는 곳은
    // 화면(UI: UIText), 조립 지점(앱), 게임 층의 데이터 한 벌(GameDataAssets, GameTables, GameDataChecks, 그 표 자신)뿐이다.
    // 시뮬레이션·게임 규칙·뷰·가짜 서버·개발자 도구는 글을 모른다(로그·검사 메시지는 진단이라 표를 지나지 않는다).
    private static readonly Type[] TextTableTypes = { typeof(TextData), typeof(TextDatabase) };

    [Test]
    public void TextTable_IsReadOnlyByTheScreenAndTheCompositionRoot()
    {
        var allowedInGame = new HashSet<Type> { typeof(GameDataAssets), typeof(GameTables), typeof(GameDataChecks), typeof(TextData), typeof(TextDatabase) };
        var violations = new List<string>();
        var unreadable = new List<string>();
        bool screenSeen = false, appSeen = false;
        foreach (Assembly assembly in new[] { Core, Simulation, GameLayer, View, UI, App, Tools, FakeServer })
        {
            foreach (Type type in assembly.GetTypes())
            {
                bool allowed = assembly == UI || assembly == App || (assembly == GameLayer && allowedInGame.Contains(OutermostType(type)));
                foreach (string use in UsesOf(type, TextTableTypes, unreadable))
                {
                    if (OutermostType(type) == typeof(UIText)) screenSeen = true;
                    if (OutermostType(type) == typeof(GameInitializer)) appSeen = true;
                    if (!allowed) violations.Add($"{type.FullName}: {use}");
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL의 참조를 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.IsEmpty(violations, "화면 글 표는 화면(UI)과 조립 지점만 읽는다(게임·시뮬레이션은 글을 모른다):\n" + string.Join("\n", violations));
        Assert.IsTrue(screenSeen && appSeen, "이 검사가 실제로 IL을 읽는지: UIText는 표에서 글을 만들고, 조립 지점은 표를 화면에 넘긴다");
    }

    // 화면 글은 화면 글 표에만 있다(docs/UI_DESIGN.md 10-11). 화면(UI)과 뷰(View) 어셈블리의 한글 문자열 상수는 진단(로그, 구성 검사
    // 메시지, 예외)에만 쓴다: 한글 문자열을 가진 메서드는 진단 출구(Debug.Log*, GameLog, 오류 목록 List<string>.Add, 예외 생성)를 부른다.
    // 한계: 한 메서드가 화면 글과 진단을 같이 만들면 화면 글을 잡지 못한다(그런 메서드는 리뷰로 본다). 속성(Tooltip 등)은 IL이 아니라 보지 않는다.
    [Test]
    public void ScreenAssemblies_UseHangulLiteralsOnlyForDiagnostics()
    {
        var violations = new List<string>();
        var unreadable = new List<string>();
        int diagnostics = 0;
        foreach (Assembly assembly in new[] { UI, View })
        {
            foreach (Type type in assembly.GetTypes())
            {
                IEnumerable<MethodBase> bodies = type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared));
                foreach (MethodBase method in bodies)
                {
                    List<string> hangul = ReferencedStrings(method, unreadable).Where(ContainsHangul).ToList();
                    if (hangul.Count == 0) continue;

                    if (ReferencedMembers(method, unreadable).Any(IsDiagnosticSink)) diagnostics++;
                    else violations.Add($"{type.FullName}.{method.Name}: \"{hangul[0]}\"");
                }
            }
        }

        CollectionAssert.IsEmpty(unreadable, "IL을 읽지 못했다:\n" + string.Join("\n", unreadable));
        CollectionAssert.IsEmpty(violations, "화면 글은 화면 글 표(엑셀 TextDatabase)에 두고 TextKeys로 부른다:\n" + string.Join("\n", violations));
        Assert.Greater(diagnostics, 10, "이 검사가 실제로 IL의 문자열을 읽는지: UI의 구성 검사·로그는 한글이다");
    }

    private static bool ContainsHangul(string text)
    {
        foreach (char c in text)
        {
            if (c >= '가' && c <= '힣') return true;
        }
        return false;
    }

    private static bool IsDiagnosticSink(MemberInfo member)
    {
        if (!(member is MethodBase method) || method.DeclaringType == null) return false;
        if (method.DeclaringType == typeof(UnityEngine.Debug) || method.DeclaringType == typeof(GameLog)) return true;
        if (method is ConstructorInfo && typeof(Exception).IsAssignableFrom(method.DeclaringType)) return true;
        return method.DeclaringType == typeof(List<string>) && method.Name == nameof(List<string>.Add);
    }

    // 메서드 본문의 문자열 상수(ldstr의 피연산자).
    private static List<string> ReferencedStrings(MethodBase method, List<string> unreadable)
    {
        var strings = new List<string>();
        byte[] il = method.GetMethodBody()?.GetILAsByteArray();
        if (il == null) return strings;

        int position = 0;
        while (position < il.Length)
        {
            bool twoBytes = il[position] == 0xFE;
            short value = twoBytes ? unchecked((short)(0xFE00 | il[position + 1])) : il[position];
            position += twoBytes ? 2 : 1;
            if (!OpCodesByValue.TryGetValue(value, out OpCode op))
            {
                unreadable.Add($"{method.DeclaringType?.FullName}.{method.Name}: 모르는 연산 코드 0x{value:X4}");
                return strings;
            }

            if (op.OperandType == OperandType.InlineString)
            {
                try
                {
                    strings.Add(method.Module.ResolveString(BitConverter.ToInt32(il, position)));
                }
                catch (Exception e)
                {
                    unreadable.Add($"{method.DeclaringType?.FullName}.{method.Name}: {e.GetType().Name} {e.Message}");
                }
            }

            position += OperandSize(op.OperandType, il, position);
        }
        return strings;
    }

    private static Type FindGameLayerOnly(Type type)
    {
        if (type == null) return null;
        if (type.HasElementType) return FindGameLayerOnly(type.GetElementType());
        if (Array.IndexOf(GameLayerOnly, type) >= 0) return type;
        if (type.IsGenericType)
        {
            foreach (Type argument in type.GetGenericArguments())
            {
                Type found = FindGameLayerOnly(argument);
                if (found != null) return found;
            }
        }
        return null;
    }

    // 게임 층에서 바깥에 보이지 않는 멤버면 "형식.이름"(속성은 접근자의 get_/set_을 뗀다), 아니면 null. 형식은 제네릭 인자까지 본다.
    private static string GameLayerInternalName(MemberInfo member)
    {
        switch (member)
        {
            case Type type:
                return FindHiddenGameLayerType(type)?.Name;
            case MethodBase method:
            {
                if (method.DeclaringType == null) return null;
                Type hiddenOwner = FindHiddenGameLayerType(method.DeclaringType);
                if (hiddenOwner != null) return hiddenOwner.Name;
                if (method.DeclaringType.Assembly != GameLayer || method.IsPublic) return null;
                string name = method.IsSpecialName && (method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name.StartsWith("set_", StringComparison.Ordinal))
                    ? method.Name.Substring(4) : method.Name;
                return $"{method.DeclaringType.Name}.{name}";
            }
            case FieldInfo field:
            {
                if (field.DeclaringType == null) return null;
                Type hiddenOwner = FindHiddenGameLayerType(field.DeclaringType);
                if (hiddenOwner != null) return hiddenOwner.Name;
                return field.DeclaringType.Assembly == GameLayer && !field.IsPublic ? $"{field.DeclaringType.Name}.{field.Name}" : null;
            }
            default:
                return null;
        }
    }

    private static Type FindHiddenGameLayerType(Type type)
    {
        if (type == null || type.IsGenericParameter) return null;
        if (type.HasElementType) return FindHiddenGameLayerType(type.GetElementType());
        if (type.Assembly == GameLayer && !type.IsVisible) return type;
        if (type.IsGenericType)
        {
            foreach (Type argument in type.GetGenericArguments())
            {
                Type found = FindHiddenGameLayerType(argument);
                if (found != null) return found;
            }
        }
        return null;
    }

    // 한 바이트·두 바이트(0xFE 접두) 연산 코드표.
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null))
        .GroupBy(op => op.Value)
        .ToDictionary(g => g.Key, g => g.First());

    // 메서드 본문이 참조하는 형식·메서드·필드(call, callvirt, newobj, ldfld, ldtoken, box …의 피연산자).
    private static List<MemberInfo> ReferencedMembers(MethodBase method, List<string> unreadable)
    {
        var members = new List<MemberInfo>();
        byte[] il = method.GetMethodBody()?.GetILAsByteArray();
        if (il == null) return members;

        Type[] typeArguments = method.DeclaringType != null && method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
        Type[] methodArguments = method is MethodInfo info && info.IsGenericMethod ? info.GetGenericArguments() : null;

        int position = 0;
        while (position < il.Length)
        {
            bool twoBytes = il[position] == 0xFE;
            short value = twoBytes ? unchecked((short)(0xFE00 | il[position + 1])) : il[position];
            position += twoBytes ? 2 : 1;
            if (!OpCodesByValue.TryGetValue(value, out OpCode op))
            {
                unreadable.Add($"{method.DeclaringType?.FullName}.{method.Name}: 모르는 연산 코드 0x{value:X4}");
                return members;
            }

            if (op.OperandType == OperandType.InlineMethod || op.OperandType == OperandType.InlineField ||
                op.OperandType == OperandType.InlineType || op.OperandType == OperandType.InlineTok)
            {
                int token = BitConverter.ToInt32(il, position);
                try
                {
                    members.Add(method.Module.ResolveMember(token, typeArguments, methodArguments));
                }
                catch (Exception e)
                {
                    unreadable.Add($"{method.DeclaringType?.FullName}.{method.Name}: {e.GetType().Name} {e.Message}");
                }
            }

            position += OperandSize(op.OperandType, il, position);
        }
        return members;
    }

    private static int OperandSize(OperandType type, byte[] il, int position)
    {
        switch (type)
        {
            case OperandType.InlineNone: return 0;
            case OperandType.ShortInlineBrTarget:
            case OperandType.ShortInlineI:
            case OperandType.ShortInlineVar: return 1;
            case OperandType.InlineVar: return 2;
            case OperandType.InlineI8:
            case OperandType.InlineR: return 8;
            case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, position);
            default: return 4; // 분기, 필드, 정수, 메서드, 서명, 문자열, 토큰, 형식, ShortInlineR
        }
    }
}
