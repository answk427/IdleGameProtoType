# IdleGameProtoType

Unity 2D 방치형(idle) 액션 게임 프로토타입. Unity 6000.4.9f1.
**목표 플랫폼은 Android.** 플랫폼 동작과 최종 확인은 Android 빌드(+ adb)로 한다. WebGL은 포트폴리오 데모용일 뿐 정식 검증 과정이 아니며, WebGL 빌드/확인은 사용자가 명확히 요청할 때만 한다.
**포트폴리오용 프로젝트** — 면접관에게 보여줄 코드이므로 문서는 솔직하게, 코드 품질에 신경 쓰고, 알려진 한계(저장 시스템 미완성 등)는 숨기지 말고 드러낼 것.
**세이브 원칙: 진행도를 유실하지 않는다** — 로드 실패, 형식 변경, 저장 실패는 기존 세이브를 보존하는 쪽으로 처리할 것(아직 못 지키는 부분은 `docs/TODO.md`의 "저장").

## 핵심 게임 루프

`GameInitializer.Start()`(창 시스템 준비 → 데이터 한 벌(`GameDataAssets` → `GameData` + `Presentation`) → 세이브 로드 → `Game.TryCreate`(진행도 + 전투 + 흐름) → 뷰·UI가 게임을 구독 → `GameRunner`가 프레임마다 진행. 세이브를 지키려고 멈추면 세이브 오류 창) → `game.Begin()`. 흐름은 `EncounterDirector`(아래 "흐름")가 갖는다: 인카운터 반복 → `encountersToComplete`번 깨면 보스 도전 가능 → 도전 → 보스 처치 → 전환(가운데에서 다음 스테이지 입장). 스테이지를 처음부터 시작하는 길은 `EncounterDirector.RestartAt(스테이지)`(전환) 하나다: 아군 전멸·보스 제한 시간 초과 = 같은 스테이지, 클리어 = 다음(마지막이면 그 스테이지), 개발자 도구의 이동과 진행도 교체(`Game.LoadSnapshot`)도 이 길. 플레이어는 자동 전투(타겟 자동 탐색 + 공격)만 하며 조작 입력은 없음 — 스탯 업그레이드와 스킬 장착, 보스 도전만 플레이어가 직접 함.

## 게임 계층 (`docs/COMBAT_ARCHITECTURE.md` 12절)

- **`Game`(순수 C#, `Assets/Scripts/Game/`)이 게임 한 판이다.** 진행도(`GameSession`) + 전투(`CombatWorld`, `EncounterDirector`, `SimulationLoop`, 적 풀 `EnemyRoster`) + 그 둘을 잇는 규칙: 처치 보상, 플레이어 전투(`PlayerCombat`: 진행도 능력치·장착 → 플레이어 전투원, UI의 스킬 요청·쿨다운·HP 상태), 저장 계기(`SaveRequested`), 진행도 교체(`LoadSnapshot`). 저장 I/O는 하지 않는다. 게임과 씬 없는 실행(`HeadlessGame`, 테스트, 이후 오프라인 보상)이 같은 객체를 쓴다. 만드는 길은 `Game.TryCreate(GameData, 세이브, GameOptions)` 하나다.
- **전투원의 주인은 시뮬레이션이다**(D44). 적은 `EnemyRoster`(몬스터 id별 전투원 풀), 플레이어는 `PlayerCombat`이 만든다. 전투원은 종류(`CombatantArchetype`: 캐릭터/몬스터, id, 보스)를 갖고, 뷰 `BattleView`(`Assets/Scripts/View/`, 옛 `MonsterSpawner`의 GUID)가 월드의 `Joined`에 종류로 프리팹을 골라 풀에서 꺼내 붙이고(`CombatantHost.Bind`) `Left`에 떼어 돌려놓는다. 뷰는 전투원을 만들거나 월드를 바꾸지 않는다(예전에는 몬스터 GameObject가 전투원을 만들고, 꺼질 때 월드에서 뺐다).
- **데이터 한 벌**(D46): `Assets/Data/GameDataAssets.asset`(모든 표를 가리키는 SO) → `GameDataAssets.Prepare`(에디터 플레이는 튜닝 사본) → `GameTables` → `GameData`(게임·진행도의 데이터 행 + 시뮬레이션 입력: 아래 "시뮬레이션 입력") + `Presentation`(뷰·UI: 프리팹, 바닥 보정, 스킬 아이콘·VFX·소리, 배경). **정적 조회는 없다**: 필요한 쪽에는 조립 지점(`GameInitializer`)이 넘긴다. `GameManager`, `GameDatabaseManager`, `PlayerSpawner`, `JsonDataLoader`와 모든 `Instance` 싱글턴은 없앴다. 시뮬레이션·진행도는 그림 자산을 쥐지 않는다(D47).
- **시뮬레이션 입력은 `GameData` 한 곳에서 만든다**(`docs/COMBAT_ARCHITECTURE.md` 13-4, D37). 시뮬레이션은 데이터 행(`[SerializeField]`)과 에셋(클립)을 모르고 값만 받는다: `SkillSpec`(스킬), `StageSpec`(흐름), `ActionTiming`/`ActionTimingSet`(행동 시간표, 에셋 `ActionTimelineSet`마다 한 번 바꿈), `CombatantSpec`(종류, 능력치, 몸 = 반너비 + 시간표, 보상 → `Combatant.Spawn(spec, x, 로드아웃)`), `FlowTimings`. 스테이지 배율·몬스터·플레이어 능력치·보상 공식도 `GameData`에 있다(예전 `CombatantSetup`). 스킬·스테이지 사양은 시작 때 만들어 두고(스폰·장착에 할당 없음), 튜닝 덮어쓰기가 데이터를 바꾸면 `Game.RecomputeFromData` → `GameData.RefreshSpecs`로 다시 만든다. 데이터 필드를 더할 때 시뮬레이션이 쓰는 값이면 사양과 `GameData`도 같이 고친다.
- **바깥(뷰, UI, 앱, 개발자 도구)은 읽기 전용 접점만 본다**(13-6, D52): `Game.World`(`IReadOnlyCombatWorld`: 사건, 전투원, 앞장, 원점 이동 합, 시각), `Game.Flow`(`IEncounterFlow`: 상태, 사건, 명령), 사건의 전투원(`IReadOnlyCombatant`), `Game.RenderAlpha`. 구체 객체(월드, 디렉터, 루프, 시계, 적 풀, 플레이어 전투원)는 `Game` 안에만 있다(테스트만 `InternalsVisibleTo`). 전투를 진행하는 API(`Spawn`, `Add`, `Tick` …)는 public이지만 바깥이 구체 형식을 쥐지 않는다.
- **진행도(`Game.Session`)도 바깥에 공개된 것은 읽기 전용 상태와 검사된 명령뿐이다**(구조 점검 C2, 2026-11-28). 명령은 `GameSession` 한 곳(`TryUpgrade`, `TryLevelUp`, `LearnSkill`, `EquipSkill`, `UnequipSkill`: 결과를 돌려준다)이고 `PlayerStats`·`ContentUnlocks`는 읽기만 공개한다. 검사 없는 쓰기(`Apply`, `ToSaveData`, `SetCurrentStageNumber`, 보상 `GrantReward`, `AddExp`, `Upgrade`, `LoadSave`, `GetSaveData` …)와 `GoldWallet`·`IUpgradeStat`은 `internal`이라 UI·뷰·앱에서 컴파일되지 않는다. 전투(D52)와 달리 컴파일러로 막는 이유: 주인(`Game`, `GameSession`)이 같은 Game 어셈블리라 친구 선언이 필요 없다(서버 상태 `ServerOwnedState`와 같은 모양, `docs/SERVER_DESIGN.md` 8-4). 통째로 바꾸는 바깥 길은 `Game.LoadSnapshot`, 저장할 사본은 `Game.CreateSaveData`. 친구 접근은 테스트와 개발자 도구 둘이고, 도구가 쓰는 internal은 `GrantReward` 하나다(아래 "개발자 도구"). **진행도를 바꾸는 새 기능은 `GameSession`에 결과를 돌려주는 명령으로 만든다**(공개 void 쓰기를 만들면 구조 테스트가 실패한다).
- **엔진 없는 코드의 로그는 `GameLog`**(13-5): 앱의 `UnityLogSink`가 `Debug.Log*`로 넘긴다(밖으로 내기만 하는 정적 접점).
- **앱 쪽(Unity)**: 앱(`Assets/Scripts/App/`) = `GameInitializer`(조립), `GameRunner`(옛 `CombatSimulation`의 GUID: 프레임 진행, 저장 실행, 일시정지·종료 저장), 저장소. 뷰(`Assets/Scripts/View/`) = `BattleView`, `CombatEffectManager`, `CameraRig`, 배경, `PoolManager`, `PlayAreaBounds`. UI(`UIRoot.BindGame(game, presentation)`: UI는 뷰 객체가 아니라 `Game`과 `Presentation`만 본다).
- **어셈블리는 한 방향이다**(5-C, `docs/COMBAT_ARCHITECTURE.md` 13절): `Core ← Simulation ← Game ← View ← UI ← App`, 폴더 = 어셈블리(`Assets/Scripts/<이름>/`, `IdleGameProtoType.<이름>`). Core(`GameNumber`, 반응형, `GameLog`)와 Simulation(전투, 스킬, 흐름, 입력 구조, 읽기 접점)은 엔진 참조가 없어서(`noEngineReferences`) `UnityEngine`(Debug, Mathf, Time, Unity 객체)을 쓰면 컴파일되지 않는다. Game(게임 규칙, 진행도, 저장 형식, 데이터 행·표 에셋)은 데이터 행 때문에 엔진을 참조하지만 화면(뷰·UI·앱)을 모른다. 새 파일은 주인 층의 폴더에 둔다. `ArchitectureTests`가 컴파일된 참조 방향, Core·Simulation에 Unity 없음, 화면 없는 층에 컴포넌트 없음, 바깥이 구체 전투 형식을 쥐지 않음, 진행도 형식의 공개 면(공개 void·setter·필드 없음, 명령은 세션에만, 옛 쓰기가 공개가 아님), 친구 접근이 Game의 테스트·개발자 도구뿐임, 개발자 도구의 IL이 쓰는 Game internal이 `GrantReward`뿐임을 본다. 에디터 스크립트(`Assets/Editor/`)는 어셈블리 정의 없이 여섯을 자동 참조한다.
- **바깥 코드는 처리 밖에서만 돈다**(D48): 전투 사건은 ⑥, 흐름의 상태·사건은 ①이 끝난 뒤.

## 데이터 아키텍처 (Excel → JSON → ScriptableObject)

```
Excel(DataTables/GameData.xlsx) → ExcelToJsonConverter(Editor, 메뉴 Tools/Excel to JSON Converter)
            → JSON(DataTables/Json/<시트 이름>.json, 게임은 읽지 않는 중간 결과 = git 비교용)
            → 리플렉션으로 IDataSyncer 구현체 전부 탐색해서 실행
            → *DatabaseSyncer.cs → ScriptableObject(.asset)로 동기화 (게임이 읽는 것은 .asset뿐)
```

- **원본은 `DataTables/GameData.xlsx`**(프로젝트 루트, Assets 밖이라 엑셀이 여는 임시 파일을 Unity가 가져오지 않는다). 데이터 시트 8개(`MonsterDatabase`, `StageDatabase`, `SkillDatabase`, `PlayerStatDatabase`, `CharacterDatabase`, `ContentUnlockDatabase`, `EquipmentDatabase`, `GachaDatabase`. 시트 이름 = JSON 파일 이름 = 데이터베이스 에셋 이름)와 `설명` 시트가 있다. 예전 원본 엑셀을 찾지 못해 2026-11-24에 당시 `.asset` 값으로 새로 만들었다(변환을 한 바퀴 돌려 `.asset` 값이 바뀌지 않음을 확인). **데이터를 고칠 때는 엑셀을 고치고 변환한다.** `.asset`의 데이터 값을 직접 고치면 다음 변환에서 엑셀 값으로 덮어써진다.

- `IData` 인터페이스(`int Key { get; }`)를 구현하는 데이터 클래스: `MonsterData`, `StageData`, `SkillData`, `PlayerStatData`, `CharacterData`, `ContentUnlockData`, `EquipmentData`, `GachaData` (전부 `Assets/Scripts/Game/Data/`). 데이터베이스 SO는 공통 기반 `GameDataTable<항목, 행>`(`Assets/Scripts/Game/Data/GameDataTable.cs`)을 상속하고 공통 접점 `IDataTable`을 구현한다. 행 목록 `Entries`는 읽기 전용이고 바꾸는 길은 `ReplaceRows` 하나다. 조회 캐시는 그것과 Unity의 직렬화(`OnAfterDeserialize`: 인스펙터 편집, 되돌리기, 파일 다시 읽기, 튜닝 사본의 `Instantiate`) 때 비워진다. 공통 검사(빈 행, 같은 키)도 기반에 있다. 예전에는 표마다 캐시 코드를 복사해 두었고 캐시를 비우는 길이 인스펙터 편집뿐이라, 변환한 뒤 다시 컴파일하기 전까지 데이터 검사가 옛 행을 봤다. 새 표도 이 기반을 쓴다(`DataSetTests`가 본다).
- **장비·뽑기 상품 표(`EquipmentData`, `GachaData`, `docs/SERVER_DESIGN.md` 8-3, 4차 가챠):** 장비는 등급(`EquipmentGrade`), 올리는 능력치(`EquipmentStat`: MaxHp·Attack), 하나의 효과(`statValue`, int), 뽑기 가중치(`gachaWeight`, 0 = 뽑기에 안 나옴). 상품은 뽑는 수와 보석 비용(요청 하나 = 차감 한 번). 무엇을 몇 개 가졌는지는 서버 소유 상태라 이 표에 없다. **확률은 `GachaOdds` 한 곳**(가중치 ÷ 합, 정수 굴림 [0, 합)으로 뽑아 장비마다 정확히 가중치만큼의 굴림 값을 갖는다): 서버의 뽑기와 화면의 확률 표시가 같은 함수다. 검사(가중치 합 > 0, 범위, 겹치는 id)는 표의 `Validate`를 `GameDataValidator`가 부른다. 에셋은 `Assets/Data/Equipment/`, `Assets/Data/Gacha/`.
- **콘텐츠 해금 표(`ContentUnlockData`, UI_DESIGN 10-6):** 콘텐츠(`GameContent`: 게임에 있는 것만, 지금 Character·Skill·Shop·Equipment. 상점·장비 탭은 4차 4단계에 연결되기 전까지 "준비 중")마다 조건 하나(None / `PlayerLevel` ≥ 값 / `StageReached` 저장된 스테이지 ≥ 값). 키 = 콘텐츠. **모든 콘텐츠에 행이 있어야 한다**(없으면 잠기고 에러, `GameDataValidator`가 에디터 열 때·빌드 직전에 잡는다). 콘텐츠를 더하면 엑셀에 행도 더한다. enum 번호는 `.asset`에 정수로 저장되므로 바꾸지 않는다.
- **캐릭터 표(`CharacterData`, D12):** 플레이어 캐릭터(직업)의 사거리, 이동 속도, 판정 몸의 반너비(`halfWidth`). 레벨에 따라 변하는 HP·공격력·공격 간격은 `PlayerStatData`다. 플레이어는 이 표의 캐릭터(`GameInitializer.characterId`, 지금은 1 = 전사)로 시작하고, 프리팹은 `characterName`으로, 행동 시간표는 같은 이름의 시간표 에셋으로 자동 연결된다.
- 각 데이터 클래스는 `[SerializeField] private`필드 + PascalCase 프로퍼티 + `[JsonProperty("camelCase이름")]` 패턴. **엑셀 열 이름은 C# 필드 이름**(변환기가 필드 → 프로퍼티 이름 순으로 대소문자 무시 매칭), **JSON 키는 `JsonProperty` 문자열**이다. 지금은 셋이 같다. 필드 이름을 바꾸면 엑셀 열 이름도 같이 바꿔야 한다(안 바꾸면 변환기가 거부한다. 아래 "직렬화 함정"도 같이 볼 것).
- **변환기는 검사를 모두 통과해야만 JSON과 `.asset`을 바꾼다**(`ExcelToJsonConverter.TryReadSheet`, 대화상자 없는 핵심 함수). 거부하는 것: 클래스에 없는 열, 같은 열 이름 두 번, **클래스의 직렬화 필드에 해당하는 열이 없음**(새 필드를 추가하고 엑셀에 열을 안 넣은 경우. 예전에는 조용히 0이 됐다), 형식이 틀린 값(정수 칸의 소수, 숫자 칸의 글자, enum 칸에 정의된 이름 하나가 아닌 값: 없는 이름·숫자·쉼표 목록. 예전에는 `Enum.TryParse`라 "Common, Rare"가 비트 OR로 Epic이 됐다, 구조 점검 C6), 같은 키. 빈 칸은 기본값. 칸 변환(`ConvertCell`)은 튜닝 덮어쓰기도 쓴다(`DataCellTests`가 리플렉션으로 본다: 에디터 스크립트라 테스트 어셈블리가 참조할 수 없다). 리플렉션 기반이라 새 데이터 타입을 추가해도 변환기는 고칠 필요 없음.
- `*DatabaseSyncer.cs`(`Assets/Editor/DataImporter/`)는 `IDataSyncer` 구현체로, 몬스터 프리팹(`Assets/Prefabs/Monsters/<monsterName>.prefab`), 캐릭터 프리팹(`Assets/Prefabs/Player/<characterName>.prefab`), 스테이지 배경(`Assets/<bgTexturePath>.png`: 엑셀 값은 Assets 아래 경로, 확장자 없음. 같은 이름을 프로젝트 전체에서 찾아 대신 연결하지 않는다), 행동 시간표(`Assets/Data/Combat/Timelines/<이름>.asset`, 데이터 항목의 `timelines`)를 자동 매칭하고 **찾지 못하면 기존 연결을 유지**한다(경고). `groundOffset`, 시간표 연결, 스킬 아이콘·VFX·SFX처럼 엑셀에 없는 값은 보존하면서 데이터만 갈아끼움. **쓰는 표는 데이터 한 벌(`GameDataAssets`)에 연결된 것이다**(`GameDataRegistry`, `Assets/Editor/Data/`): 프로젝트에 `GameDataAssets`는 하나뿐이어야 하고, 연결이 비어 있으면 기본 자리에 만들고 연결까지 한다. 저장은 그 표만(`SaveAssetIfDirty`. `SaveAssets`는 사용자가 저장하지 않은 편집과 플레이로 채워진 폰트 아틀라스까지 저장했다). 튜닝 창도 같은 길로 표를 찾는다. 자동 연결 자리는 `DatabaseSyncUtility`의 상수 한 곳이다.
- **`Assets/Resources`는 쓰지 않는다**(구조 점검 A7, 2026-11-28). 런타임에 이름으로 읽는 코드가 없어서, 그림·프리팹은 데이터 에셋이 직접 참조하는 것만 빌드에 들어가도록 일반 폴더(`Assets/Prefabs/`, `Assets/Textures/`)에 둔다. 예전에는 Resources 폴더째(텍스처 약 15MB, 게임이 읽지 않는 JSON 사본, 참조되지 않는 텍스처까지) 빌드에 실렸다. TextMesh Pro의 `Resources`는 그 패키지가 쓰는 것이라 그대로다.

### ⚠️ 직렬화 함정 (실제로 한 번 게임을 망가뜨렸던 이슈)

Unity ScriptableObject(`.asset`)는 **C# 필드 이름을 YAML 키로 그대로 사용**해서 직렬화함. `[JsonProperty]`/프로퍼티는 Newtonsoft.Json(엑셀 변환용)만 보는 것이고 **Unity의 자체 직렬화기는 전혀 모름.**

→ `MonsterData`/`StageData` 등의 `[SerializeField] private` 필드 이름을 바꾸면(예: `_id` → `id`), 기존 `.asset` 파일의 YAML 키(`_id: 1001`)와 더 이상 매칭이 안 돼서 **그 값이 조용히 기본값(0/null)으로 리셋됨.** 컴파일 에러도, 런타임 에러도 안 남고 그냥 데이터가 사라짐.

이게 원인이 돼서 한 번 "캐릭터가 안 달리고 배경도 안 바뀌고 진행이 안 되는" 버그가 났던 적 있음 (`StageDatabase.asset`의 `_stageNumber`가 코드의 `stageNumber`와 안 맞아서 `GetByNumber(1)`이 실패 → 당시의 `StageManager.Initialize()` 실패 → `GameManager.Start()` 조기 return → 그 아래 있던 달리기 시작/배경 갱신/스폰 루프가 전부 실행 안 됨. 지금은 `GameInitializer`가 저장된 스테이지를 먼저 확인하고 에러를 낸다).

- **값을 바꿔 보기는 튜닝 덮어쓰기로**(메뉴 `IdleGame/Data/Tuning Overrides`, `docs/COMBAT_ARCHITECTURE.md` 8-7 D15). "표 / 키 / 열 / 값"을 적으면 에디터 플레이에서만 데이터베이스 사본(`DataTuning.Prepare`)에 덮어쓴다. 엑셀과 `.asset`은 그대로이고, 목록은 내 PC 전용 파일(`UserSettings/IdleGame/TuningOverrides.asset`)이다. 켜져 있으면 플레이 시작 때 경고하고, 빌드에는 이 코드가 없다(빌드 전에 남은 항목을 경고). 플레이 중에 바꾸면 바로 다시 적용된다(플레이어 능력치·장착 스킬 즉시, 몬스터는 다음 스폰, 스테이지 값은 다음 입장: 시뮬레이션은 사양을 입력이 들어갈 때 받는다). 정한 값은 엑셀로 옮긴다. **Claude가 검증하려고 값을 바꿀 때도 엑셀이 아니라 이것을 쓰고, 끝나면 지운다.**

**필드 이름을 바꿀 일이 있으면**: `[FormerlySerializedAs("옛이름")]`을 붙이거나, 엑셀 열 이름을 같이 바꾸고 재동기화(Syncer 재실행)하거나, `.asset` YAML을 직접 패치해서 코드와 데이터 양쪽을 같이 맞출 것. 코드만 고치고 끝내면 안 됨.

## 전투원 모델 (`docs/COMBAT_ARCHITECTURE.md` 8절)

- **플레이어, 일반 몬스터, 보스는 모두 `Combatant`(순수 C#, `Assets/Scripts/Simulation/Combat/`) 하나다.** 차이는 데이터다: 공격 간격 > 0이면 기본 공격, `skillId`가 있으면 스킬, 몬스터 표의 `movePolicy`(Hold: 제자리 / Approach: 자기 `moveSpeed`로 다가옴)가 이동 방식. 기본 공격도 스킬도 없으면 교전하지 않는다(지금의 일반 슬라임). 엑셀에서 슬라임의 공격 간격을 넣으면 코드 수정 없이 공격한다(슬라임 프리팹에 공격 동작과 시간표를 미리 둠).
- **뷰(MonoBehaviour 호스트)는 그리기만 한다**(`docs/COMBAT_ARCHITECTURE.md` 12절 D44). 공통 기반 `CombatantHost`(애니메이션 뷰, 그림의 몸 기준점 `BodyAnchor`, 위치 보간, HP 상태 `Hp` — 머리 위 바가 구독, D29) ← `PlayerController`, `Monster`. 전투원과 그 능력치·처치 보상은 게임 쪽이 만든다(플레이어 `PlayerCombat`, 적 `EnemyRoster`, 아래 "게임 계층"). 뷰는 전투원을 만들거나 월드를 바꾸지 않는다. `BossMonster`는 없다: 보스인지는 스폰할 때 정하는 역할이다(`CombatantArchetype.IsBoss`, 흐름이 어느 전투원이 보스인지 안다).
- **로직은 연출을 모른다: 사건으로만 잇는다**(`docs/COMBAT_ARCHITECTURE.md` 11절 5-A). `Combatant`는 자기 뷰를 모르고, 일어난 일(등장 `Joined`, 퇴장 `Left`, 피해, 회복, 이동/교전, 행동 시작, 타격, 사망, 부활, 원점 이동 …)을 `CombatEvent`(구조체, 시각 포함)로 월드 버퍼에 쌓는다. **루프가 고정 단계 끝(⑥)에 `CombatWorld.DeliverEvents`로 배달**하고(단계 밖의 사건은 화면 프레임에), 받는 쪽은 셋이다: 전투원 뷰(`CombatantViews`: `Joined`에 `BattleView`가 프리팹을 붙이고 `Left`에 뗀다, 그 사이의 사건은 주인 전투원의 호스트에 넘김), `CombatEffectManager`(데미지 숫자, 타격·스킬 이펙트·소리, 동전), `Game`(처치 보상, 플레이어 HP 상태). 처치 보상은 스폰할 때 전투원에 넣고(`CombatReward`) 사망 사건이 싣고 간다. 배달은 처리 밖이라 받는 쪽이 월드를 바꿔도 된다(재진입 없음). 배달 중에 생긴 사건은 다음 배달로 간다. **단계마다 배달한다**: 풀에서 다시 꺼낸 몬스터는 같은 전투원이라 `Left` → `Joined` 순서대로 옛 뷰가 떨어지고 새 뷰가 붙어야 한다. 월드에 등록되기 전의 일은 사건이 아니다(등록할 때 `Joined`). 전투원 → 뷰는 `BattleView.Views`(`CombatantViews`)에서 찾는다(카메라, 보간, 이펙트 위치). 이펙트 위치는 시뮬레이션 x 기준(`CombatantHost.EffectPosition`/`PivotPosition`)이다.
- **`CombatWorld`(순수 C#)가 전투원 전체와 규칙을 갖는다.** 처리 순서는 아군 → 적, 각 팀 안에서는 등록 순이다(플레이어는 시작 때, 몬스터는 스폰 때 등록하고 정리할 때 해제). 처리 도중의 등록·해제는 그 국면이 끝난 뒤에 반영한다.
- **거리 규칙 하나: 표면 거리**(`CombatWorld.Gap` = 중심 거리 − 두 반너비, 겹치면 음수). 교전, 단일 대상, 범위 스킬 반경이 모두 이것이다. **대상은 반대 팀의 살아 있는 가장 가까운 전투원**(앞뒤 무관, 같은 거리면 등록 순)이고, 지금 대상이 유효하면 바꾸지 않는다.
- **판정 몸의 반너비는 데이터**(몬스터·캐릭터 표 `halfWidth` > 0, 엑셀, 12절 D50): 교전·대상·범위의 표면 거리를 정하는 밸런스 값이라 프리팹(아트)이 아니라 데이터만 고쳐 바꾼다. 위치(`Combatant.X`)는 몸 중심이고, 그림의 피벗은 프리팹의 `BodyAnchor.bodyOffset`(피벗 → 몸 중심, y는 이펙트 높이)으로 뷰가 맞춘다. 스폰 위치와 플레이어 시작(0)도 몸 중심 기준이다. 행동 시간표도 데이터 항목(`MonsterEntry`/`CharacterEntry.timelines`)이 갖는다. 시뮬레이션은 프리팹을 읽지 않는다(예전 `HitboxProfile`은 반너비가 프리팹에 있었다).
- **상태는 단계 값 하나**(`CombatantPhase`: Inactive / Moving / Engaged / Dead). 상태 객체와 `StateMachine`은 없다. 이동 ↔ 교전 전환은 양쪽이 같은 판정(`TryAcquireTarget`)을 써서 떨지 않는다. 사망 시간표가 있으면(플레이어) 그것이 끝날 때 사망 완료(`IsDeathComplete`, 사건 `DeathCompleted`)가 되고, 없으면 바로 된다. 아군 전멸은 흐름이 월드에 묻는다(`IsDefeated`).
- **HP·데미지는 `GameNumber`**(D5, D14). 데미지는 `GameNumber.Round(공격력 × 배율)`, 몬스터 성장 배율은 `Math.Pow`(double). `PlayerStats.CombatStats`의 최대 HP·공격력도 `GameNumber`다(업그레이드 표시도 float를 거치지 않는다: `PreviewUpgrade` → Presenter 포맷).
- **전투 진행 중 할당 0**(R6): 상태 객체 없음, 범위·스킬 결과는 재사용 버퍼, 몬스터의 `Combatant`는 풀 객체마다 하나를 다시 쓴다(`Spawn`이 이전 상태를 지움). `CombatAllocationTests`가 확인한다.
- **데이터 한 벌은 에디터·빌드가 검사한다**(`GameDataValidator`, `Assets/Editor/Data/`. `ActionTimelineTools.ValidateCombatData`에서 호출: 에디터가 열릴 때 에러, 빌드 직전에는 빌드 실패). 순서: 원천(하나뿐인 `GameDataAssets`) → 구성(모든 자리 연결, `GameDataAssets.Prepare`와 같은 규칙. 빠지면 게임이 시작하지 않으므로 빌드를 막는다) → 데이터 규칙(`GameDataChecks`, 게임 층: 표마다 행·값(몬스터·캐릭터의 `halfWidth` > 0, 레벨이 1부터 빠짐없이, 스킬 시전 시간 > 0 …)과 표 사이 참조(스테이지 → 몬스터, 몬스터 → 스킬, 해금 → 레벨·스테이지). 테스트가 같은 것을 쓴다) → 에셋 짝(에디터에만: 프리팹 컴포넌트, 몬스터의 공격 간격 > 0이면 시간표에 `Attack`, `skillId`의 행동 키, 캐릭터 시간표의 `Attack`·`Death`와 배울 수 있는 모든 스킬의 행동 키, 이펙트 파티클이 로컬 공간, 모든 전투원 프리팹의 뷰).

## 흐름 (`docs/COMBAT_ARCHITECTURE.md` 10절, 4-A)

- **`EncounterDirector`(순수 C#, `Assets/Scripts/Simulation/Flow/`)가 인카운터·보스·스테이지 흐름 전체를 갖는다.** 고정 단계 ①에서 돌고, 지난 단계의 결과(보스 처치, 아군 전멸)를 월드에 묻는다. 전투 알림(사망 등)은 흐름을 부르지 않는다(재진입 없음). `StageManager`, `GlobalGameEvents`, `GameManager`의 흐름 코루틴은 없어졌다.
- **상태는 단계 값 하나**(`FlowPhase`: Starting → Encounter → EncounterCleared → … → BossIntro → Boss → Transition). 대기는 끝나는 단계 번호로 저장한다. 같은 단계에 보스 처치와 전멸이 보이면 클리어가 먼저다.
- **명령은 검사·결과는 즉시, 실행은 다음 ①**(D23): `RequestBossChallenge()`(Accepted/NotAvailable/Busy), `RestartAt(스테이지)`(Accepted/Busy/NoSuchStage). 보스 버튼, 개발자 도구, `LoadSnapshot`이 모두 이것만 부른다. 사건을 받는 쪽이 명령을 불러도 그 사건 안에서는 실행되지 않는다.
- **바깥으로 내는 것:** 상태 `Phase`, `CurrentStageNumber`(0 = 시작 전), `BossChallengeAvailable`(도전을 받거나 전환이 시작되면 꺼진다), 사건 `StageEntered(스테이지, 이유)`(`Game`이 세션 스테이지 번호 + 저장 요청, 시작은 저장 안 함), 매 프레임 값의 원인 `Transition`(시각), `BossDeadline`, 경고 `Stalled`(진전 감시: 게임 시간 30초 동안 피해·사망·이동·흐름 변화가 없으면, 에디터·개발 빌드). **이 값과 사건은 처리 밖에서만 바뀐다**(12절 D48): ① 동안의 변화를 순서대로 모았다가 ①이 끝난 뒤 내고, 처리 밖에서 부른 명령(`Begin`, 보스 도전)의 변화는 바로 낸다. 흐름 안의 판단은 반응형 값이 아니라 자기 필드를 읽는다.
- **스폰 규칙(원점 재설정, 위치, 몇 마리)은 디렉터, 전투원은 `IEnemyRoster`**(`EnemyRoster`, 순수 C#: 몬스터 id별 풀에서 전투원을 꺼내 데이터를 넣어 돌려주고, 스테이지를 떠날 때 풀을 비운다). 인카운터의 끝은 "살아 있는 적이 없다"(월드에 묻는다).
- **흐름 시간은 데이터:** 정리 대기·보스 등장 대기·전환 길이는 `BalanceConfig`(D24), 보스전 제한 시간은 스테이지 표 `bossTimeLimit`(0 = 없음, 넘기면 전멸과 같다, D25). 0이면 그 대기가 없다(같은 ①에서 다음 단계로). 대기는 "n × 단계 ≥ 대기"인 가장 작은 n 단계라서, **흐름 시간 데이터는 double**이다(float면 0.1 같은 값이 한 단계 늘어난다).
- 테스트는 `EncounterDirectorTests`(진짜 `CombatWorld`·`Combatant` + 가짜 호스트): 정확한 대기, 명령 결과, 전멸·클리어 순서, 결정성, 무작위 데이터 장시간 진행, 할당 0.

## 매니저/유틸리티

- `GameDataAssets` / `GameData` / `Presentation` — 위 "게임 계층". 데이터를 찾는 정적 길은 없다(예전 `GameDatabaseManager`의 `Instance`는 없앴다).
- `PoolManager` — Unity 내장 `UnityEngine.Pool.ObjectPool<T>` 래퍼. GameObject 풀(전투원 그림, 이펙트). 조립 지점이 `BattleView`·`CombatEffectManager`에 넘긴다. 다른 스테이지에 들어가면 `BattleView`가 그 프레임의 배달이 끝난 뒤 이전 스테이지 몬스터의 풀을 비운다(그려지고 있는 프리팹은 남긴다). 비워진 풀에 돌려놓는 객체는 파괴한다. 꺼낸 객체의 위치·회전·부모는 꺼낼 때의 인자가 전부 정한다(부모 없이 꺼내면 지난번 부모를 떼어 낸다. 예전에는 같은 프리팹을 보스(`spawnRoot` 밑)와 일반으로 쓰면 일반 몬스터가 보스 부모 밑에 남았다, 구조 점검 C5). 전투원(시뮬레이션)의 풀은 따로 있다(`EnemyRoster`).
- `PlayAreaBounds` — 화면 하단 UI 비율(`bottomUiScreenRatio`)을 기준으로 "캐릭터가 서 있을 수 있는 월드 Y(`GroundY`)"를 계산하는 단일 소스. `BattleView`가 전투원 그림의 바닥 높이로 쓴다(조립 지점이 넘긴다). 하단 UI 비율이 바뀌면 이 한 곳만 고치면 됨. Y는 그림만의 값이다(전투는 x만 쓴다).

## 전투/스킬

목표 구조와 단계는 `docs/COMBAT_ARCHITECTURE.md`(1~5단계 완료: 5-A 사건으로 잇기·5-B 순수 C# 드라이버(11절), 5-C 전 구조 정리(12절), 5-C 어셈블리 분리(13절)). 고정 타임스텝 수정의 설계·검증 기록은 `docs/COMBAT_DESIGN.md`.

- **전투 규칙을 애니메이션이 정하지 않는다.** 행동의 길이는 게임 데이터가, 타격 시점(행동 안의 비율)은 행동 시간표가 정하고, 전투 로직은 애니메이션 이벤트와 애니메이터 전이를 하나도 읽지 않는다. 애니메이터를 꺼도 처치 시각이 같다(검증함).
  - **행동 시간표**(`ActionTimeline`, 캐릭터마다 `ActionTimelineSet` 에셋, `Assets/Data/Combat/Timelines/`): 키(= 애니메이터 상태 이름), 클립, 그리고 클립에서 구운 값(클립 길이, 타격 비율들). 시뮬레이션은 에셋이 아니라 `GameData`가 바꾼 값 `ActionTiming`을 받고, 값 규칙(범위, 키에 따른 사용)은 `ActionTiming` 한 곳이다. 타이밍은 스킬이 아니라 **시전자의 애니메이션**에 속한다(같은 스킬 1번을 플레이어와 BossSlime이 다른 클립으로 쓴다). 스킬의 키는 `SkillData.AnimationTrigger`(이름은 옛 그대로, 의미는 "행동 키").
  - **굽기:** 클립의 타격 표식 이벤트 `AE_OnHit`(여러 개 가능, 사망 클립에는 없음)을 메뉴 `IdleGame/Combat/Bake Action Timelines`가 비율로 굽는다. 표식은 이것 하나뿐이고, `AE_`로 시작하는 다른 이벤트(옛 해제 표식 `AE_OnAttackEnd`/`AE_OnDeathEnd` 포함)가 있으면 굽기가 거부한다. **클립을 고치면 다시 구워야 한다.** 구운 뒤 클립이 바뀌었거나 스킬 시전 시간이 0 이하면 에디터가 열릴 때 에러를 내고, 빌드는 실패한다(`ActionTimelineTools.ValidateCombatData`). 표식 이벤트는 런타임에 `CharacterAnimationView`의 빈 메서드가 받는다.
  - **행동 길이는 데이터:** 기본 공격 = 공격 간격(플레이어 `PlayerStats.AttackInterval`, 보스 `MonsterData.AttackInterval`), 스킬 = `SkillData.CastTime`(시전자와 무관하게 같은 값), 사망 = 사망 클립 길이. 클립은 그 길이에 맞춰 재생되고 애니메이션은 비율만 정한다(아트를 바꿔도 밸런스가 안 바뀐다). `castTime`의 원본은 엑셀 `SkillDatabase` 시트다(`docs/COMBAT_ARCHITECTURE.md` 7-13).
- **시간 모델: 시계 하나, 절대 시각, 시간 순서 사건 처리**(`docs/COMBAT_ARCHITECTURE.md` 7-11).
  - `SimClock`(순수 C#)이 전투의 유일한 시계다. 모든 시각은 절대 시각(초, double)이고, 단계 경계는 `단계 번호 × 단계 길이`. **전투 코드는 `Time.deltaTime`을 쓰지 않는다.** 시각과 단계 길이는 시계에서 받는다.
  - **시간을 갖는 상태는 남은 시간이 아니라 절대 시각으로 저장한다.** 행동은 시작·끝·표식 시각, 스킬은 준비 시각(`Skill.ReadyAt`). **시각은 한 번 계산해 저장하고 다시 계산하지 않는다**(같은 시각 비교가 정확히 같다. 여유값(epsilon)을 두지 않는다).
  - `CombatScheduler`가 한 단계 [t0, t1] 안에서 교전 중인 모든 전투원의 사건을 시각 순서로 처리한다: 가장 이른 사건 시각으로 시계를 옮기고 → 그 시각의 표식을 모두 처리(타격 등) → 모두 결정. 같은 시각이면 아군 → 적, 각 팀은 등록 순. 사건 중 죽은 전투원은 뒤 사건이 없다. 전투원당 단계 사건 상한 256, 넘으면 나머지를 다음 단계로 미룬다. 알림은 넘기기 시작할 때마다 에러 한 번, 끝나면 "N단계 동안 미뤘다" 경고 한 번(구조 점검 C11).
  - 사건 = 행동 표식(타격, 완료) + 행동이 없을 때 **결정 입력이 바뀌는 시각**(`ICombatActor.NextDecisionInputChange`: 지금은 장착 스킬 준비 시각, 그리고 수동 요청의 준비 시각). 시간에 따라 바뀌는 결정 입력이 늘면 그 함수에 더한다. 반복문에 사례를 끼워 넣지 않는다.
- **`ActionRunner`(순수 C#)가 행동 하나의 표식 시각을 갖고, `CombatActions`(전투원마다 하나)가 다음 행동을 정한다.** 시전자 계약은 `ICombatActor`(`Combatant`가 구현, 테스트는 가짜 시전자).
  - 기본 공격끼리는 앞 공격이 **완료**된 시각에 이어진다. 그래서 공격 간격이 데이터 값 그대로다(실측: 간격의 float 값과 비트 단위로 같음, 타격 시각은 단계 경계와 무관).
  - **취소 없음**(`docs/COMBAT_ARCHITECTURE.md` 7-13): 모든 행동(기본 공격, 스킬)은 끝까지 하고, 다음 행동은 지금 행동이 **완료**된 시각에 정한다(수동 요청 → 슬롯 순서 → 기본 공격). 어떤 행동도 다른 행동을 끊지 못하고, 행동을 끊는 것은 사망과 교전 종료뿐이다. 쿨다운은 시전 시작 시각부터.
  - 타격 순간에 대상을 다시 확인한다. 죽었거나 사거리 밖이면 사거리 안에서 다시 찾고, 없으면 헛친다.
  - 수동 스킬(스킬 슬롯 탭)은 요청으로 남았다가, 준비돼 있고 사거리 안에 대상이 있는 다음 결정 시점에 쓴다. 달리는 중에 누르면 교전이 시작될 때 쓴다.
  - 교전은 전투원의 단계 값(`Engaged`)이고, 그 전환은 `Engage`/`Disengage` 표시만 하며 시간을 진행하지 않는다.
- **스킬 쿨다운은 스킬 id에 붙는다**(`SkillLoadout`). 슬롯을 옮기거나 장착을 풀었다 껴도 유지되고, 준비 시각이 절대 시각이라 장착하지 않은 동안에도 흐른다(`Tick` 없음). UI는 `PlayerCombat.GetSkillCooldownRatio(스킬 id)`(시계 기준)로 표시한다: 슬롯의 스킬 id는 아이콘을 그린 같은 상태(`EquippedSlots`)에서 읽는다. 슬롯 번호로 묻지 않는 이유는 슬롯 → 스킬이 `PlayerCombat`이 장착을 맞춘 뒤에야 진행도와 같아져서, 구독 순서에 기대게 되기 때문이다(구조 점검 C3). 저장하지는 않는다.
- **애니메이터는 재생기다**(`CharacterAnimationView`). 컨트롤러는 조건 전이 없는 상태 모음이고, 상태를 이름으로 `Play`/`CrossFade`한다. 행동 상태(Attack, Skill, Healing)의 속도는 `ActionSpeed` 파라미터(`클립 길이 ÷ 실제 길이`). Animator Update Mode는 Normal.

- **전투는 고정 타임스텝(0.02초)으로 돈다.** 단계를 몇 번 어떤 순서로 돌릴지는 `SimulationLoop`(순수 C#, `Assets/Scripts/Simulation/Flow/`, 5-B)가 갖는다: 화면 프레임의 게임 시간을 누산해(한 프레임 상한 `Time.maximumDeltaTime` = 1/3초) 단계 길이만큼 쌓일 때마다 국면 순서로 한 단계 진행한다: ① 흐름(`EncounterDirector.Tick`, 끝에 흐름의 변화를 냄) → ② 전투 사건(`CombatWorld.RunEvents` → `CombatScheduler`) → ③ 단계 전이와 이동(`CombatWorld.StepPhases`, 아군 → 적) → ⑤ 보간용 기록(`CombatWorld.CaptureStep`), 시계 진행 → ⑥ 사건 배달(`CombatWorld.DeliverEvents`, 5-A). 프레임 끝에 단계 밖의 사건도 배달한다. (④ 배경은 3단계에서 없어졌다.) 앱 쪽 실행기 `GameRunner`(`Assets/Scripts/App/`, 씬에 하나, `[DefaultExecutionOrder(-500)]`)는 `Update`에서 `game.Advance(Time.deltaTime)`와 `BattleView.Render(비율)`만 한다(`FixedUpdate` 없음). 배속(개발자 도구)은 `Time.timeScale`이라 그 `Time.deltaTime`에 들어 있다. 전투원·배경에는 `Update`가 없다. 같은 세이브면 30fps, 120fps, 렉이 섞여도, 애니메이터를 꺼도 처치·타격 시각과 스테이지 입장 시각이 같다(검증함. 실제 데이터의 씬 없는 실행 `HeadlessGameTests`가 프레임 길이 무관과 정지 재현 시드 1~3 1500초를 테스트로 확인하고, 씬 없는 실행의 기록은 플레이 기록과 비트 단위로 같다).
  - **데이터 → 능력치·보상은 `GameData`**(스테이지 배율, 몬스터·플레이어 능력치, 처치 보상 → `CombatantSpec`, 위 "시뮬레이션 입력"). 게임 쪽(`EnemyRoster`, `PlayerCombat`)이 쓰고, 그래서 게임과 씬 없는 실행이 같은 계산을 쓴다. 능력치 계산을 뷰(MonoBehaviour)에 넣지 말 것(씬 없이 같은 전투를 만들 수 없게 된다).
  - **단계 길이는 설정값 그대로(0.02):** Unity 6은 고정 단계를 유리수로 저장해서 `Time.fixedDeltaTime`이 0.0199999921로 들어온다. 시계는 `SimClock.StepLengthFromSetting`(유효숫자 6자리)으로 설정이 뜻하는 값을 쓴다. 안 그러면 데이터의 초가 단계 수와 맞지 않는다(0.5초 대기가 26단계).
  - **시간 규칙:** 위치를 읽거나 움직이는 전투 로직과 전투 시간은 고정 단계 안에서만 돈다. 행동·쿨다운은 ②에서 단계 안의 정확한 시각으로, 이동과 달리기↔교전 전환은 ③에서 단계 단위로(위치를 단계마다 적분하는 모델. 교전 시작을 단계 안의 접촉 시각으로 정밀화하는 것은 하지 않기로 했다, D19). UI 입력 중 위치를 읽는 것(스킬 슬롯 탭)은 `PlayerCombat.RequestSkillSlot`으로 다음 단계에 처리한다. 흐름(스폰, 대기, 스테이지 전환)도 ①의 시뮬레이션 시간이다. 페이드는 그 시간을 그리기만 한다(배속에서 같이 빨라진다). 화면 시간(`unscaledDeltaTime`)은 UI 애니메이션(스테이지 안내 등)뿐이다. 코루틴으로 흐름을 기다리지 말 것.
  - **보간:** 위치의 주인은 `Combatant.X`(판정 몸 중심, 월드 x)이고, 화면 프레임에서는 호스트(`CombatantHost.ApplyRenderPose`)가 직전 두 단계 사이를 그린다(최대 0.02초 늦게 보임). 위치를 직접 정할 때는 `Combatant.Place`/`Spawn`을 쓴다(보간 기준도 같이 맞춘다). 안 하면 예전 자리에서 미끄러져 온다.
- **공간은 월드 x + 카메라다**(3단계, `docs/COMBAT_ARCHITECTURE.md` 9절). 플레이어(전진 정책)가 이동 단계에서 실제로 앞(+x)으로 가고, `CameraRig`(Main Camera, LateUpdate)가 처음의 카메라-플레이어 거리를 유지하며 따라간다. 일반 몬스터(Hold)는 움직이지 않고, 보스(Approach)는 자기 `moveSpeed`로 다가온다. 그래서 시체·동전·이펙트처럼 가만히 있는 것은 아무 처리 없이 화면에서 지나간다. "스크롤" 개념(`IsScrolling`, `OnScrollChanged`)은 없다. 배경(`BackgroundScroller.Follow`)은 카메라를 따라 화면을 덮고, 텍스처는 월드 이동 거리 × `scrollScale`만큼 흐른다.
- **이동은 sweep 하나**(`Combatant.Sweep`, `CombatWorld.FindBlockingContact`): 그 방향의 가장 가까운 살아 있는 상대 몸(접촉선)까지만 간다. 이미 겹쳐 있으면 더 파고들지 않는다. 한 단계 이동량과 무관하게 성립한다(이동 속도 1e6에서 테스트). 시체와 뒤쪽 적은 막지 않는다. 예전에는 긴 프레임 한 번에 몬스터가 플레이어 뒤로 순간이동해 진행이 영구히 멈췄다.
- **원점 재설정(D16):** 인카운터·보스를 스폰할 때마다(`EncounterDirector`, 국면 ①) 대열 앞장의 위치 정수 부분만큼 모든 좌표를 뺀다(`CombatWorld.RecenterOn`/`ShiftOrigin`, 월드 처리 밖에서만, 처리 중이면 예외). 누적량(`TotalShift`)으로 배경이 이어지고, 살아 있는 연출(동전, 이펙트, 데미지 숫자 기준점)은 `CombatEffectManager.ShiftOrigin`이 옮긴다. 그래서 이펙트 프리팹의 파티클은 로컬 시뮬레이션 공간이어야 한다(데이터 검사가 잡는다). 데미지 숫자는 월드 기준점을 매 프레임 화면 좌표로 바꿔 월드를 따른다.
- **스폰 위치는 데이터:** 첫 몬스터 피벗 x = 대열 앞장 몸 중심 + 스테이지 표 `spawnDistance`, 둘째부터 `monsterSpacing` 간격. 화면 크기와 무관해서 기기 화면비가 전투를 바꾸지 않는다(D18).

- `Skill` 런타임 클래스가 `SkillData`(밸런스 수치) + `ISkillBehavior`(실제 효과 실행, `Execute(시전자, 대상, 맞은 전투원 버퍼)`)를 묶음. `ISkillBehavior` 구현체: `DamageSkillBehavior`/`AoeDamageSkillBehavior`/`HealSkillBehavior` — `SkillEffectType`에 따라 `Skill.CreateBehavior()`에서 분기 생성. 새 효과 타입을 추가하려면 `ISkillBehavior` 구현체 추가 + 그 switch문에 분기 추가.
- 데미지/힐 텍스트는 색으로 구분(팀 기준): 아군(플레이어)이 받는 데미지=빨강, 적이 받는 데미지=흰색, 힐="+N" 초록.

## 엔지니어링 스타일 (이 프로젝트에서 합의된 방향)

- 예: 공격이 끝났는지를 애니메이션이 알려 주던 시절, Animator `AnyState` 전이 방식과 별도 `hasHitLanded` 플래그 방식을 시도했다가 "주먹구구식"이라는 이유로 반려하고 `isAnimationFinished` 단일 플래그로 정착했었다. 2026-11-24에는 그 축 자체를 바꿔 행동의 길이를 게임 데이터가 정하고 애니메이션이 따라오게 했다(`docs/COMBAT_ARCHITECTURE.md` 4절, 7-13).
- **지금 밸런스 수치는 기준이 아니다.** 구조가 단단하고, 밸런스를 데이터만 고쳐서 바꿀 수 있는지가 기준이다. 검증은 지금 값에서 통과하는지가 아니라 불변식과 극단값으로 한다.
- 새 기능을 freestanding `MonoBehaviour`로 만들기보다, 기존 패턴에 맞춰 들어가는 설계를 선호함 (`StageAnnouncement`가 그 사례). 새 창(팝업, 탭 내용)의 패턴은 `UIWindow` + Presenter(아래 "UI 구조").

## UI 구조

설계는 `docs/UI_DESIGN.md`가 기준. **UI 1차 이관은 끝났다(2026-11-26)**: 창(탭 내용, 팝업, 치명 오류)은 전부 `WindowManager`가 열고 닫고, 씬에 배치된 것은 HUD 위젯(View + Presenter)뿐이다. 옛 `UIManager`/`UIBase`/`UITabPanel`은 지웠다. **2차(서비스)도 끝났다(2026-11-26, UI_DESIGN 10-6)**: 토스트, 확인창, 종료 확인, `UIButton`, 해금, 레드닷, UI 상태 표시.

구조 (`Assets/Scripts/UI/Core/`) — **새 창은 전부 여기로 만든다.** (예외: 개발자 도구 패널은 IMGUI, 아래 "개발자 도구")
- `UIRoot` — 조립 지점. 창별 Presenter 생성 함수를 `Bind`로 등록하고 HUD 위젯의 Presenter를 만든다. **준비는 두 단계**(UI_DESIGN 3장): `Prepare()`(창 시스템, 세션이 필요 없는 창 = 세이브 오류 창의 Bind)는 `GameInitializer`가 항상 부르고, `BindGame(game, presentation)`(HUD·탭바 Presenter, 탭 창과 스킬 창의 Bind, 페이드)은 시작에 성공했을 때만, 실패하면 대신 `ShowSaveError`. 세션이 필요 없는 새 창은 `Prepare` 쪽에 Bind한다(세이브 오류 창, 확인창). 뒤로가기는 `BackNavigator` 하나다: 입력 차단 중 무시 → 맨 위 창(`WindowManager.Back()`) → 창이 없으면 종료 확인창, 확인이면 종료(종료 저장은 `OnApplicationQuit`).
- `WindowManager` — 로드/스택/정렬(`UISortBand`)/뒤로가기/열린 창 Tick. 열기는 `windows.Open<SkillManageWindow>(new SkillManageArgs())`, 닫힘과 결과는 `await handle.Closed`. **스택은 [로드된 창: 구분 순, 같은 구분은 열린 순] + [로드 중인 창]**이라 스택 맨 위 = 화면 맨 위다(UI_DESIGN 6-4). `CloseBelow(UISortBand.System)`은 System 밑만 닫고, 로드 중인 창에는 로드가 끝날 때 적용한다. 테스트는 `WindowManagerTests`(가짜 로더 `FakeWindowLoader`로 로드 완료를 늦추거나 실패시킨다).
- **스택 방식(`WindowOptions.Stack`)**: `Overlay`(쌓임, 팝업)와 `Exclusive`(탭, 프리셋 `WindowOptions.Tab`). Exclusive 창은 **로드가 끝나 옵션을 아는 순간, 자기보다 먼저 열기를 요청한 창에만** `CloseBelow(System)`을 쓴다(창마다 요청 순번). 그래서 나중에 요청한 팝업은 새 탭 위에 남고, 새 탭의 로드가 실패하면 이전 탭이 그대로다(UI_DESIGN 10-5).
- 창 추가 순서: ① `UIWindow<TArgs>` View(구조는 `Options`로 코드에) + `TArgs : IWindowArgs<그 창>` ② View 인터페이스 + 순수 C# Presenter(구독은 `CompositeDisposable`) ③ 프리팹(Canvas 넣지 않음)을 `Assets/Data/UI/WindowRegistry.asset`에 등록 ④ `UIRoot`에 `Bind`.
- 창은 `Update`를 쓰지 않는다(숨겨도 돈다). 매 프레임 값은 Presenter의 `Tick()`. **Tick의 예외는 격리한다**(구조 점검 C4, 반응형 코어가 구독자 예외를 격리하는 것과 같은 규칙): `WindowManager.Tick`은 창마다, `UIRoot.Update`는 매 프레임 할 일(창, 입력 차단, 토스트, HUD: 준비할 때 만든 목록)마다 잡아 로그를 남기고 나머지를 돌린다. 예외를 낸 창은 닫지 않는다.
- `InputBlocker` — 참조 카운트 입력 차단. **코루틴 지역변수로 `using`하지 말 것**(끊기면 안 풀림, `FadeController` 참고).
- **토스트**(`Assets/Scripts/UI/Toast/`): `IToastService.Show(문장)`. 창이 아니라 UIRoot의 층 하나(`UISortBand.Toast` 4000, GraphicRaycaster 없음, 스택 밖). 규칙은 `ToastService`(한 번에 하나, 새 글이 바꾼다, 대기열 없음, 화면 시간), 모양과 보이는 시간은 `ToastView` 프리팹(`UIRoot.toastPrefab`). **명령이 실패하면 Presenter가 결과의 이유로 문장을 만들어 토스트로 알린다**(성공은 알리지 않는다). 숫자 뒤 조사가 바뀌지 않게 "Lv.N부터"처럼 쓴다.
- **확인창**(`Assets/Scripts/UI/Dialog/`): `bool ok = await dialogs.Confirm(new ConfirmArgs(제목, 본문, 확인 글, 취소 글))`. `ConfirmDialogWindow`(ModalPopup) + Presenter. `DialogService`가 창 결과를 bool로 바꾼다(확인만 true). 한 번에 하나(이미 떠 있으면 false + 경고). Presenter는 `IDialogService`를 받는다.
- **`UIButton`** — 화면 UI의 모든 버튼(그냥 `Button`을 쓰지 않는다, `UIButtonTests`가 UI 프리팹과 씬을 훑는다). `Button` 상속이라 기존 `Button`은 같은 컴포넌트의 스크립트만 바꾸면 설정·참조가 남는다. 규칙: 한 프레임에 UI 클릭 하나(`UIClickGate`), 받아들인 클릭은 `UIButtonEvents.Clicked`(정적 사건) → `UISoundPlayer`가 `UISoundSet`의 클립을 낸다(지금 클립 없음 = 조용), `Available = false`는 모양만 불가(클릭은 전달 → 실패 이유 토스트). 정말 눌리면 안 될 때만 `interactable`을 끈다. 새 버튼(코드로 만드는 것 포함)도 UIButton으로.
- **UI 상태 표시** — `UIRoot.Describe(UIDebugSnapshot)`(창 스택, 딤, 입력 차단 이유, 토스트의 읽기 전용 사본)를 개발자 도구가 그린다(아래 "개발자 도구").
- `SkillManageWindow`(View) + `SkillManagePresenter` + `SkillListItem`/`SkillSlotWidget` — 스킬 학습/슬롯 장착. 첫 이관 사례. (프리팹 파일명은 `SkillManagePopup.prefab` 그대로)
- `SaveErrorWindow` + `SaveErrorPresenter` + `SaveErrorArgs`(`Assets/Scripts/UI/SaveError/`, 프리팹 `Assets/UI/Prefabs/Panels/SaveErrorWindow.prefab`) — 시작을 멈췄다는 안내(UI_DESIGN 10-4). 첫 System 구분 창: 모달, 바깥 터치·뒤로가기·탭 전환으로 닫히지 않고, 버튼은 "게임 종료" 하나. 글은 Presenter가 만들고, 화면에 파일 경로를 내지 않는다(검사기 메시지는 그대로, 다른 예외는 형식 이름만).
- **씬의 HUD 위젯도 View + Presenter**(창이 아니라 `WindowManager`를 거치지 않는다): `PlayerHud`(HP·경험치·레벨·골드·보스전 남은 시간, Presenter `Assets/Scripts/UI/Hud/PlayerHudPresenter`), `BossChallengeButton`(보이기 = `BossChallengeAvailable`, 누르면 `RequestBossChallenge`), `StageAnnouncement`(스테이지 번호가 바뀌면 "Stage N", Presenter는 `Assets/Scripts/UI/Flow/`). `UIRoot.BindHudWidgets`(`BindGame` 안)가 만들고 수명을 갖는다. 위젯이 스스로 숨거나 게임 쪽을 직접 부르지 않는다. 단 값을 보이는 위젯은 Presenter가 켜기 전에는 `Awake`에서 숨는다(시작에 실패하면 Presenter가 없다). 탭바는 숨지 않고 모든 탭이 잠긴 모양으로 남는다(세이브 오류 창의 딤 밑). 매 프레임 값(보스 남은 시간)은 `UIRoot`가 HUD Presenter의 `Tick`을 부르고, 글자는 보이는 값이 바뀔 때만 만든다.
- `FadeController` — 흐름의 전환 시각(`EncounterDirector.Transition`)을 그리기만 한다(시작 0 → 가운데 1 → 끝 0). 전환 중에는 입력을 막는다.
- **그리는 순서:** 씬의 HUD Canvas에도 `UIRoot`가 시작할 때 정렬 구분을 넣는다: `StaticCanvas`(HUD, 보스 버튼, 스테이지 안내, 탭바) = Hud, `DynamicCanvas`(데미지 숫자) = Fx. 데미지 숫자가 HUD·탭바 아래로, 탭 내용(Window)은 HUD 위로 그려진다. 이 Canvas들의 루트 오브젝트는 `HudRoot`(옛 `UIManager` 오브젝트, `FadeController`도 여기 붙어 있다).

탭 (`Assets/Scripts/UI/Tabs/`, UI_DESIGN 10-5)
- **탭 = Exclusive 창.** `TabBar`(씬의 HUD 위젯, View: 버튼과 잠금·선택 표시만) + `TabBarPresenter`. 다른 탭을 누르면 연다(이전 탭은 Exclusive가 닫는다), 같은 탭을 다시 누르면 화면(System 밑)을 비운다, 뒤로가기는 맨 위 창부터. 지금 탭은 연 탭 창의 핸들로 따라온다(뒤로가기·실패도). 바꾸는 도중에 "탭 없음"이 끼지 않는다.
- **열림 = 창이 연결됨 그리고 게임 쪽에서 해금됨**(UI_DESIGN 10-6). `UIRoot.BindHudWidgets`가 탭 → `TabEntry`(여는 함수, 해금 상태와 조건, 레드닷) 표를 탭바 Presenter에만 넘긴다. 탭 창을 여는 길이 그것뿐이라 잠금을 우회할 수 없다. 표에 없는 탭(장비·동료·모험·상점)은 "준비 중". 탭 → 게임 콘텐츠(`GameContent`)의 짝은 UIRoot가 맺는다. 잠긴 탭을 누르면 조건을 토스트로 알리고, 열려 있던 탭이 잠기면 화면을 비운다.
- **해금은 게임 쪽 파생 상태 `GameSession.Unlocks`**(`ContentUnlocks`: `IsUnlocked(콘텐츠)`, `ConditionOf(콘텐츠)`). 조건은 엑셀 `ContentUnlockDatabase`(위 "데이터 아키텍처"). **저장하지 않는다**: 레벨·저장된 스테이지 번호에서 계산해서 세이브 형식이 그대로이고 교체·롤백에 저절로 맞는다(진행도가 내려가면 다시 잠긴다). "한 번 열리면 계속"인 조건이 생기면 저장된 사실로 더한다(세이브 버전이 먼저).
- **레드닷**: 조건은 게임 쪽 파생 상태(`PlayerStats.CanLevelUp`, `GameSession.CanBuyUpgrade` = `CheckUpgrade`와 같은 규칙, `PlayerStats.HasLearnableSkill`), 어느 버튼에 어느 조건을 묶을지는 `UIRoot`(캐릭터 탭 = 레벨업 또는 살 수 있는 업그레이드, 스킬 탭 = 배울 스킬). View는 점을 켜고 끄기만 한다(`SetBadge`, 프리팹의 `RedDot` 자식). 잠긴 탭에는 그리지 않는다. 따라가면 닿게: 스킬 탭 → "스킬 설정" 버튼 → 관리 창의 배울 수 있는 줄. 경로 문자열 트리는 쓰지 않는다.
- `CharacterTabWindow` + `CharacterTabPresenter`(옛 `StatUpgradePanel`, 프리팹 `CharacterTabWindow.prefab`): 레벨·경험치·레벨업, 업그레이드 목록(`UpgradeListItem`). "현재 → 다음"은 `PlayerStats.PreviewUpgrade(종류)`(실제 능력치와 같은 계산)로, 표시 문자열(HP·공격력 `NumberFormatUtility`, 공격 간격은 초당 횟수)은 Presenter가 만든다. 줄의 "살 수 있음"은 `GameSession.CheckUpgrade`(판정은 진행도 하나), 업그레이드·레벨업 버튼은 `Available`(모양만 불가)이라 눌렀을 때 실패 이유(`UpgradeResult`, `LevelUpResult`)가 토스트로 나온다.
- `SkillTabWindow` + `SkillTabPresenter`(옛 `SkillSlotBar`, 프리팹 `SkillTabWindow.prefab`): 장착 슬롯(`EquippedSlots`로 그림, 쿨다운은 `Tick`), 슬롯 탭 = `RequestSkillSlot`, 관리 버튼 = 스킬 관리 창.
- **탭 창 프리팹의 루트는 HUD의 탭 내용 영역(화면 아래 10.5~35% = `BottomUIRoot` 0~0.35 × `TabContent` 0.3~1)에 맞춰 놓는다.** 같은 하단 UI 비율이 `BottomUIRoot`, 탭 창 프리팹, `PlayAreaBounds.bottomUiScreenRatio` 세 곳에 있다(`docs/TODO.md` "UI"). 하단 비율을 바꾸면 셋 다 고칠 것.
- **업그레이드 스탯을 더하려면** `IUpgradeStat` 구현(단계 = 세이브의 어느 칸, 비용 공식)과 `PlayerStats` 등록만으로는 안 된다: 세이브 필드(형식 변경, 아래 "저장 시스템" ⚠️), `PlayerStats.ComputeCombatStats`(효과), 필요하면 `PlayerCombatStats` 필드, `CharacterTabPresenter.FormatStat`(표시), 캐릭터 탭 프리팹의 `upgrades` 목록까지 같이 고친다.

## 이벤트 버스

**전투 → 연출·보상은 정적 버스가 아니라 월드의 사건(`CombatWorld.Events`, 위 "전투원 모델")이다.** 예전의 `GlobalCombatEvents`(정적 버스, 호스트가 발행)는 5-A에서 지웠다. 드라이버가 배달하므로 "풀에서 나오는 몬스터까지 참조를 넘기기 어렵다"는 정적의 이유가 없어졌다.
흐름의 상태와 사건(스테이지, 보스 도전 가능, 입장)도 정적 버스가 아니라 `EncounterDirector`의 반응형 값이다. 예전의 `GlobalGameEvents`(보스 처치 → 클리어 → 전환으로 이어지던 정적 사건 사슬, `OnGameStarted`)는 4-A에서 지웠다.

남은 정적 사건은 버튼 클릭 → 소리의 `UIButtonEvents`(`Assets/Scripts/UI/Core/`) 하나다(버튼은 프리팹·View가 만들어 재생기를 넘길 길이 없다, UI_DESIGN 5-3의 예외). 밖으로 내는 사건만 정적으로 두고, 정적으로 서비스를 찾는 길은 만들지 않는다. 플레이를 시작할 때 구독자를 비운다(`ResetSubscribers`).

## 저장 시스템

- **`PlayerSaveData`(최상위, `Assets/Scripts/Game/Save/PlayerSaveData.cs`)와 `PlayerStatsSaveData`(`PlayerStats` 전용 슬라이스)로 분리돼 있음.** `PlayerSaveData`는 `{ stats: PlayerStatsSaveData, gold, currentStageNumber }` 형태 — 저장 파일 전체에 대응. `PlayerStatsSaveData`는 레벨/경험치/업그레이드 횟수/학습 스킬/장착 슬롯처럼 `PlayerStats`가 실제로 읽고 쓰는 것만 담음. 골드/스테이지 번호는 `PlayerStats`가 전혀 쓰지 않는 데이터라(`Game`이 진행도와 함께 다룬다) 같은 클래스에 두면 안 된다고 판단해서 분리함.
- **진행도의 단일 소유자는 `GameSession`(`Assets/Scripts/Game/Progress/GameSession.cs`).** 스탯(`PlayerStats`), 골드(`GoldWallet`), 저장된 스테이지 번호(상태 `CurrentStageNumber`)를 한 객체가 갖는다. 진행도에서 계산되는 규칙과 바깥의 명령도 여기 있다: 업그레이드 판정 `CheckUpgrade`/`TryUpgrade`, 레벨업·스킬 학습·장착 명령, 레드닷 조건 `CanBuyUpgrade`, 해금 `Unlocks`(저장하지 않는 파생 상태), 보상 `GrantReward`(internal: 처치 보상과 개발자 도구, 0 이상의 유한한 값만. 골드가 무한대가 되면 저장 검사가 매번 거부해서 진행도가 저장되지 않기 때문). 골드는 읽기 상태 `Gold`로 낸다(`GoldWallet`은 internal). 생성자는 스킬 표와 해금 조건 표도 받는다(`GameData`가 넘긴다). 데이터가 바뀌면(튜닝 덮어쓰기) `RecomputeFromData`. 저장되는 것은 세션, 저장되지 않는 전투 상태(현재 HP, 쿨다운, 전투 단계)는 전투원(`Combatant`, 플레이어는 `PlayerCombat`)이 갖는다.
- **생성 순서는 `GameInitializer.Start()`(`Assets/Scripts/App/GameInitializer.cs`, `[DefaultExecutionOrder(-1000)]`) 한 곳.** `UIRoot.Prepare()`(창 시스템, 항상) → `GameDataAssets.Prepare`(데이터 한 벌, 빠진 표는 콘솔 에러) → 저장소를 만들고 `ISaveStorage.Load()`(예외면 세이브 오류 창, 중단) → `Game.TryCreate(데이터, 세이브, 옵션)`(진행도 `GameSession` + `Apply`, 저장된 스테이지가 데이터에 없으면 세이브 오류 창, 중단) → `BattleView.Bind` → `CombatEffectManager.Bind` → `CameraRig.Bind` → 배경 → `UIRoot.BindGame(game, presentation)` → `GameRunner.Run(game, 저장소)` → `game.Begin()`. `GameInitializer.Game`은 시작에 성공해야 생긴다. 참조·데이터 누락은 개발 오류라 창 없이 콘솔 에러만. **빌드는 같은 검사로 미리 막는다:** 씬 구성 검사(`SceneCompositionCheck`, 빌드되는 씬마다 `IProcessSceneWithReport`)가 `GameInitializer.CollectCompositionErrors`(조립 지점·실행기·UI의 참조, 전투 연출의 필수 참조(`CombatEffectManager.CollectReferenceErrors`: 데미지 숫자·타격 파티클 프리팹과 그 컴포넌트, 데미지 숫자 Canvas. 선택 참조(플레이어 피격 파티클, 보상 드랍, 동전·상자 그림)는 대체해서 그리고 시작할 때 경고 한 줄, 구조 점검 C8), 창 목록 `WindowRegistry`에 UI 어셈블리의 모든 창 형식이 하나씩)와 씬의 `gameData`가 그 하나뿐인 데이터 한 벌인지를 보고, 데이터 한 벌의 연결과 내용은 `GameDataValidator`가 본다. 모든 구독이 연결된 뒤에 흐름을 시작하므로 처음 값(스테이지 번호, 플레이어 등장)이 그대로 전달된다. 씬의 참조(데이터 에셋, 실행기, 배경, UI, 이펙트, 풀, 바닥 높이, 카메라)는 `GameInitializer`에 있다. Awake가 아니라 Start인 이유: 다른 객체들의 Awake(자기 초기화, `PlayAreaBounds` 계산)가 끝난 뒤 연결해야 하기 때문 — "Awake = 자기 자신, Start = 다른 객체와 연결".
- **저장 데이터 변환은 `GameSession.Apply(PlayerSaveData)` / `GameSession.ToSaveData()` 두 곳뿐**(둘 다 internal: 바깥은 `Game.LoadSnapshot`과 `Game.CreateSaveData`). `Apply`는 객체를 새로 만들지 않고 값만 덮어쓴다(세션/Stats/Wallet을 참조하는 쪽이 옛 객체를 붙잡지 않게). **경계에서 복사한다**(12절 D49): `Apply`는 받은 데이터를 복사해 쥐고, `ToSaveData`는 사본을 준다(넘긴 쪽이 나중에 고치거나 비동기 저장이 쓰는 동안 진행도가 바뀌어도 섞이지 않는다). 세이브 로드와 이후 서버 롤백(`docs/SERVER_DESIGN.md`)이 같은 경로를 쓴다.
- **실행 중 진행도 교체는 `Game.LoadSnapshot(스냅샷)`** — 저장과 같은 검사 → 그 스테이지의 재시작을 디렉터에 받아 둔 뒤(받지 못하면 바꾸지 않음) JSON 복사본을 `Apply` → 다음 고정 단계에 전환, 가운데에서 입장(저장). 진행도는 반응형이라 `Apply`가 값만 덮어쓰면 구독하는 쪽(플레이어 전투원 능력치·장착 스킬, HUD, 캐릭터 탭, 스킬 슬롯 바)이 따라온다(예전의 "다시 읽어라" 사건 `OnReloaded`는 4-B에서 없앴다). **진행도에서 읽은 값을 쓰는 새 코드는 상태를 구독할 것**(`.Value`를 복사해 두면 교체 뒤 옛 값이 남는다).
- **진행도 모델은 반응형이다**(`docs/COMBAT_ARCHITECTURE.md` 10-10). `PlayerStats`: 상태 `Level`, `Exp`, `UpgradeLevel(종류)`, `LearnedSkills`, `EquippedSlots`, 파생 상태 `RequiredExp`, `CanLevelUp`, `IsMaxLevel`, `CombatStats`(최대 HP, 공격력, 공격 간격), 사건 `LevelReached`, `Upgraded`, `SkillLearned`, `SkillEquipChanged`(저장 계기). `GoldWallet.Gold`도 상태다. 주인은 저장 데이터(DTO)를 먼저 다 바꾸고 상태를 알린다. 파생 상태(`DerivedProperty<T>`)는 DTO에서 계산해서 교체 도중의 조합(새 레벨 + 옛 업그레이드)이 보이지 않는다. 한 상태의 구독 콜백에서 다른 상태의 `.Value`를 읽으면 `Apply` 도중에는 아직 옛 값일 수 있다(같은 프레임 안이라 화면에는 마지막 값이 그려진다). 계산이 필요하면 파생 상태로 만든다.
- **저장 백엔드는 `ISaveStorage`로 추상화**(`Assets/Scripts/App/Save/ISaveStorage.cs`, 최상위 `PlayerSaveData` 기준). `LocalFileSaveStorage`가 현재 구현체(JSON을 `Application.persistentDataPath/player_save.json`에 입출력). **저장소는 조립 지점(`GameInitializer.Start`)이 만들어 `GameRunner.Run(game, storage)`에 넘긴다** — 나중에 서버 저장으로 바꿀 때 `ServerSaveStorage : ISaveStorage`를 새로 만들고 그 한 줄만 바꾼다. 정적 스위치(옛 `SaveStorageProvider.Current`, "정적 조회 없음" D46의 마지막 예외)는 구조 점검 B에서 없앴다. 에디터 메뉴 `IdleGame/Reset Save Data`는 로컬 파일 저장소를 직접 만든다. `Load()`는 동기(`GameInitializer.Start()`에서 즉시 써야 해서), `Save()`는 `IEnumerator`(코루틴) — 호출부가 기다리지 않는 fire-and-forget이라 서버 지연을 흡수할 수 있게 미리 비동기 모양으로 잡아둔 것.
- **손상된 세이브는 새 데이터로 대신하지 않는다.** `Load()`는 파일이 없을 때만 신규 데이터를 주고, 파일이 있는데 온전히 읽을 수 없으면 예외를 던진다. **원본은 없는데 직전 정상본(`.bak`)이 있을 때**(교체 도중 끊김)와 **더 새 형식의 세이브**도 예외다. `GameInitializer`가 잡아서 세션 없이 중단하므로 종료 저장을 포함한 어떤 저장도 원본을 건드리지 않는다. 새 저장소 구현체도 이 규칙을 지킬 것. 사용자에게는 세이브 오류 창(System 구분, 닫히지 않음, "게임 종료"만)으로 "진행도는 바꾸지 않았다"를 알린다. 내용이 손상이면 예외를 `InvalidDataException`(경로 없는 메시지)으로 던질 것 — 창은 그 메시지만 그대로 보이고 다른 예외는 형식 이름만 보인다. `.bak`은 남지만 그것으로 되돌리거나 새로 시작하는 수단은 아직 없다(`docs/TODO.md` "저장").
- **형식은 `PlayerSaveFormat`(`Assets/Scripts/Game/Save/PlayerSaveFormat.cs`) 한 곳**(`docs/SERVER_DESIGN.md` 8-8). 세이브 파일, 개발 도구 백업, `Game.LoadSnapshot`이 모두 지난다. 읽기: JSON 해석 → 버전(`saveVersion`, **없으면 1**: 버전이 생기기 전의 모든 세이브) → 이 게임보다 크면 `TooNew`(모양보다 먼저 본다, 옛 앱이 새 형식을 덮어쓰지 않게) → 그 버전의 모양 검사 → 한 단계씩 현재 버전으로 변환(지금은 v1뿐이라 없음) → 객체. 쓰기(`TrySerialize`): 현재 버전을 적고 읽기와 같은 검사를 통과한 값만(`NaN` 등이면 에러 로그 후 기존 파일 유지, 넘긴 객체는 바꾸지 않는다).
- **모양 검사는 `SaveDataValidator`(같은 폴더, `internal`) 버전마다.** `JsonUtility`는 없는 필드를 기본값으로 채워 변환 후에는 손상을 알 수 없어서, 변환 전에 `JObject`로 필수 키/타입/하한/슬롯 길이/중복 키를 본다. 상한은 보지 않는다(데이터가 줄었을 때 정상 세이브를 막지 않게).
- **쓰기는 원자적이다(`AtomicFile`, 같은 폴더).** `.tmp`에 다 쓰고 디스크까지 내림(`Flush(true)`) → 원본을 `.bak`으로 **복사** → `.tmp`로 원본을 바꿈(`File.Replace`). 옮기지 않고 복사하는 이유는 Mono의 `File.Replace`가 백업 이름을 받으면 유닉스에서 이름 바꾸기를 두 번 해서 그 사이에 원본 이름이 비기 때문이다. 읽는 쪽은 `.tmp`를 보지 않는다. `Delete()`(에디터 메뉴 `IdleGame/Reset Save Data`)는 원본·`.bak`·`.tmp`를 다 지운다(`.bak`이 남으면 다음 시작이 멈춘다). **Android(IL2CPP)에서 교체가 원자적인지는 아직 기기에서 확인하지 않았다.** 서버 상태 캐시와 가짜 서버 DB(4차 3단계)도 같은 도우미를 쓴다.
- **`PlayerStats`·`Game`은 `ISaveStorage`를 모름.** 순수 클래스라 코루틴을 못 돌린다. 세션의 명령(`TryLevelUp`/`TryUpgrade`/`LearnSkill`/`EquipSkill`/`UnequipSkill`, 안에서 `PlayerStats`의 internal 함수를 부른다)은 데이터와 상태만 바꾸고 사건(`LevelReached`/`Upgraded`/`SkillLearned`/`SkillEquipChanged`)을 낸다. **`Game`이 이 사건들과 흐름의 `StageEntered`를 구독해서 "저장할 때"를 정하고 `SaveRequested`를 낸다**(저장 계기는 게임 규칙이라 게임 계층에). 저장소에 쓰는 것(코루틴)은 앱 쪽 `GameRunner`다.
- **저장은 `GameRunner.SaveGame()` 한 곳에서 `game.CreateSaveData()`(= `session.ToSaveData()`의 사본)를 저장.** 스테이지 번호는 `Game`이 흐름의 `StageEntered`를 받아 세션에 반영해 둔다. 업그레이드/스킬학습/스킬장착/스테이지전환 등 저장이 일어나는 모든 경로가 `SaveRequested` → 이 메서드 하나로 모인다.
- **재화는 `GameNumber`(`Assets/Scripts/Core/Economy/GameNumber.cs`, 내부 `double`).** 골드, 업그레이드 비용, 몬스터 처치 보상. 저장 DTO(`PlayerSaveData.gold`)는 `double`, 데이터 테이블(`MonsterData.goldReward`)은 `int` 그대로 — 구조체를 직렬화 대상에 넣지 않는다(직렬화 함정). 예전 세이브의 정수 `gold`는 `double` 필드로 그대로 읽힌다(확인함).
- ⚠️ **`PlayerSaveData`/`PlayerStatsSaveData`의 필드나 슬롯 수를 바꾸려면 형식 버전을 올린다** — 그냥 바꾸면 ScriptableObject `.asset`의 "직렬화 함정"과 같은 종류로 깨진다(`JsonUtility`도 필드 이름으로 매칭): 검사 대상 필드의 이름이나 슬롯 수를 바꾸면 기존 세이브가 **손상으로 차단되고**, 새로 추가한 필드는 검사되지 않아 **조용히 기본값으로 채워진다.** 순서: `PlayerSaveFormat.CurrentVersion`을 올리고, `Upgrade`에 (이전 → 새) 변환(순수 함수, 옛 세이브 원문 → 결과 테스트)을, `SaveDataValidator.FindError`에 새 버전의 검사를 더한다. 새 필드는 그 버전부터 필수다. 손으로 세이브 파일을 고치지 않는다.
- **`OnApplicationQuit`/`OnApplicationPause(true)`는 `SaveGameImmediate()`로 동기 처리.** `StartCoroutine`으로 예약하면 앱이 곧 종료/일시정지돼서 코루틴이 실행될 프레임을 못 받을 수 있어, 이 두 경로만 `IEnumerator.MoveNext()`를 끝까지 직접 돌려서 저장이 확실히 끝나게 함. (로컬 저장 기준 안전 — 서버 구현체로 바뀌면 응답을 못 기다리고 끊길 수 있는데, 그건 그때 "종료 직전 저장을 어떻게 보장할지" product 차원에서 다시 봐야 함.)
- **자동저장 체크포인트**: 종료/일시정지, 스테이지 입장(전환 가운데, 게임 시작 제외), 레벨업(4-B, D30), 업그레이드, 스킬 학습/장착. 경험치 획득은 저장하지 않는다(처치마다 저장하면 잦다. 위 계기에서 같이 저장된다). 주기적(타이머) 자동저장은 의도적으로 안 둠.
- **스테이지 중간 진행도(인카운터 진행 수)는 저장 안 함** — 의도된 범위 제한. 저장된 스테이지 번호로 복귀하면 그 스테이지를 처음부터(인카운터 1부터) 다시 시작한다. 전투 중 HP/몬스터 상태까지 직렬화하려면 전투원/스포너 상태까지 손대야 해서 범위 밖으로 뺌.
- 세이브 파일 경로: `C:\Users\<user>\AppData\LocalLow\DefaultCompany\IdleGameProtoType\player_save.json`
- **에디터 검증용 세이브 프로필**(`SaveProfile`, `Assets/Scripts/App/Save/SaveProfile.cs`): 에디터에서만 켤 수 있고, 켜면 세이브 폴더가 `persistentDataPath/profiles/<이름>/`로 바뀐다(형식과 저장 코드는 같음). 값은 `SessionState`라 에디터를 끄면 기본으로 돌아오고, 플레이 중에는 바꿀 수 없다. 메뉴는 `IdleGame/Save Profile/...`, `IdleGame/Reset Save Data`는 지금 켜진 프로필의 세이브를 지운다. 빌드에는 프로필 코드가 없어서 항상 기본 경로를 쓴다.

## 개발자 도구 (`docs/DEV_TOOLS.md`)

- **에디터와 개발 빌드에만 있다.** 어셈블리 `IdleGameProtoType.DevTools`(`Assets/Scripts/DevTools/`)의 define constraint가 `UNITY_EDITOR || DEVELOPMENT_BUILD`라 릴리스 빌드에서는 컴파일되지 않는다. 게임 코드는 도구를 모른다(도구가 `GameInitializer.Initialized`에 붙는다). **게임 어셈블리에서 DevTools를 참조하지 말 것**(릴리스 빌드가 깨진다).
- 화면 오른쪽 위(골드 아래)의 `DEV` 버튼 또는 에디터의 `` ` `` 키로 연다. 패널은 IMGUI다(에셋을 가질 수 없어서 "새 팝업은 UIWindow" 규칙의 예외). 열려 있는 동안 게임 UI 입력은 `InputBlocker`로 막는다.
- 명령: 스테이지 이동·처음부터·보스 도전(버튼과 같은 명령이라 도전 가능할 때만, D27), 골드 x10·경험치 +1레벨분, 레벨 지정, 백업·복원·새로 시작, 배속 x1~x10, 판정 몸 표시, UI 상태 표시(창 스택·딤·입력 차단 이유·토스트, `UIStateOverlay`가 `UIRoot.Describe`의 사본을 그린다, DEV_TOOLS T8). 스테이지 명령은 흐름(`EncounterDirector`)의 명령을 그대로 부른다. 코드에서는 `DevTools.Commands`(Claude가 플레이 중 `script eval`로 쓸 수 있다).
- **개발 도구 전용 게임 API를 만들지 않는다.** 더하는 명령은 보상 경로(`GameSession.GrantReward`, 처치 보상과 같은 함수라 같은 검사를 받는다), 통째로 바꾸는 명령은 `Game.LoadSnapshot` 하나를 지난다. 보상 경로는 internal이라(UI가 골드를 만들 수 없게) Game 어셈블리가 DevTools에 친구 접근(`InternalsVisibleTo`, `Assets/Scripts/Game/AssemblyInfo.cs`)을 준다. **도구가 쓰는 Game internal은 `GrantReward` 하나다**: `ArchitectureTests`가 DevTools 어셈블리의 IL(람다 포함)을 읽어 확인한다. 그래서 4차의 서버 상태 적용 함수도 도구에서 부르지 않는다(서버 쪽 일은 FakeServer의 관리 명령, `docs/SERVER_DESIGN.md` 8-10). 도구가 다른 internal이 필요해지면 먼저 정식 기능(공개 명령)이 될 수 있는지 본다. 덮어쓰기 전에는 `<세이브 폴더>/dev_backups/`에 자동 백업하고, 백업이 실패하면 덮어쓰지 않는다. 도구는 `GameInitializer.Initialized`에서 `Game`, `BattleView`, `UIRoot`, `PlayArea`를 받는다.

## 작업 시 주의사항

- **테스트는 작성해도 된다**(2026-11-23 합의 변경. 전에는 새 테스트를 만들지 않기로 했다). 반복해서 쓸 검증은 테스트로 `Assets/Tests/EditMode/`에 둔다. 테스트가 GameObject에 붙일 MonoBehaviour(가짜 창 등)는 `Assets/Tests/Support/`(어셈블리 `IdleGameProtoType.TestSupport`)에 둔다 — EditMode 어셈블리는 에디터 전용이라 그 안의 MonoBehaviour는 "editor script"로 거부된다. 지금 수치에서 통과하는지가 아니라 불변식과 극단값을 확인한다(예: `docs/COMBAT_ARCHITECTURE.md` 5절). 일회성 측정 스크립트는 저장소에 넣지 않고 쓰고 지운다. 실패하던 `AddExp` 테스트 2개는 4-B에서 지금 규칙(수동 레벨업)으로 고쳐 써서 지금은 모두 통과한다.
- **`git commit`은 사용자가 그 턴에 명시적으로 지시했을 때만.**
- 일부 `.cs` 파일은 CP949(EUC-KR) 인코딩 — UTF-8로 Edit/Write하면 한글 주석이 깨질 수 있으니 주의. (직접 새로 작성하는 파일은 UTF-8로 써도 무방, 기존 CP949 파일을 수정할 때만 주의)
- IData 구현 클래스의 필드/프로퍼티를 리네임하는 작업은 반드시 위 "직렬화 함정" 섹션을 먼저 확인하고, `.asset` 데이터와의 정합성을 같이 맞출 것.

## 외부 도구: Unity 에디터 조작

에디터 조작은 **일의 종류로 나눈다**(2026-11-25 정함). **사용자에게 에디터를 닫아 달라고 하지 않는다.** 기계별 경로(에디터 설치 위치, 사본 위치)는 이 파일이 아니라 Claude memory에 있다.

| 일 | 어디서 |
|---|---|
| 코드를 고친 뒤 컴파일 확인, C# 실행, 콘솔 보기, 씬·에셋 편집 | 사용자가 켜 둔 에디터(1). 꺼져 있으면 사본 에디터(2)에서 컴파일하고, 씬·에셋 편집은 원본 배치 모드(3) |
| 테스트, 플레이 시나리오, 긴 측정, Android 빌드 | 검증용 사본 프로젝트의 Claude 전용 에디터(2). 시작 전 `Tools/VerifyCopy.ps1 -Action Sync` |
| 화면을 봐야 하는 확인 | Android 기기(4). 에디터 화면이 꼭 필요하면 사용자 에디터에서 플레이(1의 세이브 보호 규칙) |

이유: 켜 둔 에디터는 빠르지만(명령 0.2~0.6초, 컴파일 수 초) 사용자의 것이다. 플레이 모드·테스트·빌드는 사용자 작업을 끊고, 테스트의 무한 반복은 사용자 에디터를 멈춘다. 예전에는 그런 일마다 사용자가 에디터를 닫고 원본에서 배치 모드를 돌렸다(실행마다 시작 1~2분, 화면 없음). 사본은 프로젝트 폴더가 달라 잠금이 겹치지 않고, 상주 에디터라 시작 비용이 한 번뿐이다. 다른 방법과 비교해 정했다(2026-11-25): 링크 사본(ParrelSync처럼 `Assets`를 공유)은 사본의 쓰기(임시 검증 스크립트, 플레이 중 바뀌는 에셋)가 원본에 들어가고, git worktree는 커밋 전 코드를 담지 못한다(커밋은 지시가 있을 때만).

1. **실행 중인 에디터에 연결: Unity CLI + Pipeline 패키지** — 사용자가 에디터를 켜 두었고 프로젝트에 `com.unity.pipeline`이 있으면 `unity status`로 연결을 확인하고 `unity command ...`(플레이 모드, C# 실행, 콘솔, 스크린샷)로 실시간 조작한다. **셸을 쓸 수 있으면 MCP보다 CLI를 우선한다**(CLI가 더 많은 기능을 쓴다). 사용법은 `unity-cli` 스킬. **현재 상태: `com.unity.pipeline` 1.0.1 설치됨, 회사 PC에서 켜 둔 에디터 연결 확인**(`unity status`, `script eval`, `console`, `capture editor_window`, `recompile` 동작. Claude 데스크톱 앱의 MSIX 샌드박스에서도 됨). 사본 에디터가 함께 떠 있을 수 있으므로 **모든 명령에 `--project-path <원본>`을 붙인다.**
   - **사용자 세이브 보호(필수):** 켜 둔 에디터는 사용자의 진짜 세이브를 쓴다. 플레이 모드에 들어가기 전에 항상 `SaveProfile.SetActive(SaveProfile.VerificationProfile)`(`claude` 프로필)을 켜고, 진입 후 콘솔에 `[Save] 검증용 프로필 'claude' 사용 중` 경고가 있는지 확인한 뒤 검증한다. 경고가 없으면 즉시 플레이를 끝낸다. 검증이 끝나면 플레이를 나와서 `SaveProfile.SetActive(null)`로 되돌린다.
   - **열린 씬이 MainScene이 아닐 수 있다**(빈 새 씬이 열려 있던 적 있음). 사용자가 연 씬을 바꾸지 말고 `EditorSceneManager.playModeStartScene`에 MainScene을 넣고 플레이한 뒤 `null`로 되돌린다.
   - **자동 반복 측정:** 플레이를 여러 번 돌릴 때는 임시 `[InitializeOnLoad]` 러너가 `SessionState`의 실행 목록을 하나씩 꺼내 플레이하고, 런타임 쪽 임시 스크립트(`#if UNITY_EDITOR`, `RuntimeInitializeOnLoadMethod`)가 `Time.captureDeltaTime`으로 프레임을 고정해 결과를 쓰고 플레이를 끝낸다. 결과와 큐 파일은 `Library/_verify/`처럼 `Temp/` 밖에 둔다(에디터를 닫으면 `Temp/`가 통째로 지워진다). 배치 모드에서는 러너를 `-executeMethod`로 시작하고 큐가 끝나면 `EditorApplication.Exit`로 종료한다(2·3단계 검증에 씀). 전투 고정 타임스텝 검증에 쓴 것이 이 방식이다(스크립트는 지웠다). 플레이 중에는 스크립트를 고치지 않는다(재컴파일이 측정 사이에 끼어든다).
   - **테스트는 에디터의 메인 스레드에서 돈다.** 새 테스트나 테스트하는 코드에 무한 반복이 있으면 그 에디터 전체가 멈추고, 프로세스를 끝내는 것 말고는 풀 수 없다(2026-11-24에 `ActionRunner` 버그로 한 번 겪었다). 그래서 테스트는 사용자 에디터가 아니라 사본 에디터(2)에서 돌린다. 사용자 에디터를 강제 종료할 때는 먼저 사용자 승인을 받는다.
   - **플레이/빌드 후 정리:** TMP 동적 폰트(`Assets/Fonts/MalgunGothic SDF.asset`)가 플레이 중 채운 글자로 바뀌고, Android 빌드 후 `ProjectSettings/UnityConnectSettings.asset`의 `m_Enabled`가 1이 된다. 플레이하면 `persistentDataPath/Unity/`(분석 캐시)도 생긴다. 셋 다 되돌리거나 지운다.
   - **빌드는 사본(2)에서 한다.** 켜 둔 에디터에서도 `unity command build run`으로 되지만 빌드하는 몇 분 동안 사용자 에디터가 묶인다.
2. **검증용 사본 프로젝트 + Claude 전용 상주 에디터** — 테스트, 플레이 시나리오, 긴 측정, 빌드. 개발자 도구를 이 방식으로 검증했다(2026-11-25).
   - **위치:** 프로젝트 옆 폴더(회사 PC는 `..\IdleGameProtoType_verify`). git 저장소가 아니라 원본의 복사본이다.
   - **동기화는 `Tools/VerifyCopy.ps1` 하나로만 한다**(원본 → 사본 한 방향). `powershell -NoProfile -ExecutionPolicy Bypass -File Tools/VerifyCopy.ps1 -Action <Sync|Check|Clean>`. 사본 경로는 원본 옆 `<원본 폴더 이름>_verify`로 계산한다.
     - `Sync`: `Assets`, `Packages`, `ProjectSettings`, `DataTables`(엑셀 원본과 JSON. 사본에서 변환을 돌려 원본과 비교할 수 있게)를 미러 복사(엑셀 잠금 파일 `~$…`은 뺀다) → 사본 에디터가 떠 있으면 새로 읽고 컴파일 → 원본과 파일 내용(SHA-256) 비교. **종료 코드 0일 때만 검증을 시작한다**(1 다름, 2 실행 실패, 3 사본 컴파일 실패). 약 40초(에디터 새로 읽기 포함).
     - `Check`: 비교만(약 2초). **검증 결과를 보고하기 전에** 돌려 검증하는 동안 원본이 바뀌지 않았는지 보고, 보고에 출력의 지문(`사본 = 원본 (파일 N개, 지문 …)`)을 적는다. 다르면 무엇이 다른지 보고 판단한다(사본에서 플레이하면 TMP 동적 폰트 에셋이 바뀔 수 있다).
     - 사본에서 고친 것은 다음 동기화 때 사라진다. **씬·에셋·코드 수정은 원본에서만 한다.**
     - **임시 검증 스크립트(시나리오, 러너)는 사본의 `Assets/_ClaudeVerify/`에 둔다**(에디터 스크립트는 그 안의 `Editor/`). 이 폴더와 `.meta`는 복사·삭제·비교에서 빠져 동기화해도 남는다. 원본에는 넣지 않고, 다 쓰면 지운다.
   - **만들 때:** 원본 `Library`를 복사하면 가져오기를 건너뛴다. `Bee`(Android 빌드 캐시, 약 6.7GB), `Pipeline`, `_verify`, **`ilpp.pid`, `*-lock`은 빼고** 복사한다. 2026-11-25에 `ilpp.pid`까지 복사했더니 사본 에디터가 시작하면서 사용자 에디터의 IL 후처리 프로세스를 "남은 프로세스"로 보고 종료시켰다(사용자 에디터는 다음 컴파일 때 다시 띄우므로 문제는 없었다). 만든 뒤 `Sync`가 0을 내는지 확인한다.
   - **에디터:** `Unity.exe -batchmode -projectPath <사본> -logFile <사본>\Logs\resident_editor.log`(`-quit` 없음 → 상주)를 백그라운드로 띄우고 `unity status --until-ready --project-path <사본>`. 이후 **모든 명령에 `--project-path <사본>`**.
     - 컴파일 `unity recompile`, 테스트 `unity command test run --mode editor`, 플레이 `unity command editor.playmode start|stop`, C# `unity command script eval`.
     - 빌드 `unity command build run --target Android --output-path Builds/<이름>.apk --options '["Development"]' --confirm true` 후 `unity command build status`. 사본에는 `Bee` 캐시가 없어 첫 빌드는 처음부터 한다.
     - 창 없는 에디터는 파일 변경을 스스로 보지 않는다. `Sync`가 새로 읽기와 컴파일까지 하므로, `_ClaudeVerify`의 파일을 고친 뒤에도 `Sync`를 다시 돌린다.
   - **세이브:** `persistentDataPath`가 원본과 같다(회사·제품 이름이 같다). 사본에서도 플레이 전에 `claude` 프로필을 켜고 경고를 확인한다(1의 세이브 보호 규칙 그대로).
   - **수명과 크기:** 사본 에디터(메모리 약 0.9GB)는 Claude의 것이라 사용자 승인 없이 끌 수 있다. 검증이 이어지는 동안은 켜 두고, 그날 검증이 끝나거나 한동안 검증할 일이 없으면 끄고(`unity close <사본>`) `Clean`을 돌린다. `Clean`은 빌드 캐시(`Library/Bee`, Android 빌드 뒤 약 6GB)와 가장 최근 APK가 아닌 빌드 결과(기호 폴더 약 0.6GB 포함)를 지운다. 사본은 빌드 직후 약 9GB, `Clean` 뒤 약 2GB. 대가는 다음 빌드가 처음부터(약 8분)인 것과 다음 시작 때 스크립트 전체 재컴파일이다. 사본 폴더째 지워도 된다(다시 만들면 된다).
3. **원본 배치 모드(사용자 에디터가 꺼져 있을 때만)** — `Unity.exe`를 창 없이 띄워 일을 시키고 종료한다. 씬·에셋 편집처럼 원본에서 해야 하는 일에 쓴다. 0단계(GameSession/GameInitializer)를 이 방식으로 구현·검증했다.
   - **실행 전:** 사용자가 이 프로젝트를 에디터로 열고 있으면 실행할 수 없다(프로젝트 잠금, `Temp/UnityLockfile`). Unity 프로세스가 없는지 먼저 확인.
   - **컴파일 + 임의 작업:** `Unity.exe -batchmode -quit -projectPath <프로젝트> -executeMethod <클래스.메서드> -logFile <로그>`. 로그에서 `error CS`, `Exception`, `Exiting batchmode successfully now!`를 확인. 한 번에 1~2분 걸린다.
   - **테스트:** `-runTests -testPlatform EditMode -testResults <xml>` (`-quit`를 붙이지 않는다).
   - **씬 편집/확인:** `Assets/Editor/`에 임시 에디터 스크립트를 만들어 `-executeMethod`로 실행하고, 끝나면 스크립트와 `.meta`를 반드시 지운다. 씬 참조 연결은 `SerializedObject`로 한다(씬 YAML 직접 편집 금지).
   - **플레이 모드 확인:** `[InitializeOnLoad]` 임시 스크립트에서 `EditorApplication.EnterPlaymode()/ExitPlaymode()/Exit()`를 쓴다. 플레이 진입 시 도메인 리로드로 정적 변수가 초기화되므로 단계는 `SessionState`에 저장한다. 사용자 세이브(`player_save.json`)가 이미 있으면 덮어쓰지 않도록 중단하고, 확인용으로 만든 세이브는 끝나고 지운다.
   - **실행 후 정리(알려진 부작용):** `git status`로 의도치 않은 변경을 확인할 것.
     - `BackgroundFitter`가 `[ExecuteAlways]`라 배치 모드에서 씬을 저장하면 배경 오브젝트의 `m_LocalScale`이 화면 비율에 맞춰 바뀐다 → 되돌린다.
     - 테스트 실행은 `persistentDataPath`(`LocalLow/DefaultCompany/IdleGameProtoType/`)에 `TestResults.xml`과 `Unity/` 폴더를 남긴다 → 지운다.
     - 로그의 `UnityEditor.Search.SearchDatabase` `ArgumentOutOfRangeException`은 배치 모드 에디터 내부 예외로 프로젝트 코드와 무관하다.
   - 한계: 화면을 볼 수 없다. UI가 제대로 보이는지는 사용자 확인이 필요하다.
4. **Android 실기기 (adb)** — 최종 확인은 Android 빌드를 실기기에 설치해서 한다. 개발 빌드(`Development`)에는 개발자 도구가 들어 있다(아래 "개발자 도구").
   - **adb는 PC 전체에서 한 버전만 쓴다.** adb 서버는 PC에 하나(포트 5037)이고, 버전이 다른 adb가 명령을 보내면 서버를 끄고 자기 버전으로 다시 띄운다. 그래서 다른 프로젝트(liveeye_kr 웹 개발)와 같은 PC에서 쓰면 서로의 서버를 꺼 버린다. 기준은 **Unity에 딸린 adb**이고, 다른 도구가 쓰는 SDK의 `platform-tools`도 같은 것으로 맞춰 둔다(회사 PC: `~/android-dev/sdk/platform-tools`를 Unity 것으로 교체, 원본은 `platform-tools-37.0.1-backup`). **Unity를 업그레이드하면 adb 버전이 바뀌므로 그쪽 `platform-tools`도 다시 맞춘다.**
   - 설정은 PC별 `.claude/settings.local.json`(원본: claude-sync `setup/`)의 `env`에 있다: `ADB`(Unity의 adb 경로), `ANDROID_SERIAL`(이 프로젝트 테스트 기기). `ANDROID_SERIAL`이 있으면 adb가 `-s` 없이도 그 기기에만 명령을 보낸다. 같은 PC에 다른 프로젝트가 쓰는 기기가 함께 연결돼 있을 수 있으므로 다른 기기에는 설치·실행·입력을 하지 않는다.
   - `adb kill-server`/`start-server`는 권한 규칙으로 막혀 있다(두 프로젝트 모두). 서버를 다시 띄우는 판단은 사용자가 한다.
   - 빌드: 사본 에디터(2)의 `build run`, 또는 원본 배치 모드 `-buildTarget Android`로 APK만 만들고(Build & Run을 쓰지 않음), 설치는 `"$ADB" install -r <apk>`. 확인은 `screencap`, `logcat -s Unity:*`, `shell input`. **배치 모드 에디터는 종료할 때 출력 폴더 `Temp/AndroidBuild/`를 지운다**(2026-11-24 확인). 그래서 출력은 git이 무시하는 `Builds/`(예: `Builds/idleproto.apk`)에 둔다. `Library/` 안으로는 Unity가 빌드를 거부한다. 빌드 캐시의 `Library/Bee/Android/Prj/IL2CPP/Gradle/launcher/build/outputs/apk/release/launcher-release.apk`에서 설치해도 된다. 배치 빌드에는 임시 `-executeMethod` 스크립트(`BuildPipeline.BuildPlayer`)를 쓰고 끝나면 지운다.
5. **Unity MCP(`mcp__UnityMCP__*`)** — 과거 세션에서 쓰던 방식. 세션에 연결돼 있을 때만 쓸 수 있다. `execute_code`는 종종 mono.exe 경로 길이 문제로 환경적 오류가 나는데, 코드 내용과 무관한 툴 자체 이슈인 경우가 있음 — 의심되면 `return 1+1;` 같은 최소 코드로 먼저 격리 확인.
