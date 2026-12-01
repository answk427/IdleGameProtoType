# IdleGameProtoType

Unity 2D 방치형(idle) 액션 게임 프로토타입. Unity 6000.4.9f1.
**목표 플랫폼은 Android.** 플랫폼 동작과 최종 확인은 Android 빌드(+ adb)로 한다. WebGL은 포트폴리오 데모용일 뿐 정식 검증 과정이 아니며, WebGL 빌드/확인은 사용자가 명확히 요청할 때만 한다.
**포트폴리오용 프로젝트** — 면접관에게 보여줄 코드이므로 문서는 솔직하게, 코드 품질에 신경 쓰고, 알려진 한계(저장 시스템 미완성 등)는 숨기지 말고 드러낼 것.
**세이브 원칙: 진행도를 유실하지 않는다** — 로드 실패, 형식 변경, 저장 실패는 기존 세이브를 보존하는 쪽으로 처리할 것(아직 못 지키는 부분은 `docs/TODO.md`의 "저장"). **서버가 필수인 게임이라 세이브는 서버(지금은 기기 안의 가짜 서버)에만 있다**(2026-11-30, `docs/SERVER_DESIGN.md` 8-20).

**이 파일에는 규칙과 길잡이만 둔다**(매 세션에 통째로 읽힌다. Claude Code가 40k자부터 경고하므로 그 아래로 유지한다).
- 지금 코드가 어떻게 돌아가는지(구조, 이유, 과거 사례): [docs/CODEBASE.md](docs/CODEBASE.md). 아래 각 절과 같은 이름의 절이 있다(→ CODEBASE).
- 에디터·검증 사본·adb 절차: [docs/EDITOR_WORKFLOW.md](docs/EDITOR_WORKFLOW.md).
- 결정 기록: `docs/COMBAT_ARCHITECTURE.md`, `docs/UI_DESIGN.md`, `docs/SERVER_DESIGN.md`, `docs/DEV_TOOLS.md`, `docs/CONFIG_DESIGN.md`(상수·설정의 자리). 다음 작업과 알려진 한계: `docs/TODO.md`.
- 구조를 바꾸면 이 파일의 규칙과 CODEBASE를 같이 고친다. 설명이 길어지면 CODEBASE에 쓰고 여기에는 한 줄만.

## 핵심 게임 루프

`GameInitializer.Start()`(데이터 한 벌(`GameDataAssets` → `GameData` + `Presentation` + 화면 글) → 창 시스템 준비 → 서버·명령 서비스 → 서버에서 계정 받기(`LoadAccount`: 서버 소유 상태 + 세이브) → `Game.TryCreate`(진행도 + 서버 소유 상태 + 전투 + 흐름) → 세이브 저장소 → 뷰·UI가 게임을 구독 → `GameRunner`가 프레임마다 진행. 서버에 닿지 못하거나 진행도를 지키려고 멈추면 시작 오류 창, 다시 시도면 계정 받기부터) → `game.Begin()`. 흐름은 `EncounterDirector`가 갖는다: 인카운터 반복 → `encountersToComplete`번 깨면 보스 도전 가능 → 도전 → 보스 처치 → 전환(가운데에서 다음 스테이지 입장). 스테이지를 처음부터 시작하는 길은 `EncounterDirector.RestartAt(스테이지)`(전환) 하나다: 아군 전멸·보스 제한 시간 초과 = 같은 스테이지, 클리어 = 다음(마지막이면 그 스테이지), 개발자 도구의 이동과 진행도 교체(`Game.LoadSnapshot`)도 이 길. 플레이어는 자동 전투만 하며 조작 입력은 없음 — 스탯 업그레이드와 스킬 장착, 보스 도전만 플레이어가 직접 함.

## 게임 계층 (→ CODEBASE, `docs/COMBAT_ARCHITECTURE.md` 12·13절)

- **`Game`(순수 C#, `Assets/Scripts/Game/`)이 게임 한 판이다**: 진행도(`GameSession`) + 전투(`CombatWorld`, `EncounterDirector`, `SimulationLoop`, `EnemyRoster`) + 둘을 잇는 규칙(처치 보상, 플레이어 전투 `PlayerCombat`, 저장 계기 `SaveRequested`, 진행도 교체 `LoadSnapshot`, 멈춤 `Suspended`). 저장 I/O는 하지 않는다. **만드는 길은 `Game.TryCreate(GameData, 세이브, 서버 상태, GameOptions)` 하나**(서버 상태 = 서버에서 받은 것, 서버 없는 실행·시험은 처음 값이나 null). 게임과 씬 없는 실행(`HeadlessGame`, 테스트)이 같은 객체를 쓴다.
- **전투원의 주인은 시뮬레이션이다**(D44): 적은 `EnemyRoster`, 플레이어는 `PlayerCombat`이 만든다. 뷰(`BattleView`)는 월드의 `Joined`/`Left`에 그림을 붙이고 뗄 뿐, 전투원을 만들거나 월드를 바꾸지 않는다.
- **데이터 한 벌**(D46): `Assets/Data/GameDataAssets.asset` → `GameDataAssets.Prepare` → `GameData`(데이터 행 + 시뮬레이션 입력) + `Presentation`(그림 자산) + 화면 글(`TextDatabase` → UI의 `UIText`, 게임 쪽은 글을 모른다). **정적 조회와 `Instance` 싱글턴은 없다**: 필요한 쪽에는 조립 지점(`GameInitializer`)이 넘긴다. 시뮬레이션·진행도는 그림 자산을 쥐지 않는다(D47).
- **시뮬레이션 입력은 `GameData` 한 곳에서 값으로 만든다**(D37: `SkillSpec`, `StageSpec`, `ActionTiming`/`ActionTimingSet`, `CombatantSpec`, `FlowTimings`. 능력치·보상 공식도 여기). 시뮬레이션은 데이터 행과 에셋을 모른다. **시뮬레이션이 쓰는 데이터 필드를 더하면 사양과 `GameData`도 같이 고친다.** 튜닝 덮어쓰기가 데이터를 바꾸면 `Game.RecomputeFromData`.
- **바깥(뷰, UI, 앱, 개발자 도구)은 읽기 전용 접점만 본다**(D52): `Game.World`(`IReadOnlyCombatWorld`), `Game.Flow`(`IEncounterFlow`), `IReadOnlyCombatant`, `Game.RenderAlpha`. 구체 전투 객체는 `Game` 안에만 있다(테스트만 `InternalsVisibleTo`).
- **진행도(`Game.Session`)도 바깥에는 읽기 전용 상태와 검사된 명령뿐이다**(C2): 명령은 `GameSession` 한 곳(`TryUpgrade`, `TryLevelUp`, `LearnSkill`, `EquipSkill`, `UnequipSkill`, 결과를 돌려준다). 검사 없는 쓰기(`Apply`, `ToSaveData`, `GrantReward`, `AddExp` …)와 `GoldWallet`·`IUpgradeStat`은 `internal`이라 UI·뷰·앱에서 컴파일되지 않는다. 통째로 바꾸는 바깥 길은 `Game.LoadSnapshot`, 저장할 사본은 `Game.CreateSaveData`. **진행도를 바꾸는 새 기능은 `GameSession`에 결과를 돌려주는 명령으로 만든다**(공개 void 쓰기를 만들면 구조 테스트가 실패한다).
- 엔진 없는 코드의 로그는 `GameLog`(앱의 `UnityLogSink`가 `Debug.Log*`로 넘긴다). **정보 로그는 어느 층이든 `GameLog.Trace`**(에디터·개발 빌드에만, 릴리스에서는 호출째 빠짐). `Debug.Log` 직접 호출은 `UnityLogSink` 말고는 구조 테스트가 막는다. 경고·에러는 릴리스에도 남긴다.
- **어셈블리는 한 방향이다**(13절): `Core ← Simulation ← Game ← View ← UI ← App`, 가짜 서버 `FakeServer`는 Game까지만 참조하고 App·DevTools만 그것을 참조한다(SERVER_DESIGN 8-10). 폴더 = 어셈블리(`Assets/Scripts/<이름>/`, `IdleGameProtoType.<이름>`). Core·Simulation은 `UnityEngine`을 쓰면 컴파일되지 않는다(`noEngineReferences`). Game은 화면(뷰·UI·앱)을 모른다. **새 파일은 주인 층의 폴더에 둔다.** `ArchitectureTests`가 방향, 엔진 참조, 공개 면, 친구 접근을 본다. 에디터 스크립트(`Assets/Editor/`)는 어셈블리 정의 없이 여섯을 자동 참조한다(그래서 테스트 어셈블리가 참조할 수 없다: 테스트는 리플렉션으로 부른다, 예 `DataCellTests`).
- **바깥 코드는 처리 밖에서만 돈다**(D48): 전투 사건은 ⑥, 흐름의 상태·사건은 ①이 끝난 뒤.
- 앱(`Assets/Scripts/App/`) = `GameInitializer`(조립), `GameRunner`(프레임 진행, 저장 실행), 저장소. UI는 `UIRoot.BindGame(game, presentation, serverCommands)`로 `Game`, `Presentation`, 서버 명령(`IServerCommands`)만 본다(뷰 객체가 아니라).

## 데이터 아키텍처 (Excel → JSON → ScriptableObject, → CODEBASE)

```
Excel(DataTables/GameData.xlsx) → ExcelToJsonConverter(Editor, 메뉴 Tools/Excel to JSON Converter)
            → JSON(DataTables/Json/<시트 이름>.json, 게임은 읽지 않는 중간 결과 = git 비교용)
            → 리플렉션으로 IDataSyncer 구현체 전부 탐색해서 실행
            → *DatabaseSyncer.cs → ScriptableObject(.asset)로 동기화 (게임이 읽는 것은 .asset뿐)
```

- **원본은 `DataTables/GameData.xlsx`**(데이터 시트 12개 + `설명` 시트, 시트 이름 = JSON 이름 = 데이터베이스 에셋 이름). **밸런스 값은 모두 엑셀에 있다**(A6: 업그레이드 `PlayerUpgradeDatabase`, 성장 배율·흐름 시간·공격 간격 하한 `BalanceDatabase`의 설정 행 하나, 서버의 경제 규칙 `ServerRuleDatabase`의 설정 행 하나). 엑셀 밖 설정 에셋이나 코드 상수로 밸런스 값을 새로 두지 않는다(검사·튜닝 밖이 된다). 설정 행 표는 `SettingsTable<행>`(행 하나, id `SettingsRow.Id`). **데이터를 고칠 때는 엑셀을 고치고 변환한다.** `.asset`의 데이터 값을 직접 고치면 다음 변환에서 엑셀 값으로 덮어써진다. 엑셀을 Claude가 고치는 PC별 방법(Excel COM 등)은 Claude 메모리에 있다.
- 데이터 클래스(`IData`, `Assets/Scripts/Game/Data/`)는 `[SerializeField] private` 필드 + PascalCase 프로퍼티 + `[JsonProperty("camelCase")]`. **엑셀 열 이름 = C# 필드 이름.** 표 SO는 공통 기반 `GameDataTable<항목, 행>`(행을 바꾸는 길은 `ReplaceRows`, 새 표도 이 기반, `DataSetTests`가 본다).
- **변환기는 검사를 모두 통과해야만 JSON과 `.asset`을 바꾼다**: 없는 열, 같은 열 두 번, 직렬화 필드에 해당하는 열이 없음, 형식 오류(정수 칸의 소수, 숫자 칸의 글자, enum 칸은 정의된 이름 하나만), 같은 키 → 거부. 빈 칸은 기본값. 새 데이터 타입은 데이터 클래스와 `IDataSyncer` 구현 하나로 더한다(변환기는 고치지 않는다).
- Syncer의 자동 연결(자리는 `DatabaseSyncUtility`의 상수): 몬스터 프리팹 `Assets/Prefabs/Monsters/<monsterName>.prefab`, 캐릭터 프리팹 `Assets/Prefabs/Player/<characterName>.prefab`, 배경 `Assets/<bgTexturePath>.png`, 행동 시간표 `Assets/Data/Combat/Timelines/<이름>.asset`. **찾지 못하면 기존 연결을 유지한다**(경고). 엑셀에 없는 값(`groundOffset`, 시간표, 스킬 아이콘·VFX·SFX)은 보존한다. 쓰는 표는 데이터 한 벌에 연결된 것이고(`GameDataRegistry`, 프로젝트에 `GameDataAssets`는 하나뿐), 저장은 그 표만(`SaveAssetIfDirty`, `SaveAssets`를 쓰지 않는다).
- **`Assets/Resources`는 쓰지 않는다**(A7): 그림·프리팹은 일반 폴더(`Assets/Prefabs/`, `Assets/Textures/`)에 두어 데이터가 참조하는 것만 빌드에 들어가게 한다.
- 장비·뽑기 상품 표(`EquipmentData`, `GachaData`, SERVER_DESIGN 8-3): 무엇을 몇 개 가졌는지는 서버 소유 상태라 표에 없다. **뽑기 확률은 `GachaOdds` 한 곳**(서버의 뽑기와 화면의 확률 표시가 같은 함수, 정수 굴림).
- 콘텐츠 해금 표: **모든 콘텐츠(`GameContent`)에 행이 있어야 한다**(없으면 잠기고 에러). 콘텐츠를 더하면 엑셀에 행도 더한다. **enum 번호는 `.asset`에 정수로 저장되므로 바꾸지 않는다.**
- 데이터 한 벌은 에디터가 열릴 때(에러)와 빌드 직전(실패) 검사한다(`GameDataValidator`: 구성 → 데이터 규칙 `GameDataChecks`(게임 층, 테스트도 같은 것을 쓴다) → 에셋 짝).
- **값을 바꿔 보기는 튜닝 덮어쓰기로**(메뉴 `IdleGame/Data/Tuning Overrides`, 에디터 플레이에서만 사본에 적용, 엑셀·`.asset`은 그대로, 빌드에 없음). 정한 값은 엑셀로 옮긴다. **Claude가 검증하려고 값을 바꿀 때도 엑셀이 아니라 이것을 쓰고, 끝나면 지운다.**

### ⚠️ 직렬화 함정 (실제로 한 번 게임을 망가뜨렸던 이슈, → CODEBASE)

Unity ScriptableObject(`.asset`)는 **C# 필드 이름을 YAML 키로** 직렬화한다(`[JsonProperty]`는 엑셀 변환용 Newtonsoft만 본다). `[SerializeField] private` 필드 이름을 바꾸면 기존 값이 **에러 없이 기본값(0/null)으로 리셋된다**(한 번 "캐릭터가 안 달리고 진행이 안 되는" 버그가 났다). **필드 이름을 바꿀 일이 있으면** `[FormerlySerializedAs("옛이름")]`을 붙이거나, 엑셀 열 이름을 같이 바꾸고 재동기화하거나, `.asset` YAML을 같이 패치해서 코드와 데이터를 같이 맞출 것. 코드만 고치고 끝내면 안 됨. 세이브(`JsonUtility`)도 같은 종류다(아래 "저장 시스템" ⚠️).

## 전투원 모델 (→ CODEBASE, `docs/COMBAT_ARCHITECTURE.md` 8절)

- **플레이어, 일반 몬스터, 보스는 모두 `Combatant`(순수 C#) 하나이고 차이는 데이터다**(공격 간격 > 0이면 기본 공격, `skillId`, `movePolicy`). 보스인지는 스폰할 때의 역할이다(`CombatantArchetype.IsBoss`).
- **뷰(`CombatantHost` ← `PlayerController`, `Monster`)는 그리기만 한다.** 전투원과 능력치·처치 보상은 게임 쪽(`GameData`)이 만든다. **능력치 계산을 뷰(MonoBehaviour)에 넣지 않는다**(씬 없이 같은 전투를 만들 수 없게 된다).
- **로직은 연출을 모른다: 사건(`CombatEvent`)으로만 잇는다**(5-A). 월드 버퍼에 쌓고 루프가 고정 단계 끝(⑥)에 배달한다. 받는 쪽은 전투원 뷰(`CombatantViews`), `CombatEffectManager`, `Game`. 배달은 처리 밖이라 받는 쪽이 월드를 바꿔도 된다.
- 거리는 표면 거리 하나(`CombatWorld.Gap`), 대상은 반대 팀의 살아 있는 가장 가까운 전투원(앞뒤 무관). **판정 몸의 반너비는 데이터**(`halfWidth`, 프리팹이 아니다).
- 상태는 단계 값 하나(`CombatantPhase`), 상태 객체·`StateMachine`은 없다. HP·데미지는 `GameNumber`.
- **전투 진행 중 할당 0**(R6, `CombatAllocationTests`).
- 잘못된 값은 데이터 검사가 먼저 막고, `Combatant.Sanitize`는 그래도 들어온 값을 대체하고 알린다(규칙은 데이터 검사와 같게).

## 흐름 (→ CODEBASE, `docs/COMBAT_ARCHITECTURE.md` 10절)

- **`EncounterDirector`(순수 C#, 고정 단계 ①)가 인카운터·보스·스테이지 흐름 전체를 갖는다.** 상태는 단계 값 하나(`FlowPhase`), 대기는 끝나는 단계 번호로 저장.
- **명령은 검사·결과는 즉시, 실행은 다음 ①**(D23): `RequestBossChallenge()`, `RestartAt(스테이지)`. 보스 버튼, 개발자 도구, `LoadSnapshot`이 모두 이것만 부른다.
- 바깥으로 내는 값과 사건은 처리 밖에서만 바뀐다(D48). 흐름 안의 판단은 반응형 값이 아니라 자기 필드를 읽는다.
- 스폰 규칙은 디렉터, 전투원은 `IEnemyRoster`. **흐름 시간은 데이터**(`BalanceDatabase`의 설정 행, 스테이지 `bossTimeLimit`)이고 **double**이다(float면 단계 수가 어긋난다). **보스전 제한 시간은 0보다 커야 한다**(보스전은 반드시 끝난다, 데이터 검사. 흐름은 0을 "제한 없음"으로 받지만 시험용). 흐름은 시작할 때 한 번 받는다(튜닝 덮어쓰기는 다음 플레이부터).

## 매니저/유틸리티 (→ CODEBASE)

- `PoolManager`: GameObject 풀(조립 지점이 넘긴다). 꺼낸 객체의 위치·회전·부모는 꺼낼 때의 인자가 정한다.
- `PlayAreaBounds`: 캐릭터가 서는 월드 Y(`GroundY`)의 단일 소스. 바닥 = 하단 UI(HUD의 `BottomUIRoot`)의 윗변(숫자를 따로 두지 않는다). Y는 그림만의 값이다(전투는 x만 쓴다).
- `CombatEffectManager`: 전투 사건 → 연출 부품(데미지 숫자, 타격, 보상 동전, 스킬 VFX) 연결, 씬 설정 값, 참조 검사만 한다. 새 연출은 부품으로 더한다(`View/Effects/`).

## 전투/스킬 (→ CODEBASE, `docs/COMBAT_ARCHITECTURE.md`, `docs/COMBAT_DESIGN.md`)

- **전투 규칙을 애니메이션이 정하지 않는다.** 행동 길이는 데이터(기본 공격 = 공격 간격, 스킬 = `SkillData.castTime`, 사망 = 사망 클립 길이), 타격 시점(비율)은 행동 시간표(`ActionTimeline`). 전투 로직은 애니메이션 이벤트와 애니메이터 전이를 읽지 않는다. 표식 이벤트는 `AE_OnHit` 하나(다른 `AE_` 이벤트는 굽기가 거부). **클립을 고치면 다시 굽는다**(`IdleGame/Combat/Bake Action Timelines`. 안 구우면 에디터 에러, 빌드 실패). 애니메이터는 재생기다(`CharacterAnimationView`).
- **시계 하나, 절대 시각**(`SimClock`). **전투 코드는 `Time.deltaTime`을 쓰지 않는다.** 시간을 갖는 상태는 남은 시간이 아니라 절대 시각으로 저장하고, **시각은 한 번 계산해 저장하고 다시 계산하지 않는다**(여유값(epsilon)을 두지 않는다). 시간에 따라 바뀌는 결정 입력이 늘면 `ICombatActor.NextDecisionInputChange`에 더한다(반복문에 사례를 끼워 넣지 않는다).
- `CombatScheduler`가 단계 안의 사건을 시각 순서로 처리한다(같은 시각은 아군 → 적, 각 팀은 등록 순). 전투원당 단계 사건 상한 256(넘기기 시작할 때 에러, 끝나면 경고).
- **취소 없음**(7-13): 모든 행동은 끝까지 하고, 다음 행동은 지금 행동이 완료된 시각에 정한다(수동 요청 → 슬롯 순서 → 기본 공격). 끊는 것은 사망과 교전 종료뿐. **스킬 쿨다운은 스킬 id에 붙는다**(`SkillLoadout`, 저장하지 않음). UI는 스킬 id로 묻는다(`PlayerCombat.GetSkillCooldownRatio`).
- **고정 타임스텝 0.02초**: `SimulationLoop`가 국면 순서(① 흐름 → ② 전투 사건 → ③ 단계 전이와 이동 → ⑤ 보간 기록·시계 → ⑥ 사건 배달)로 돌리고, `GameRunner.Update`는 `game.Advance(Time.deltaTime)`와 `BattleView.Render(비율)`만 한다(`FixedUpdate` 없음). 전투원·배경에는 `Update`가 없다. **코루틴으로 흐름을 기다리지 않는다.** 화면 시간(`unscaledDeltaTime`)은 UI 애니메이션뿐. **위치를 읽거나 움직이는 전투 로직과 전투 시간은 고정 단계 안에서만 돈다**: UI 입력이 위치를 읽어야 하면 요청으로 남겨 다음 단계에 처리한다(스킬 슬롯 탭 = `PlayerCombat.RequestSkillSlot`). **단계 길이와 한 프레임 상한은 정의다**(`SimClock.StandardStepLength`, `SimulationLoop.StandardMaxFrameSeconds`). 엔진 설정 Fixed Timestep은 읽지 않고, Maximum Allowed Timestep은 "루프 상한 이상"인지 구성 검사만 읽는다(구조 테스트, CONFIG_DESIGN 8장).
- 위치의 주인은 `Combatant.X`(판정 몸 중심), 화면은 직전 두 단계 사이를 보간한다. **위치를 직접 정할 때는 `Combatant.Place`/`Spawn`**(보간 기준도 맞춘다). 공간은 월드 x + 카메라, 이동은 sweep 하나, 스폰 때 원점 재설정(D16). **이펙트 프리팹의 파티클은 로컬 시뮬레이션 공간**(데이터 검사가 잡는다). 스폰 위치는 데이터(`spawnDistance`, `monsterSpacing`, 화면 크기와 무관).
- 결정성: 같은 세이브면 프레임률·렉·애니메이터와 무관하게 처치·타격·입장 시각이 같다(`HeadlessGameTests`). 이것을 깨는 변경은 하지 않는다.
- 스킬 효과 타입을 더하려면 `ISkillBehavior` 구현체 추가 + `Skill.CreateBehavior()`의 switch에 분기.
- 데미지/힐 글자 색(팀 기준): 아군(플레이어)이 받는 데미지 빨강, 적이 받는 데미지 흰색, 힐 "+N" 초록.

## 엔지니어링 스타일 (이 프로젝트에서 합의된 방향)

- 주먹구구식 장치(전이 트릭, 플래그 덧대기)보다 구조로 푼다. 예: 공격이 끝났는지를 애니메이션이 알려 주던 축 자체를 바꿔, 행동 길이를 데이터가 정하고 애니메이션이 따라오게 했다(`docs/COMBAT_ARCHITECTURE.md` 4절, 7-13).
- **지금 밸런스 수치는 기준이 아니다.** 구조가 단단하고, 밸런스를 데이터만 고쳐서 바꿀 수 있는지가 기준이다. 검증은 지금 값에서 통과하는지가 아니라 불변식과 극단값으로 한다.
- 새 기능을 freestanding `MonoBehaviour`로 만들기보다 기존 패턴에 맞춰 들어가는 설계를 선호한다(`StageAnnouncement`가 그 사례). 새 창은 `UIWindow` + Presenter.

## UI 구조 (→ CODEBASE, 설계는 `docs/UI_DESIGN.md`가 기준)

- **창(탭 내용, 팝업, 치명 오류)은 전부 `WindowManager`(`Assets/Scripts/UI/Core/`)가 열고 닫는다.** 씬에 배치된 것은 HUD 위젯(View + Presenter, `UIRoot.BindHudWidgets`가 만든다)뿐이다. **위젯이 스스로 숨거나 게임 쪽을 직접 부르지 않는다**(값을 보이는 위젯은 Presenter가 켜기 전에는 `Awake`에서 숨는다). **새 창은 전부 이 구조로 만든다**(예외: 개발자 도구 화면은 에셋 없이 코드로 만든 uGUI). 창 추가 순서: ① `UIWindow<TArgs>` View(구조는 클래스의 `[Window(프리셋, 축 = 값)]`으로 코드에. 없으면 창 목록 검사가 막는다) + `TArgs : IWindowArgs<그 창>` ② View 인터페이스 + 순수 C# Presenter(구독은 `CompositeDisposable`) ③ 프리팹(Canvas 넣지 않음)을 `Assets/Data/UI/WindowRegistry.asset`에 등록 ④ `UIRoot`에 `Bind`(세션이 필요 없는 창은 `Prepare` 쪽).
- `UIRoot` 준비는 두 단계: `Prepare(화면 설정, 화면 글)`(창 시스템과 HUD의 고정 글, 항상), `BindGame(game, presentation, serverCommands)`(시작에 성공했을 때만. 실패하면 대신 `ShowSaveError`: 고른 복구가 창의 결과, 통하면 그 뒤에 `BindGame`). 뒤로가기는 `BackNavigator` 하나.
- **창은 `Update`를 쓰지 않는다**(숨겨도 돈다). 매 프레임 값은 Presenter의 `Tick()`이고, Tick 예외는 창마다·프레임 할 일마다 격리된다(C4).
- **창 전환 연출은 그림만 바꾼다**(UI_DESIGN 10-9): 열기·닫기·결과·스택·입력은 즉시, 그림만 보임 진행을 따라 `WindowManager.Tick`이 화면 시간으로 움직인다. 모양은 프리팹 루트의 선택 컴포넌트 `WindowTransition`(없으면 즉시). 탭(Exclusive) 창에는 두지 않는다(창 목록 검사).
- **긴 목록은 재사용 스크롤 `RecyclingList`**(ScrollRect와 같은 오브젝트, 고정 높이 세로, 계산은 순수 C# `ListLayout`, UI_DESIGN 10-10): 셀은 화면에 걸리는 만큼만 만든다. 줄 위치의 주인은 그것 하나라 Content에 레이아웃 그룹·크기 맞춤을 두지 않는다(창 목록 검사). 셀은 상태를 갖지 않고 bind가 그 줄의 값을 전부 쓴다(줄의 값은 창이 든다, 바뀐 줄은 `Rebind`). 갱신 신호는 `ScrollRect.onValueChanged` 하나.
- **View는 직렬화 참조를 null 검사하지 않는다**(UI_DESIGN 10-12): 화면 프리팹(창, HUD, 셀)의 참조 칸은 `UIReferenceCheck`가 본다(창 목록 검사와 `UIRoot`의 참조 검사: 빌드 전, 시작할 때, 시험). 비워도 되는 칸에만 `[OptionalReference]`. 프리팹의 자식을 이름으로 찾지 않는다(`transform.Find`는 검사가 볼 수 없는 연결이다).
- `InputBlocker`는 참조 카운트 입력 차단. **코루틴 지역변수로 `using`하지 말 것**(끊기면 안 풀림, `FadeController` 참고). **게임 시간으로 풀리는 차단(전환 페이드)은 게임이 멈춘 동안(`Game.Suspended`) 쥐지 않는다**(멈추면 풀릴 때가 오지 않아 멈춘 이유를 묻는 System 창을 누를 수 없다. 페이드는 `UISortBand.Fade`: 게임 화면 위, System 창 밑). 스피너의 모양은 프리팹 `InputSpinner`(`UIRoot`가 참조).
- **화면 UI의 모든 버튼은 `UIButton`이다**(그냥 `Button`을 쓰지 않는다, 코드로 만드는 버튼도. `UIButtonTests`가 UI 프리팹과 씬을 훑는다). `Available = false`는 모양만 불가(클릭은 전달 → 실패 이유 토스트). 정말 눌리면 안 될 때만 `interactable`을 끈다.
- **화면 글은 화면 글 표 한 곳**(엑셀 `TextDatabase` 시트, 현지화 자리 UI_DESIGN 10-11. 패키지는 두 번째 언어 때): 코드는 키 상수 `TextKeys` + `UIText`(생성자로 받는다, `Get`/`Format`), 프리팹의 고정 글은 `TextLabel`(키), 데이터 행의 이름은 행의 id로 정한 키(`DataTextKeys`: `skill.<id>.name` 등, 데이터 시트에 이름 열이 없다). **UI·View 코드에 한글 화면 글을 적지 않는다**(구조 테스트, 로그·검사 메시지·예외 같은 진단은 예외). 글을 더하면 엑셀 행과 `TextKeys` 상수를 같이 더한다(1:1 구조 테스트). 숫자 표기(1.2K, 1,000)는 코드가 만들어 넣는다.
- **명령이 실패하면 Presenter가 결과의 이유로 문장을 만들어 토스트로 알린다**(성공은 알리지 않는다). 숫자 뒤 조사가 바뀌지 않게 "Lv.N부터"처럼 쓴다. 확인창은 `await dialogs.Confirm(...)`(Presenter는 `IDialogService`를 받는다. 떠 있는 것이 있으면 온 순서로 줄을 선다. 묻는 쪽이 먼저 사라질 수 있으면 취소 토큰을 넘겨 같이 거둔다). System 구분 창의 확인은 창 안의 단계다(확인창은 Popup이라 그 밑에 깔린다, UI_DESIGN 10-8).
- **탭 = Exclusive 창.** 열림 = 창이 연결됨 그리고 게임 쪽 해금(`GameSession.Unlocks`, 저장하지 않는 파생 상태). 탭 창을 여는 함수는 탭바 Presenter만 받는다(잠금 우회 불가). 레드닷 조건은 게임 쪽 파생 상태, 어느 버튼에 묶을지는 `UIRoot`.
- **창 내용의 자리는 창의 영역(`WindowOptions.Region`)이다**: 안전 영역(`Screen.safeArea`, 기본) 또는 HUD의 탭 내용 영역(탭). 프리팹 루트의 앵커는 그 영역 안의 배치다(탭 창은 꽉 채움). **하단 UI의 높이는 HUD 한 곳**(씬의 `BottomUIRoot`·`TabContent`)이 원천이고, 탭 창과 플레이 영역의 바닥(`PlayAreaBounds`)이 그것을 읽는다. 안전 영역은 HUD Canvas와 창 내용에 적용하고 딤·페이드·전체 화면 배경은 화면 전체를 덮는다.
- **화면 설정(시간 규칙·스타일)은 클라이언트 설정 에셋의 화면 칸**(`UISettings`: 스피너 지연, 더블탭 간격, 장비 등급 색). 조립 지점이 `UIRoot.Prepare`에 넘기고 입력 차단·창 관리자가 받으며, 창(View)은 `UIWindow.Settings`로 받는다(정적 조회 없음). 쓰는 곳에 숫자를 적지 않는다. 입력 차단 경고는 진단 값이라 `InputBlocker.WarningSeconds`(const). 더블탭 판정은 View가 갖고 계산은 `DoubleTapGesture`.
- **화면 비율 자리는 `ScreenSpace.TryNormalizedRect`**(화면 크기가 아니라 최상위 Canvas 기준. 편집 중에는 Screen이 게임 뷰와 다를 수 있다).
- **업그레이드 스탯을 더하려면** `UpgradeStatType` 값과 `IUpgradeStat` 구현(단계 = 세이브의 어느 칸)과 `PlayerStats` 등록만으로는 안 된다: 엑셀 `PlayerUpgradeDatabase`의 행(효과·비용·최대 단계, 없으면 데이터 검사가 막는다), 세이브 필드(형식 변경, 아래 "저장 시스템" ⚠️), `PlayerStats.ComputeCombatStats`(효과), 필요하면 `PlayerCombatStats` 필드, `CharacterTabPresenter.FormatStat`(표시), 캐릭터 탭 프리팹의 `upgrades` 목록까지 같이 고친다.

## 서버 (→ CODEBASE, `docs/SERVER_DESIGN.md` 8장)

- **서버 소유 상태(`Game.Server` = `ServerOwnedState`: 보석, 가진 장비, 무료 보석, 보유 효과)는 바깥에 읽기 전용이고 바꾸는 길은 서버 응답 하나다**(적용 함수 internal, 진행도와 같은 모양). 저장 계기가 아니고 `LoadSnapshot`도 건드리지 않는다. 서버 소유 데이터를 바꾸는 명령은 서버 소유 재화(보석)만 쓴다.
- **서버 명령은 `ServerCommandService`(`IServerCommands`, 세이브 올리기는 `ISaveUploads`) 한 곳**: 요청 ID(재시도 = 같은 ID), 시간 제한·자동 재시도, 리비전 순서 규칙, `TryRetry`/`Abandon`. 결과는 `ServerCall<T>` + `CommandResult<T>`(예외로 끊지 않는다). **서비스를 만드는 것은 조립 지점뿐, `IGameServer` 구현은 FakeServer뿐**(구조 테스트). 응답은 `GameRunner`가 게임을 진행하기 전에 `Tick`으로 처리한다(고정 단계 밖).
- **요청·응답은 봉투 + 명령별 내용이다**(SERVER_DESIGN 8-22): 봉투(`ServerRequest`, `ServerResponse`)에는 모든 명령이 같이 쓰는 것만 두고, 명령마다 다른 것은 그 명령의 내용 형식에 둔다. **서버 명령을 더하면 종류(`ServerRequestKind`)·내용 형식·`ServerApi`의 정의를 같이 더한다**(종류마다 정의 하나, `ServerProtocolTests`).
- **실제 시각은 `IClock`으로만**(Core, 앱은 `SystemClock`). 통신 시간은 단조 실제 시간(배속 무관). 서버 시각 추정(`ServerClock`)은 진행 중인 요청을 끝낸 응답으로만 맞추고, 서버는 응답을 보낼 때 시각을 찍는다(재전송도, 8-22). **서버의 경제 규칙(처음 지급, 무료 보석, 진행도 검사의 상한)은 엑셀의 서버 전용 표**(`ServerRuleDatabase`): 데이터 한 벌을 지나지만 `GameData`에 싣지 않고 조립 지점이 가짜 서버에만 넘긴다(앱·가짜 서버 말고는 쓰지 않는다, 구조 테스트). 통신 흉내(`FakeServerSettings` 에셋)와 클라이언트 통신 설정(클라이언트 설정 에셋의 통신 칸 `ServerCommandSettings`: 최대 대기 < 입력 차단 경고, 구성 검사)은 게임 값이 아니라 엑셀 밖이다.
- 가짜 서버 DB(`fake_server.json`: 서버 소유 상태, `fake_server_save.json`: 계정의 세이브와 최근 5개 기록)는 진짜 DB처럼 다룬다(원자적, 둘 중 하나라도 읽지 못하면 고장 상태로 멈춤: 모든 요청을 `Unavailable`로 거절하고 스스로 벗어나지 않는다, 리비전은 줄지 않음). 연결 상태는 서버에 마지막으로 닿은 결과(`Online`/`Offline`/`Unavailable`, SERVER_DESIGN 8-16). DB는 세이브 폴더(`SaveProfile`)에 있다. 서버 상태 캐시는 없다(시작할 때 항상 서버에서 받는다, 8-20).
- **진행도 이상치 검사**(SERVER_DESIGN 8-18): 가짜 서버가 세이브를 받기 전에 범위와 "번" 골드·경험치의 증가 상한을 본다(`ProgressLedger`(Game, 서버·시험이 같은 계산) + `ProgressCheck`(FakeServer)). 기준은 받은 것 가운데 가장 높았던 값이라 내려가지 않는다. 거절(`ProgressRejected`)이면 서버가 받지 않은 세이브를 계정 기록(`rejected`, 최근 5개)에 남기고, 클라이언트는 서버의 세이브로 `Game.LoadSnapshot`(결과 `SnapshotLoad`)하고 안내한다. **서버가 남기지 못하면 판정하지 않는다(`ServerError`).** 골드·경험치를 버는 새 길을 더하면 장부와 처치 보상의 상한도 같이 본다.
- **세이브 올리기는 기준 번호로 비교하고 맞을 때만 받는다**(SERVER_DESIGN 8-19): 요청에 이어진 서버 세이브의 번호, 지금 번호가 아니면 `SaveConflict`. 저장소는 자기 올리기면 이어 가고, 그 밖은 다른 기기가 진행한 것이라 서버의 진행도로 바꾸고(`LoadSnapshot`) 안내한다(8-20). 서버가 세이브를 말없이 덮는 길을 만들지 않는다.
- 보유 효과는 `PlayerStats.ComputeCombatStats`의 맨 끝에 더한다(0이면 비트 단위로 같다: 전투 기준선).
- **서버 명령의 UI 규칙은 `ServerCommandFlow` 한 곳**(UI, 순수 C#, Presenter마다 하나, 같이 버린다): 결과까지 입력 차단(필드로 쥔다) → 성공은 알리지 않음, 거절은 이유 토스트, 모름은 확인창(다시 시도 = 같은 ID, 취소 = 상태 조회 + 토스트). 명령마다 Presenter가 따로 짜지 않는다. 버튼 모양: 보석 부족은 모양만 불가 + 보내지 않고 토스트, 연결 끊김·서버 점검(`Unavailable`)은 모양만 불가 + 그대로 보냄(보내는 것이 곧 확인), 데이터 없음은 "-".

## 이벤트 버스 (→ CODEBASE)

전투 → 연출·보상은 월드의 사건(`CombatWorld.Events`), 흐름의 상태와 사건은 `EncounterDirector`의 반응형 값이다(옛 정적 버스 `GlobalCombatEvents`·`GlobalGameEvents`는 지웠다). 남은 정적 사건은 버튼 클릭 → 소리의 `UIButtonEvents` 하나다(플레이 시작 때 구독자를 비운다). **밖으로 내는 사건만 정적으로 두고, 정적으로 서비스를 찾는 길은 만들지 않는다.**

## 저장 시스템 (→ CODEBASE)

- **진행도의 단일 소유자는 `GameSession`**(`Assets/Scripts/Game/Progress/`): 스탯(`PlayerStats`), 골드, 저장된 스테이지 번호. 저장되지 않는 전투 상태(현재 HP, 쿨다운, 전투 단계)는 전투원이 갖는다. 파일 전체는 `PlayerSaveData { stats: PlayerStatsSaveData, gold, currentStageNumber, serverSaveNumber }`(`PlayerStats`가 쓰지 않는 골드·스테이지는 스탯 슬라이스에 넣지 않는다. `serverSaveNumber`는 진행도가 아니라 세이브 저장소가 찍는 서버 세이브 번호, SERVER_DESIGN 8-19).
- 저장 데이터 변환은 `GameSession.Apply` / `ToSaveData` 두 곳뿐(internal, 경계에서 복사한다). 실행 중 진행도 교체는 `Game.LoadSnapshot`. **진행도는 반응형이라, 진행도에서 읽은 값을 쓰는 새 코드는 상태를 구독할 것**(`.Value`를 복사해 두면 교체 뒤 옛 값이 남는다). 계산이 필요하면 파생 상태(`DerivedProperty<T>`)로 만든다.
- **세이브는 서버에만 있다**(SERVER_DESIGN 8-20). 기기에 세이브 파일을 쓰지 않는다. 시작할 때 조립 지점이 서버에서 계정을 받고(`ServerCommandService.LoadAccount`), 시작한 뒤의 저장은 `ServerSaveStorage : ISaveStorage`(`Save`/`Tick`/`Flush`)가 서버에 올린다: 저장 계기마다 바로, 간격(30초)마다 진행도가 바뀌었으면, 한 번에 하나(가장 최근 것), 서버가 가진 진행도와 같으면 보내지 않음. 조립 지점이 만들어 `GameRunner.Run`에 넘긴다(정적 스위치 없음). `PlayerStats`·`Game`은 저장소를 모른다: `Game`이 저장 계기(`SaveRequested`)를 정하고, 저장은 `GameRunner.SaveGame()` 한 곳. `OnApplicationQuit`/`OnApplicationPause(true)`는 지금 진행도를 넘기고 `Flush`(서버에 닿게 한다: `IGameServer.Flush`, 가짜 서버는 그 자리에서 처리).
- **세션 = 게임 씬 한 번**(SERVER_DESIGN 8-21). 세션을 다시 시작하는 길은 `GameInitializer.RestartSession`(씬 다시 읽기, 계정 받기부터) 하나다. 씬에 붙는 것은 `OnDestroy`에서 풀고, 씬을 넘어 남는 정적 상태를 만들지 않는다(개발자 도구는 씬을 읽을 때마다 붙는다). **실행 중 연결이 끊기면 멈추고 묻는다**: 저장소의 연결 상태(`ServerSaveStorage.Sync`/`SyncReported`)를 `SaveSyncGuard`가 받아 게임을 멈추고(`Game.Suspend`: 멈춤은 게임의 상태 `Game.Suspended`이고 전투 진행만 멈춘다. `GameRunner`는 프레임마다 `Advance`를 부르기만 한다) 시스템 창(다시 시도 / 게임 종료), 올리기 멈춤이면 다시 접속 / 게임 종료.
- 저장 계기: 종료/일시정지, 스테이지 입장(게임 시작 제외), 레벨업, 업그레이드, 스킬 학습/장착 + 간격 올리기. 스테이지 중간 진행도(인카운터 수) 저장은 의도적으로 없다.
- **서버에 닿지 못하거나 서버의 세이브를 쓸 수 없으면 시작하지 않는다**(시작 오류 창 = 세이브 오류 창, System 구분: 다시 시도 / 게임 종료, 더 새 형식·스테이지 없음은 게임 종료만). 새 데이터로 대신하지 않고 서버의 세이브를 바꾸지 않는다. 무엇으로 시작할지는 `StartPlan`(순수 함수): 서버의 세이브, 없으면 새 진행도, 기기에 남은 옛 세이브 파일(`LegacyLocalSave`)은 한 번 서버로 옮기고 `migrated/<시각>/`에 둔다(읽기 오류면 옮기지 않고 멈춘다).
- 형식의 입구는 `PlayerSaveFormat` 한 곳(버전 `saveVersion`, 없으면 1, 더 새 버전은 `TooNew`), 모양 검사는 `SaveDataValidator`(버전마다), 쓰기는 `AtomicFile`(`.tmp` → 디스크까지 → 원본을 `.bak`으로 복사 → 교체).
- ⚠️ **`PlayerSaveData`/`PlayerStatsSaveData`의 필드나 슬롯 수를 바꾸려면 형식 버전을 올린다** — 그냥 바꾸면 기존 세이브가 손상으로 차단되거나 새 필드가 조용히 기본값으로 채워진다(`JsonUtility`도 필드 이름으로 매칭). 순서: `PlayerSaveFormat.CurrentVersion`을 올리고, `Upgrade`에 (이전 → 새) 변환(순수 함수, 옛 세이브 원문 → 결과 테스트)을, `SaveDataValidator.FindError`에 새 버전의 검사를 더한다. 새 필드는 그 버전부터 필수다. **손으로 세이브 파일을 고치지 않는다.**
- 재화는 `GameNumber`(`Assets/Scripts/Core/Economy/`, 내부 double). 저장 DTO는 double, 데이터 테이블은 int — 구조체를 직렬화 대상에 넣지 않는다(직렬화 함정).
- **생성 순서는 `GameInitializer.Start()` 한 곳**(참조 검사 → 데이터 한 벌 → `UIRoot.Prepare`(화면 설정, 화면 글) → 서버·명령 서비스·빈 서버 소유 상태 → 계정 받기(입력 차단, 프레임마다 서비스 `Tick`) → `StartPlan` → `Game.TryCreate`(받은 상태) → 세이브 저장소 → 뷰·UI 구독 → `GameRunner.Run` → `game.Begin()` → 서버에 없는 진행도면 올리기). 멈추면 시작 오류 창의 선택을 기다려 계정 받기부터 다시 한다(씬을 다시 읽지 않는다). 참조·데이터 누락은 개발 오류라 콘솔 에러만. **빌드는 같은 검사로 미리 막는다**(씬 구성 검사 `SceneCompositionCheck` = `GameInitializer.CollectCompositionErrors`, 데이터 한 벌 = `GameDataValidator`). "Awake = 자기 자신, Start = 다른 객체와 연결".
- 세이브 폴더: `C:\Users\<user>\AppData\LocalLow\DefaultCompany\IdleGameProtoType\`(가짜 서버 DB `fake_server.json`·`fake_server_save.json`, 옛 `player_save.json`은 첫 시작에 `migrated/`로). **에디터 검증용 세이브 프로필**(`SaveProfile`): 에디터에서만, 켜면 `persistentDataPath/profiles/<이름>/`(메뉴 `IdleGame/Save Profile/...`, `IdleGame/Reset Save Data`는 켜진 프로필의 계정 = 가짜 서버 DB와 옛 파일을 지운다). 켜져 있으면 시작할 때 `[Save] 검증용 프로필 '<이름>' 사용 중` 경고(조립 지점).

## 개발자 도구 (→ CODEBASE, `docs/DEV_TOOLS.md`)

- **에디터와 개발 빌드에만 있다**(어셈블리 `IdleGameProtoType.DevTools`, `UNITY_EDITOR || DEVELOPMENT_BUILD`). 게임 코드는 도구를 모른다(도구가 `GameInitializer.Initialized`에 붙는다). **게임 어셈블리에서 DevTools를 참조하지 말 것**(릴리스 빌드가 깨진다).
- **개발 도구 전용 게임 API를 만들지 않는다.** 더하는 명령은 보상 경로(`GameSession.GrantReward`), 통째로 바꾸는 명령은 `Game.LoadSnapshot` 하나를 지난다. **도구가 쓰는 Game internal은 `GrantReward` 하나다**(`ArchitectureTests`가 IL로 본다). 진행도를 바꾼 명령 뒤에는 가짜 서버의 검사 기준을 올린다(`TryRaiseCheckBase`, 안 그러면 다음 올리기가 거절돼 되돌려진다). 서버 쪽 일(보석 지급, 서버 초기화(백업 뒤), 통신 흉내)은 FakeServer의 관리 명령 + 상태 조회다. 다른 internal이 필요해지면 먼저 정식 공개 명령이 될 수 있는지 본다. 덮어쓰기 전에는 자동 백업하고, 백업이 실패하면 덮어쓰지 않는다.
- 화면 오른쪽 위 `DEV` 버튼 또는 에디터의 `` ` `` 키로 연다. 코드에서는 `DevTools.Commands`(Claude가 플레이 중 `script eval`로 쓸 수 있다).

## 상수·설정의 자리 (→ `docs/CONFIG_DESIGN.md`)

- **자리는 "작성 자리 × 읽는 쪽"으로 정한다.** 작성 자리: 코드 정의(바꾸면 코드도 바뀌는 값, 진단·안전 한도) / 엑셀(기획의 규칙 수치) / 클라이언트 설정 에셋(`ClientSettings` 한 벌: 여러 곳이 쓰거나 관계가 있거나 환경마다 다른 클라이언트 값, 칸마다 검사, 조립 지점이 나눠 준다) / 프리팹 필드(한 연출만 쓰는 값) / 서버 응답 / 엔진 설정(게임 값의 원천으로 쓰지 않는다). 읽는 쪽(클라이언트·서버·공유)은 형식이 아니라 어셈블리나 구조 테스트로 막는다.
- **쓰는 곳에 숫자를 적지 않는다**(수식의 수학 상수는 예외). 단위를 이름에. 뜻이 같으면 한 이름, 숫자만 같으면 따로. 값 사이의 관계(층을 넘는 것, 엔진과 게임)는 검사로 둔다. 0이 틀린 설정은 검사가 거부한다(직렬화 함정을 잡는다).
- `Constants.cs` 한 통, 키-값 설정 시트, 정적 설정 싱글턴은 만들지 않는다.

## 작업 시 주의사항

- **테스트는 작성해도 된다**(2026-11-23 합의 변경). 반복해서 쓸 검증은 `Assets/Tests/EditMode/`에 둔다. 테스트가 GameObject에 붙일 MonoBehaviour는 `Assets/Tests/Support/`(EditMode 어셈블리의 MonoBehaviour는 "editor script"로 거부된다). 지금 수치가 아니라 불변식과 극단값을 확인한다. 일회성 측정 스크립트는 저장소에 넣지 않고 쓰고 지운다. **할당 0 시험은 Unity 기록기 `Is.Not.AllocatingGCMemory()`로 잰다**(`GC.GetAllocatedBytesForCurrentThread`는 이 런타임에서 늘 0이라 구조 테스트가 막는다, UI_DESIGN 10-10).
- **`git commit`은 사용자가 그 턴에 명시적으로 지시했을 때만.**
- 일부 `.cs` 파일은 CP949(EUC-KR) 인코딩 — UTF-8로 Edit/Write하면 한글 주석이 깨질 수 있다(새로 작성하는 파일은 UTF-8로 써도 된다).
- IData 구현 클래스의 필드/프로퍼티를 리네임하는 작업은 반드시 위 "직렬화 함정"을 먼저 확인하고 `.asset` 데이터와의 정합성을 같이 맞출 것.

## 외부 도구: Unity 에디터 조작 (→ [docs/EDITOR_WORKFLOW.md](docs/EDITOR_WORKFLOW.md))

에디터 조작은 **일의 종류로 나눈다**(2026-11-25 정함). **사용자에게 에디터를 닫아 달라고 하지 않는다.** 기계별 경로(에디터 설치 위치, 사본 위치)는 Claude memory에 있다.

| 일 | 어디서 |
|---|---|
| 코드를 고친 뒤 컴파일 확인, C# 실행, 콘솔 보기, 씬·에셋 편집 | 사용자가 켜 둔 에디터(1). 꺼져 있으면 사본 에디터(2)에서 컴파일하고, 씬·에셋 편집은 원본 배치 모드(3) |
| 테스트, 플레이 시나리오, 긴 측정, Android 빌드 | 검증용 사본 프로젝트의 Claude 전용 에디터(2). 시작 전 `Tools/VerifyCopy.ps1 -Action Sync` |
| 화면을 봐야 하는 확인 | Android 기기(4). 에디터 화면이 꼭 필요하면 사용자 에디터에서 플레이(1의 세이브 보호 규칙) |

1. **켜 둔 사용자 에디터: Unity CLI + Pipeline 패키지** — `unity status`로 연결을 확인하고 `unity command ...`로 조작한다. **셸을 쓸 수 있으면 MCP보다 CLI를 우선한다**(사용법은 `unity-cli` 스킬). **모든 명령에 `--project-path <원본>`을 붙인다**(사본 에디터가 같이 떠 있을 수 있다).
   - **사용자 세이브 보호(필수):** 플레이 모드에 들어가기 전에 항상 `SaveProfile.SetActive(SaveProfile.VerificationProfile)`(`claude` 프로필)을 켜고, 진입 후 콘솔에 `[Save] 검증용 프로필 'claude' 사용 중` 경고가 있는지 확인한 뒤 검증한다. 경고가 없으면 즉시 플레이를 끝낸다. 끝나면 `SaveProfile.SetActive(null)`.
   - 열린 씬을 바꾸지 않는다: `EditorSceneManager.playModeStartScene`에 MainScene을 넣고 플레이한 뒤 `null`로 되돌린다.
   - **테스트는 사본 에디터에서 돌린다**(테스트는 에디터 메인 스레드에서 돌아서, 무한 반복이 있으면 그 에디터가 멈춘다). 사용자 에디터를 강제 종료할 때는 먼저 사용자 승인을 받는다. 빌드도 사본에서 한다.
   - **플레이/빌드 후 정리:** TMP 동적 폰트(`Assets/Fonts/MalgunGothic SDF.asset`), Android 빌드 후 `ProjectSettings/UnityConnectSettings.asset`의 `m_Enabled`, `persistentDataPath/Unity/`, 테스트가 남기는 `TestResults.xml`. 되돌리거나 지운다. 결과·큐 파일은 `Temp/` 밖(`Library/_verify/`)에. **측정하며 플레이하는 중에는 스크립트를 고치지 않는다**(재컴파일이 측정 사이에 끼어든다).
2. **검증용 사본 프로젝트 + Claude 전용 상주 에디터** — 테스트, 플레이 시나리오, 긴 측정, 빌드. 사본은 원본 옆 `<원본 폴더 이름>_verify`(git 저장소가 아닌 복사본).
   - **동기화는 `Tools/VerifyCopy.ps1` 하나로만 한다**(원본 → 사본 한 방향, `-Action <Sync|Check|Clean>`). **Sync 종료 코드 0일 때만 검증을 시작하고**, 검증 결과를 보고하기 전에 Check를 돌려 출력의 지문을 적는다.
   - 사본 에디터에 보내는 **모든 명령에 `--project-path <사본>`**. 창 없는 에디터는 파일 변경을 스스로 보지 않으므로 사본의 파일을 바꾼 뒤에는 Sync(새로 읽기와 컴파일)를 다시 돌린다.
   - **씬·에셋·코드 수정은 원본에서만 한다**(사본에서 고친 것은 다음 동기화 때 사라진다). 임시 검증 스크립트는 사본의 `Assets/_ClaudeVerify/`에 두고(원본에 넣지 않는다), 다 쓰면 지운다.
   - 사본을 새로 만들 때는 EDITOR_WORKFLOW의 절차를 따른다(원본 `Library`를 복사하되 `Bee`, `Pipeline`, `_verify`, **`ilpp.pid`, `*-lock`은 뺀다**: `ilpp.pid`를 복사하면 사본 에디터가 사용자 에디터의 IL 후처리 프로세스를 끈다).
   - 사본에서도 플레이 전에 `claude` 프로필을 켜고 경고를 확인한다(`persistentDataPath`가 원본과 같다). 사본 에디터는 Claude의 것이라 승인 없이 끌 수 있고, 한동안 검증이 없으면 끄고 `Clean`.
3. **원본 배치 모드(사용자 에디터가 꺼져 있을 때만)** — 씬·에셋 편집처럼 원본에서 해야 하는 일. 사용자가 프로젝트를 열고 있으면 실행할 수 없다(먼저 Unity 프로세스 확인). 임시 에디터 스크립트는 끝나면 `.meta`까지 지우고, 씬 참조 연결은 `SerializedObject`로(씬 YAML 직접 편집 금지). 실행 후 `git status`로 부작용을 확인한다.
4. **Android 실기기 (adb)** — 최종 확인은 Android 빌드를 실기기에 설치해서 한다. 개발 빌드에는 개발자 도구가 들어 있다.
   - **adb는 PC 전체에서 한 버전(Unity에 딸린 adb)만 쓴다**(서버는 PC에 하나라 버전이 다르면 서로 끈다). Unity를 업그레이드하면 다른 도구의 `platform-tools`도 다시 맞춘다.
   - 설정은 PC별 `.claude/settings.local.json`의 `env`: `ADB`, `ANDROID_SERIAL`(이 프로젝트 테스트 기기). **다른 기기에는 설치·실행·입력을 하지 않는다.** `adb kill-server`/`start-server`는 권한 규칙으로 막혀 있다(서버를 다시 띄우는 판단은 사용자가 한다).
   - 빌드 출력은 git이 무시하는 `Builds/`에 둔다(배치 모드 에디터는 종료할 때 `Temp/AndroidBuild/`를 지운다).
5. **Unity MCP(`mcp__UnityMCP__*`)** — 과거 세션에서 쓰던 방식. 세션에 연결돼 있을 때만 쓸 수 있다.
