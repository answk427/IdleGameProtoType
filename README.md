# 2D 방치형 게임

데이터 기반 설계로 만든 2D 방치형 액션 RPG 프로토타입입니다.

- 엔진: Unity 6000.4.9f1 (Unity 6)
- 목표 플랫폼: Android (최종 확인은 실기기). WebGL은 데모용
- 개발 기간: 2026.06 ~ 진행 중

## 직접 플레이
https://answk427.itch.io/unityidlegame

> 데모와 아래 영상은 전투·흐름·UI 구조를 다시 만들기 전 버전입니다. 게임 규칙(전진, 전투, 보스, 업그레이드, 스킬)은 같고, 내부 구조는 이 문서가 설명하는 지금 코드와 다릅니다.

## 목차

- [플레이영상](#플레이영상)
- [핵심 설계](#핵심-설계)
- [핵심 게임플레이](#핵심-게임플레이)
- [아키텍처](#아키텍처)
- [테스트와 검증](#테스트와-검증)
- [트러블슈팅](#트러블슈팅)
- [알려진 한계](#알려진-한계)
- [프로젝트 구조](#프로젝트-구조)

## 플레이영상

### 전체 게임 흐름
<video src="https://github.com/user-attachments/assets/57aa869b-a915-4c2d-8710-8e1918ef657a" width="100%" controls></video>
> 플레이어가 계속 이동 -> 마주치는 적과 전투 -> 보스 처치 후 다음 스테이지

### 사망 시 재시작
<video src="https://github.com/user-attachments/assets/12351cfa-88f5-491b-9cdf-7cd9a5ca42fc" width="100%" controls></video>
> 실패한 스테이지를 반복

### 스탯 업그레이드
<video src="https://github.com/user-attachments/assets/3f65d934-b512-4791-ba4c-0366af8dd589" width="100%" controls></video>
> 골드를 소모해 스탯 업그레이드

## 핵심 설계

1. **엑셀 → JSON → ScriptableObject 데이터 파이프라인**: 기획 데이터는 엑셀 하나가 원본입니다. 변환기는 리플렉션으로 데이터 타입을 찾아 열을 필드에 맞추고, 없는 열·형식이 틀린 값·같은 키가 하나라도 있으면 아무것도 바꾸지 않습니다(예전에는 조용히 0이 됐습니다). 프리팹·배경은 이름으로 자동 연결하고, 손으로 연결한 아이콘·VFX는 다시 변환해도 남습니다.
2. **전투원은 하나, 차이는 데이터**: 플레이어·일반 몬스터·보스가 모두 순수 C# `Combatant` 하나입니다. 공격 간격이 있으면 기본 공격, 스킬 id가 있으면 스킬, 이동 정책(제자리/접근)이 이동 방식을 정합니다. 엑셀에 슬라임의 공격 간격만 넣으면 코드 수정 없이 공격합니다.
3. **결정적인 전투 시뮬레이션**: 전투는 고정 타임스텝(0.02초)으로만 돌고, 시계 하나·절대 시각·시간 순서 사건 처리로 진행합니다. 행동의 길이는 데이터가, 타격 시점은 행동 시간표가 정하고 애니메이션은 그것을 재생만 합니다. 그래서 30fps, 120fps, 렉이 섞여도, 애니메이터를 꺼도 처치·타격 시각이 같습니다(씬 없이 실제 데이터로 돌리는 헤드리스 실행으로 테스트).
4. **흐름과 진행도는 한 주인, 바깥에는 반응형 값**: 인카운터·보스·스테이지 전환은 `EncounterDirector` 하나가, 저장되는 진행도는 `GameSession` 하나가 갖습니다. 바깥에는 상태(`ReactiveProperty`)·파생 상태·사건(`Subject`)으로 내보내서, 진행도를 통째로 바꿔도(서버가 받지 않은 진행도를 되돌릴 때, 다른 기기의 진행도로 이어 갈 때, 개발자 도구의 복원) 화면과 캐릭터가 따라옵니다.
5. **창 관리자 + View/Presenter UI**: 창은 전부 `WindowManager`가 열고 닫습니다(정렬 구분, 스택, 뒤로가기, 입력 차단). 화면 로직은 uGUI를 모르는 순수 C# Presenter에 있어서 가짜 View로 테스트합니다.
6. **진행도를 잃지 않는다**: 세이브는 서버에만 있고(서버가 필수인 게임, 지금은 기기 안의 가짜 서버) 시작할 때 서버에서 받습니다. 서버에 닿지 못하거나 서버의 세이브를 읽을 수 없으면 새 데이터로 대신하지 않고 시작을 멈춥니다. 실행 중에 연결이 끊기면 게임을 멈추고 묻고, 서버는 받기 전에 형식·이어진 번호·이상치를 검사해서 세이브를 말없이 덮지 않습니다.
7. **서버가 판정하는 기능을 위한 구조(가챠)**: 보석·장비는 서버 소유 상태라 클라이언트가 직접 바꾸지 못하고(쓰기는 `internal`, 서버 응답 하나로만), 뽑기는 비동기 명령입니다. 요청 ID로 재시도가 안전하고(응답이 사라져도 보석이 두 번 빠지지 않음), 시간 초과·연결 실패·거절이 결과 값으로 와서 UI 규칙 한 곳(`ServerCommandFlow`)이 안내합니다. 진짜 서버는 범위 밖이라 기기 안의 가짜 서버(별도 어셈블리, 지연·유실 흉내)를 쓰고, 바꿀 때는 조립 지점 한 줄만 바뀝니다.

## 핵심 게임플레이

- 캐릭터가 앞으로 계속 전진 -> 몬스터를 만나면 자동 전투
- 몬스터 무리를 일정 횟수 처치하면 보스 도전 버튼이 열리고, 보스를 처치하면 다음 스테이지로 전환. 아군이 전멸하면 같은 스테이지를 처음부터
- 경험치가 차면 레벨업 버튼, 골드로 체력 / 공격력 / 공격속도 업그레이드
- 스킬 학습 → 슬롯 배치 → 쿨다운이 차면 자동 사용(피해 / 광역 피해 / 회복), 슬롯을 누르면 다음 기회에 사용
- 보석으로 장비 뽑기(1회 / 10회, 확률 공개) → 가진 장비는 장착 없이 최대 HP·공격력에 더해짐(보유 효과). 보석은 처음 지급 + 무료 보석(서버 시각 기준 1시간마다)
- 골드·상자 드랍, 데미지·힐 숫자, 히트 파티클 등 전투 피드백

## 아키텍처

### 1. 전체 구조

```mermaid
flowchart TB
    GI["GameInitializer.Start()<br/>생성 순서를 한 곳에서"] --> DATA["GameDataAssets → GameData + Presentation + 화면 글<br/>데이터 한 벌(정적 조회 없음)"]
    DATA -->|"화면 글(UIText)"| UIP["UIRoot.Prepare(화면 설정, 화면 글)<br/>창 시스템(항상)"]
    GI --> SRV["ServerCommandService + IGameServer<br/>(지금은 FakeGameServer)"]
    SRV --> LOAD["계정 받기(LoadAccount)<br/>서버 소유 상태 + 세이브<br/>→ StartPlan · PlayerSaveFormat(버전·검사)"]
    LOAD -->|"서버에 닿지 못함 · 서버의 세이브를 쓸 수 없음"| ERR["시작 오류 창<br/>시작 중단, 새 데이터로 대신하지 않음"]
    ERR -.->|"다시 시도: 계정 받기부터"| LOAD
    DATA --> GAME
    LOAD --> GAME["Game (순수 C#)<br/>진행도 + 서버 소유 상태 + 전투 + 잇는 규칙"]
    GAME --> GS["GameSession<br/>진행도의 단일 소유자"]
    GAME --> SOS["ServerOwnedState<br/>보석·장비(읽기 전용, 응답으로만)"]
    SRV -->|"응답"| SOS
    GAME --> SIM["SimulationLoop<br/>게임 시간을 고정 단계로"]
    SIM --> ED["EncounterDirector<br/>흐름"]
    SIM --> CW["CombatWorld<br/>전투원 전체와 규칙"]
    ED --> ROS["EnemyRoster · PlayerCombat<br/>전투원의 주인"]
    CW -->|"사건 Joined · Left · …"| BV["BattleView<br/>전투원에 그림을 붙이고 뗌(뷰 풀)"]
    GI --> RUN["GameRunner<br/>프레임마다 진행 · 저장 실행"]
    RUN --> GAME
    RUN -->|"Tick"| SRV
    RUN -->|"저장 계기 · 30초 간격"| SAVE["ServerSaveStorage<br/>세이브를 서버에 올림"]
    SAVE --> SRV
    GAME --> UIB["UIRoot.BindGame(game, presentation, serverCommands)<br/>HUD·탭바 Presenter, 창 Bind"]
```
> 게임 규칙은 전부 `Game`(순수 C#) 안에 있고, Unity 쪽은 조립(`GameInitializer`), 실행(`GameRunner`), 그림(`BattleView`, 이펙트, UI)만 합니다. 그래서 씬 없이 `Game` 하나를 돌린 기록이 에디터 플레이 기록과 비트 단위로 같습니다. 모든 구독을 연결한 뒤 흐름을 시작하므로 처음 값도 그대로 전달됩니다.

([GameInitializer.cs](Assets/Scripts/App/GameInitializer.cs), [Game.cs](Assets/Scripts/Game/Game.cs), [GameData.cs](Assets/Scripts/Game/GameData.cs), [BattleView.cs](Assets/Scripts/View/BattleView.cs), [GameRunner.cs](Assets/Scripts/App/GameRunner.cs))

**어셈블리는 한 방향입니다.** 폴더 하나가 어셈블리 하나이고, 위 규칙들을 컴파일러가 강제합니다.

```mermaid
flowchart LR
    CORE["Core<br/>GameNumber, 반응형, GameLog<br/>(엔진 없음)"] --> SIMA["Simulation<br/>전투, 스킬, 흐름, 입력 구조<br/>(엔진 없음)"]
    SIMA --> GAMEA["Game<br/>게임 규칙, 진행도, 저장 형식, 데이터"]
    GAMEA --> VIEWA["View<br/>전투원 그림, 이펙트, 카메라, 배경"]
    VIEWA --> UIA["UI<br/>창, Presenter, HUD"]
    UIA --> APPA["App<br/>조립, 실행, 저장소"]
    GAMEA --> FAKE["FakeServer<br/>가짜 서버(다른 기계)"]
    FAKE --> APPA
```
> 화살표 방향으로만 참조합니다(오른쪽이 왼쪽을 안다). Core와 Simulation은 Unity를 참조하지 않아서 `Debug`·`Mathf`·`Time`이나 데이터 행·에셋을 쓰면 컴파일되지 않습니다. 시뮬레이션은 값만 받고(`SkillSpec`, `StageSpec`, `ActionTiming`, `CombatantSpec`, 만드는 곳은 `GameData` 한 곳), 바깥(뷰, UI, 앱)은 `Game`에서 읽기 전용 접점(`IReadOnlyCombatWorld`, `IEncounterFlow`)만 받습니다. 컴파일된 참조 방향과 "바깥이 전투를 진행하는 형식을 쥐지 않는다"는 테스트(`ArchitectureTests`)가 다시 확인합니다. 가짜 서버(FakeServer)는 "다른 기계"라 게임 규칙까지만 알고 App과 개발자 도구만 그것을 압니다(릴리스에도 들어갑니다). 개발자 도구는 그 위의 별도 어셈블리이고 릴리스 빌드에는 없습니다.

([ArchitectureTests.cs](Assets/Tests/EditMode/ArchitectureTests.cs), [ReadOnlyCombat.cs](Assets/Scripts/Simulation/Combat/ReadOnlyCombat.cs), [IEncounterFlow.cs](Assets/Scripts/Simulation/Flow/IEncounterFlow.cs))

---

### 2. 데이터 파이프라인: Excel → JSON → ScriptableObject
<video src="https://github.com/user-attachments/assets/86fc8e3e-2afe-4501-b435-67a08636b12a" width="100%" controls></video>
> 엑셀 시트 기준 변환, IData를 구현한 클래스로 변환 가능

```
DataTables/GameData.xlsx (원본, 시트 이름 = JSON 이름 = 데이터베이스 에셋 이름)
        │  ExcelToJsonConverter (Editor, ExcelDataReader로 파싱)
        │  - IData 구현 클래스를 리플렉션으로 탐색, 엑셀 열 ↔ 직렬화 필드 매칭
        │  - 없는 열 / 남는 열 / 형식 오류 / 같은 키 → 전부 거부, 아무것도 바꾸지 않음
        ▼
DataTables/Json/*.json (Newtonsoft.Json, 게임은 읽지 않는 중간 결과 = git 비교용)
        │  IDataSyncer 구현체를 리플렉션으로 탐색해 타입별로 디스패치
        ▼
ScriptableObject 데이터베이스 (Monster / Stage / Skill / PlayerStat / Character / ContentUnlock / Equipment / Gacha / PlayerUpgrade / Balance / ServerRule / Text)
        │  프리팹(Assets/Prefabs)·배경(Assets/Textures)은 이름·경로로 자동 연결(못 찾으면 기존 연결 유지 + 경고)
        │  아이콘·VFX·SFX 등 엑셀에 없는 값은 보존
        ▼
GameDataAssets(표 전부를 가리키는 에셋 하나) → GameData(시뮬레이션 입력) + Presentation(그림 자산) + 화면 글(UIText) → 런타임
```

- 새 데이터 테이블은 데이터 클래스와 `IDataSyncer` 구현 하나로 추가되고, 변환기 본체는 고치지 않습니다.
- **화면에 보이는 글도 엑셀의 표 한 곳**(`TextDatabase`: 키와 한국어, 현지화 자리)입니다. 스킬·장비·상품 이름은 행의 id로 정한 키(`skill.3.name`)라 데이터 시트에 이름 열이 없고, 데이터 검사가 행마다 이름이 있는지 봅니다. 자리 표시(`{0}`) 문법도 검사합니다.
- 서버의 경제 규칙(처음 지급 보석, 무료 보석)도 같은 엑셀의 **서버 전용 표**입니다. 같은 검사와 튜닝을 받지만 클라이언트 데이터에는 실리지 않고 가짜 서버에만 넘어가며, 화면·진행도 코드가 그 표를 쓰면 구조 테스트가 실패합니다. 값의 자리 기준은 [docs/CONFIG_DESIGN.md](docs/CONFIG_DESIGN.md)입니다.
- **에디터에서 값만 바꿔 보기**는 튜닝 덮어쓰기(메뉴 `IdleGame/Data/Tuning Overrides`)로 합니다. 플레이 중 데이터베이스 사본에만 적용되고 엑셀과 에셋은 그대로이며, 빌드에는 이 코드가 없습니다.
- 데이터와 프리팹의 짝(공격 간격이 있으면 공격 시간표, 스킬 행동 키, 판정 몸 등)은 에디터와 빌드가 검사합니다.

([ExcelToJsonConverter.cs](Assets/Editor/DataImporter/ExcelToJsonConverter.cs), [IDataSyncer.cs](Assets/Editor/DataImporter/IDataSyncer.cs), [DataTuning.cs](Assets/Scripts/Game/Data/DataTuning.cs))

---

### 3. 전투: 전투원 하나, 월드 하나, 고정 타임스텝

```mermaid
flowchart LR
    FU["SimulationLoop<br/>게임 시간이 0.02초 쌓일 때마다"] --> P1["① 흐름<br/>EncounterDirector.Tick<br/>스폰 · 대기 · 보스 · 전환"]
    P1 --> P2["② 전투 사건<br/>CombatScheduler<br/>단계 안 사건을 시각 순서로"]
    P2 --> P3["③ 단계 전이와 이동<br/>CombatWorld.StepPhases<br/>sweep 이동"]
    P3 --> P5["⑤ 보간 기록<br/>CaptureStep, 시계 진행"]
    P5 --> P6["⑥ 사건 배달<br/>DeliverEvents<br/>뷰 · 이펙트 · 보상"]
    P6 -.->|"화면 프레임"| R["호스트가 직전 두 단계<br/>사이를 그림"]
```

- **`Combatant`(순수 C#)**: HP(`GameNumber`), 단계 값 하나(`Inactive / Moving / Engaged / Dead`, 상태 객체 없음), 행동. 호스트(MonoBehaviour)는 그리기와 Unity 연결만 합니다. 보스는 따로 클래스가 없고 스폰할 때 정하는 역할입니다.
- **`CombatWorld`**: 전투원 전체와 규칙을 갖습니다. 거리 규칙은 **표면 거리** 하나(중심 거리 − 두 반너비)이고 교전·단일 대상·범위 스킬이 모두 이것을 씁니다. 대상은 반대 팀의 살아 있는 가장 가까운 전투원(앞뒤 무관)입니다.
- **시간 모델**: `SimClock`이 유일한 시계이고 모든 시각은 절대 시각(초, double)입니다. 행동의 시작·끝·타격 시각과 스킬 준비 시각은 한 번 계산해 저장하고 다시 계산하지 않아서, 같은 시각 비교가 정확히 같습니다(여유값 없음). `CombatScheduler`가 한 단계 안의 모든 전투원의 사건을 시각 순서로 처리하므로, 0.005초에 죽은 전투원은 0.018초의 타격을 하지 않습니다.
- **공간**: 플레이어가 월드에서 실제로 전진하고 카메라가 따라갑니다. 시체·동전·이펙트처럼 가만히 있는 것은 아무 처리 없이 화면에서 지나갑니다. 이동은 sweep 하나(그 방향의 가장 가까운 살아 있는 몸까지만)라서 한 단계 이동량과 상관없이 몸을 통과하지 않습니다(이동 속도 1e6에서 테스트). 인카운터마다 원점을 재설정해 오래 달려도 좌표가 커지지 않습니다.
- **전투 중 할당 0**: 범위·스킬 결과는 재사용 버퍼, 몬스터 전투원은 풀 객체마다 하나를 다시 씁니다(테스트로 확인).

([Combatant.cs](Assets/Scripts/Simulation/Combat/Combatant.cs), [CombatWorld.cs](Assets/Scripts/Simulation/Combat/CombatWorld.cs), [CombatScheduler.cs](Assets/Scripts/Simulation/Combat/CombatScheduler.cs), [SimClock.cs](Assets/Scripts/Simulation/Combat/SimClock.cs), [SimulationLoop.cs](Assets/Scripts/Simulation/Flow/SimulationLoop.cs), [GameRunner.cs](Assets/Scripts/App/GameRunner.cs))

---

### 4. 행동 시간표와 스킬

<video src="https://github.com/user-attachments/assets/dcd362f5-cd88-47b0-9840-fc482eaa7fbd" width="100%" controls></video>
> 스킬 배치 -> 배치된 스킬 자동 사용

- **전투 규칙을 애니메이션이 정하지 않습니다.** 행동의 길이는 데이터(기본 공격 = 공격 간격, 스킬 = `castTime`), 타격 시점은 행동 시간표(`ActionTimeline`)의 비율입니다. 시간표는 클립의 타격 표식 이벤트를 에디터 메뉴로 비율로 구운 값이고, 클립이 바뀌었는데 다시 굽지 않으면 에디터가 에러를 내고 빌드가 실패합니다. 애니메이터는 상태를 이름으로 재생하는 재생기이고, 클립은 데이터 길이에 맞춰 재생 속도가 바뀝니다(아트를 바꿔도 밸런스가 안 바뀝니다).
- **취소 없음**: 모든 행동은 끝까지 하고, 다음 행동은 지금 행동이 완료된 시각에 정합니다(수동 요청 → 슬롯 순서 → 기본 공격). 행동을 끊는 것은 사망과 교전 종료뿐입니다. 타격 순간에 대상을 다시 확인하고, 없으면 헛칩니다.
- **스킬 효과는 Strategy**: `Skill`이 수치(`SkillData`)와 효과(`ISkillBehavior`: 피해 / 광역 피해 / 회복)를 묶고, 효과는 데이터의 `effectType`으로 고릅니다. 같은 효과의 새 스킬은 데이터만 추가합니다. 쿨다운은 슬롯이 아니라 스킬 id에 붙어서 슬롯을 옮기거나 풀었다 껴도 유지됩니다.

([ActionRunner.cs](Assets/Scripts/Simulation/Combat/ActionRunner.cs), [ActionTimeline.cs](Assets/Scripts/Game/Data/ActionTimeline.cs), [CombatActions.cs](Assets/Scripts/Simulation/Combat/CombatActions.cs), [Skill.cs](Assets/Scripts/Simulation/Skill/Skill.cs), [SkillLoadout.cs](Assets/Scripts/Simulation/Combat/SkillLoadout.cs))

---

### 5. 흐름: `EncounterDirector`

```mermaid
stateDiagram-v2
    direction LR
    Starting --> Encounter : 첫 인카운터 스폰
    Encounter --> EncounterCleared : 살아 있는 적 없음
    EncounterCleared --> Encounter : 정리 대기 끝, 다음 인카운터<br/>(정해진 횟수를 깨면 보스 도전 가능)
    Encounter --> BossIntro : 보스 도전 (버튼)
    EncounterCleared --> BossIntro : 보스 도전 (버튼)
    BossIntro --> Boss : 등장 대기 끝
    Boss --> Transition : 보스 처치 → 다음 스테이지
    Encounter --> Transition : 아군 전멸 → 같은 스테이지
    Boss --> Transition : 전멸 또는 제한 시간 초과
    Transition --> Encounter : 가운데에서 스테이지 입장
```

- 흐름은 순수 C#이고 고정 단계 ①에서 돕니다. 전투 알림(사망 등)이 흐름을 직접 부르지 않고, 흐름이 지난 단계의 결과(보스 처치, 전멸)를 월드에 묻습니다(재진입 없음). 같은 단계에 처치와 전멸이 보이면 클리어가 먼저입니다.
- **명령은 검사와 결과는 즉시, 실행은 다음 단계**: `RequestBossChallenge()`(받음 / 지금은 불가 / 바쁨), `RestartAt(스테이지)`. 보스 버튼, 개발자 도구, 진행도 교체가 모두 이것만 부릅니다.
- 대기 시간(정리, 보스 등장, 전환)과 보스전 제한 시간은 데이터이고, 시뮬레이션 시간이라 배속과 프레임률에 상관없이 같은 시각에 일어납니다. 화면 페이드는 그 시간을 그리기만 합니다.
- 개발 빌드에서는 게임 시간 30초 동안 피해·사망·이동·흐름 변화가 없으면 경고합니다(진전 감시).

([EncounterDirector.cs](Assets/Scripts/Simulation/Flow/EncounterDirector.cs), [FlowTypes.cs](Assets/Scripts/Simulation/Flow/FlowTypes.cs))

---

### 6. 진행도와 반응형 모델

```mermaid
flowchart LR
    subgraph Model["GameSession (진행도의 단일 소유자)"]
        PS["PlayerStats<br/>상태: Level, Exp, 업그레이드 단계, 배운 스킬, 장착 슬롯<br/>파생: RequiredExp, CanLevelUp, CombatStats<br/>사건: LevelReached, Upgraded, …"]
        GW["GoldWallet<br/>상태: Gold"]
    end
    PS --> PC["PlayerCombat<br/>플레이어 전투원의 능력치 · 장착 스킬"]
    PS --> UI["HUD · 캐릭터 탭 · 스킬 탭<br/>(Presenter)"]
    GW --> UI
    PS -->|"사건"| GM["Game<br/>저장 계기 → SaveRequested"]
    SNAP["세이브 / 스냅샷"] -->|"Apply: 값만 덮어씀"| Model
```

- **상태와 사건을 구분합니다.** "지금 값이 있나?"가 기준입니다: 골드·레벨은 상태(`ReactiveProperty`: 구독하는 순간 지금 값을 주고 같은 값은 무시), 레벨업 순간·몬스터 사망은 사건(`Subject`). 구독하는 쪽의 모양은 둘 다 `Subscribe → IDisposable`이라 해제 누락이 없습니다. 반응형 타입은 R3와 같은 모양으로 직접 만들었습니다.
- **파생 상태(`DerivedProperty`)는 저장 데이터에서 계산**해서, 교체 도중의 조합(새 레벨 + 옛 업그레이드)이 바깥에 보이지 않습니다.
- **`GameSession.Apply`는 객체를 새로 만들지 않고 값만 덮어씁니다.** 구독하는 쪽이 옛 객체를 붙잡지 않으므로 시작할 때의 세이브 적용, 개발자 도구의 진행도 교체, 서버의 되돌리기(이상치 거절, 다른 기기의 진행도)가 같은 경로를 씁니다.
- **바깥에는 읽기와 검사된 명령만 공개합니다.** UI가 진행도를 바꾸는 길은 `GameSession`의 명령(업그레이드, 레벨업, 스킬 학습·장착: 실패 이유를 돌려줌)뿐이고, 검사 없는 쓰기(세이브 적용, 보상, 골드 지갑)는 `internal`이라 UI 어셈블리에서 컴파일되지 않습니다. 개발자 도구는 친구 어셈블리지만 보상 함수 하나만 쓴다는 것을 구조 테스트가 IL로 확인합니다.
- **재화와 전투 수치는 `GameNumber`**(내부 double)로 감쌌습니다. 방치형 경제는 상한 없이 커지므로, 표현을 바꿔야 할 때 구조체 내부만 바뀌게 했습니다. 세이브와 데이터 테이블에는 기본 타입을 둡니다(직렬화 모양을 바꾸지 않기 위해).
- 전투 → 연출·보상 방향의 알림은 월드의 사건(`CombatEvent`, 구조체라 할당 없음)입니다. 시뮬레이션은 일어난 일을 버퍼에 쌓기만 하고, 드라이버가 고정 단계가 끝난 뒤 뷰·이펙트·보상에 배달합니다. 그래서 연출이 시뮬레이션 도중에 끼어들 수 없고, 연출을 바꾸거나 빼도 결과가 같습니다. 처치 보상은 스폰할 때 전투원에 넣고 사망 사건이 싣고 가서 `Game`이 지급합니다.

([GameSession.cs](Assets/Scripts/Game/Progress/GameSession.cs), [PlayerStats.cs](Assets/Scripts/Game/Progress/PlayerStats.cs), [ReactiveProperty.cs](Assets/Scripts/Core/Reactive/ReactiveProperty.cs), [DerivedProperty.cs](Assets/Scripts/Core/Reactive/DerivedProperty.cs), [GameNumber.cs](Assets/Scripts/Core/Economy/GameNumber.cs), [CombatEvent.cs](Assets/Scripts/Simulation/Combat/CombatEvent.cs))

---

### 7. UI: 창 관리자와 View / Presenter

```mermaid
flowchart LR
    UR["UIRoot<br/>조립 지점"] --> WM["WindowManager<br/>로드 · 스택 · 정렬 · 뒤로가기 · Tick"]
    UR --> HUD["HUD 위젯 (씬)<br/>PlayerHud · 보스 버튼 · 스테이지 안내 · 탭바"]
    WM --> W1["캐릭터 · 스킬 · 장비 · 상점 탭<br/>Exclusive"]
    WM --> W2["스킬 관리 창 · 뽑기 결과 창<br/>Overlay, 모달"]
    WM --> W3["시작·연결 오류 창<br/>System, 고른 선택이 결과"]
    WM --> W4["확인창 (DialogService)<br/>bool ok = await Confirm(...)"]
    UR --> T["토스트 층 (ToastService)<br/>스택 밖, 터치를 받지 않음"]
    W1 --- P["View(MonoBehaviour) ↔ Presenter(순수 C#)<br/>→ 모델 명령 / ← 상태 구독"]
```

- **그리는 순서는 코드의 정렬 구분**(`UISortBand`: Fx 0 · Hud 1000 · Window 2000 · Popup 3000 · Toast 4000 · Fade 8000 · System 9000)이고, 창의 sortingOrder = 구분 + 깊이 × 10입니다. 데미지 숫자는 HUD 아래, 탭 내용은 HUD 위, 모달 딤은 맨 위 모달 바로 아래에 놓입니다. 스테이지 전환 페이드(Fade)는 게임 화면 위, 시스템 창 밑입니다.
- **스택은 구분 순, 같은 구분은 요청한 순**이라 스택 맨 위가 화면 맨 위이고, 뒤로가기는 화면 맨 위 창부터 닫습니다. 창의 구조는 창 클래스의 속성이라 프리팹을 로드하기 전에 알고, 로드 중인 창도 처음부터 자기 자리에 있습니다. 탭(Exclusive)은 새 탭이 보이는 순간 System 구분 밑의 창을 닫되 **자기보다 먼저 열기를 요청한 창에만** 적용합니다(나중에 요청한 팝업은 새 탭 위에 남고, 로드가 실패하면 이전 탭이 그대로).
- **창의 구조는 코드**(창 클래스의 `[Window(프리셋, 축 = 값)]`: 구분, 스택 방식, 모달, 바깥 터치, 뒤로가기. 없으면 빌드 전 검사가 막습니다), 연출(딤 색, 열기·닫기 연출 `WindowTransition`)만 프리팹입니다. 연출은 그림만 바꿉니다: 열기·닫기·결과·스택·입력은 그 자리에서 정하고, 닫힌 창은 입력을 받지 않는 잔상으로 사라집니다(전투의 "애니메이션이 규칙을 정하지 않는다"와 같은 원칙). 인자 타입이 자기 창을 가리켜서(`IWindowArgs<TWindow>`) 다른 창의 인자를 넘기면 컴파일되지 않고, 닫힘과 결과는 `await handle.Closed`로 기다립니다.
- **Presenter는 uGUI·싱글턴을 모릅니다.** 서비스(토스트, 확인창 포함)를 생성자로 받고, 구독은 창 수명에 묶어 닫힐 때 한 번에 해제합니다. 명령이 실패하면 결과의 이유("골드가 부족합니다", "Lv.3부터 배울 수 있습니다")를 토스트로 알립니다. 버튼은 꺼 두지 않고 모양만 불가로 보여서(`UIButton.Available`) 눌렀을 때 이유가 나옵니다.
- **해금과 레드닷은 게임 규칙이라 게임 쪽 파생 상태입니다.** 탭은 "창이 연결되고 게임 쪽에서 해금된 탭만" 열립니다(조건은 엑셀 `ContentUnlockDatabase` 시트). 해금은 저장하지 않고 레벨·스테이지에서 계산해서 세이브 형식이 바뀌지 않습니다. 레드닷 조건(레벨업 가능, 살 수 있는 업그레이드, 배울 스킬)도 진행도의 파생 상태이고, 어느 버튼에 묶을지만 UI가 정합니다.
- **긴 목록은 재사용 스크롤**(`RecyclingList`)입니다. 줄이 몇 개든 셀은 화면에 걸리는 만큼만 만들고, 스크롤로 나간 셀을 새 줄에 다시 묶습니다. 줄 위치를 정하는 것은 목록 하나이고(레이아웃 그룹을 같이 두면 빌드 전 검사가 막습니다), 셀은 상태를 갖지 않아 재사용된 셀에 앞 줄의 선택이 남지 않습니다. 장비 탭 10,000줄을 처음 그리는 데 전에는 에디터가 멈췄고 지금은 약 2ms입니다.
- **프리팹의 참조는 검사가 봅니다**(`UIReferenceCheck`). 화면 컴포넌트의 직렬화 참조가 비어 있으면 빌드 전 검사가 빌드를 멈추고 시작할 때의 검사가 에러를 내므로, View는 참조마다 null 검사를 하지 않습니다(연결이 빠진 프리팹이 에러 없이 빈 화면이 되지 않습니다). 비워도 되는 칸에만 `[OptionalReference]`를 붙입니다.
- **화면 글은 키로만 부릅니다**(`TextKeys` + `UIText`, 프리팹의 고정 글은 `TextLabel`). 코드에 한글 화면 글을 적으면 구조 테스트가 IL에서 찾아 실패시키고(로그·검사 메시지 같은 진단만 예외), 키 상수와 표의 행은 1:1입니다. 두 번째 언어가 오면 Unity Localization을 이 조회 한 곳 뒤에 붙입니다.
- 입력 차단(`InputBlocker`)은 참조 카운트와 스코프 해제로, 창을 여는 동안과 화면 전환 중에 걸립니다. 게임 시간으로 풀리는 차단(전환 페이드)은 게임이 멈춘 동안에는 쥐지 않습니다(아래 트러블슈팅). 모달이 떠 있으면 키보드 이동도 막습니다. 차단막이 켜진 그 프레임의 틈(새 그래픽은 그려지기 전 레이캐스트에 안 잡힘)은 "UI 버튼 클릭은 한 프레임에 하나"(`UIButton`) 규칙이 막습니다. 창이 하나도 없을 때 뒤로가기는 종료 확인창입니다. 확인창은 한 번에 하나만 뜨고 나머지는 온 순서로 줄을 서며, 묻던 화면이 사라지면 그 질문도 거둡니다. 모달이 막 뜬 뒤 더블탭 간격 동안의 바깥 터치는 닫기로 받지 않아서, 여는 버튼을 두 번 눌러도 팝업이 바로 닫히지 않습니다.

([UIRoot.cs](Assets/Scripts/UI/Core/UIRoot.cs), [WindowManager.cs](Assets/Scripts/UI/Core/WindowManager.cs), [WindowOptions.cs](Assets/Scripts/UI/Core/WindowOptions.cs), [UIButton.cs](Assets/Scripts/UI/Core/UIButton.cs), [UIReferenceCheck.cs](Assets/Scripts/UI/Core/UIReferenceCheck.cs), [RecyclingList.cs](Assets/Scripts/UI/Core/RecyclingList.cs), [UIText.cs](Assets/Scripts/UI/Core/UIText.cs), [ToastService.cs](Assets/Scripts/UI/Toast/ToastService.cs), [DialogService.cs](Assets/Scripts/UI/Dialog/DialogService.cs), [TabBarPresenter.cs](Assets/Scripts/UI/Tabs/TabBarPresenter.cs), [ContentUnlocks.cs](Assets/Scripts/Game/Progress/ContentUnlocks.cs))

---

### 8. 저장 시스템

```mermaid
flowchart LR
    E["업그레이드 · 레벨업 · 스킬 학습/장착<br/>스테이지 입장 · 종료/일시정지"] --> SG["Game.SaveRequested → GameRunner.SaveGame()<br/>진행도의 사본"]
    SG --> SV["ServerSaveStorage (ISaveStorage)<br/>계기마다 바로 + 30초마다 바뀌었으면<br/>한 번에 하나 · 이어진 세이브의 번호를 실어"]
    SV -->|"UploadSave"| FS["서버(지금은 가짜 서버)<br/>형식 · 번호 · 이상치 검사<br/>계정의 세이브 + 최근 5개 기록"]
    FS -->|"받지 않음: 서버의 세이브를 돌려줌"| LS["Game.LoadSnapshot<br/>서버의 진행도로 바꾸고 안내"]
    SV -->|"서버에 닿지 못함"| GD["SaveSyncGuard<br/>게임을 멈추고 묻는다"]
    FS -->|"시작할 때: 계정 받기"| ST["StartPlan<br/>서버의 세이브로 시작(없으면 새 진행도)"]
```

- **세이브는 서버에만 있습니다.** 서버가 필수인 게임이라(지금은 기기 안의 가짜 서버) 기기에 세이브 파일을 쓰지 않습니다. 시작할 때 서버에서 계정(서버 소유 상태 + 세이브)을 받고, 서버에 닿지 못하거나 서버의 세이브를 쓸 수 없으면(손상, 이 앱보다 새 형식, 데이터에 없는 스테이지) 새 데이터로 대신하지 않고 시작을 멈춥니다. 화면에는 바깥 터치·뒤로가기로 닫히지 않는 창이 이유와 함께 "다시 시도 / 게임 종료"를 보입니다(이 앱보다 새 형식과 데이터에 없는 스테이지는 다시 해도 같으므로 게임 종료만. 파일 경로는 화면에 내지 않습니다). 기기에 남아 있던 옛 세이브 파일은 첫 시작에 한 번 서버로 옮깁니다.
- **형식에는 버전이 있습니다.** `JsonUtility`는 없는 필드를 기본값으로 채워서 변환 뒤에는 손상을 알 수 없으므로, 변환 전에 필수 키·타입·하한·슬롯 길이·중복 키를 봅니다. 버전이 생기기 전의 세이브는 v1로 읽어 한 단계씩 지금 버전으로 변환하고(지금은 v1 → v2 하나), 이 게임보다 새 형식이면 읽지 않고 멈춥니다(옛 앱이 읽고 다시 쓰면 새 형식에만 있는 값이 사라지므로).
- **올리기**: 저장 계기마다 바로, 그리고 30초마다 진행도가 바뀌었으면 올립니다. 한 번에 하나이고(보내는 중에 또 저장하면 끝난 뒤 가장 최근 것 하나), 서버가 가진 진행도와 같으면 보내지 않습니다. 종료·일시정지 때는 지금 진행도를 넘기고 그 자리에서 서버에 닿게 합니다. 스테이지 중간의 진행(인카운터 수)은 저장하지 않습니다.
- **서버는 받기 전에 검사합니다.** 올리기에는 그 진행도가 이어진 서버 세이브의 번호가 실리고, 서버의 지금 번호와 다르면 받지 않습니다(서버의 세이브가 이 기기가 올린 것이 아니면 다른 기기가 진행한 것으로 보고, 서버의 진행도로 바꾸고 안내합니다. 서버가 세이브를 말없이 덮는 길이 없습니다). 그리고 이상치를 봅니다: 데이터 범위와 "번" 골드·경험치(쓴 것 포함)의 증가가 경과 시간 × 초당 처치 상한 × 처치 하나의 최대 보상을 넘는지입니다(기준은 받은 것 가운데 가장 높았던 값이라 늦게 온 옛 세이브가 끌어내리지 않습니다). 넘으면 받지 않은 세이브를 계정 기록에 남기고, 클라이언트는 서버가 마지막으로 받은 세이브로 되돌리고 안내합니다.
- **실행 중에 연결이 끊기면 게임을 멈추고 묻습니다.** 올리기가 자동 재시도까지 실패하면 전투 진행을 멈추고(멈춤은 게임의 상태입니다) "다시 시도 / 게임 종료"를 묻습니다. 올리지 못한 진행도가 쌓이지 않게 하려는 것이고, 다시 연결되면 이어 갑니다. 서버와 진행도를 맞출 수 없게 되면 "다시 접속 / 게임 종료"를 묻고, 다시 접속하면 세션을 다시 시작해(씬을 다시 읽어 계정 받기부터) 서버의 진행도로 이어 갑니다.
- **가짜 서버의 DB도 진짜 DB처럼 다룹니다.** 쓰기는 원자적입니다(임시 파일에 다 쓰고 디스크까지 내린 뒤, 원본을 `.bak`으로 복사하고 교체). 읽지 못하면 새 계정으로 대신하지 않고 고장 상태로 멈춥니다. Android에서 파일 교체가 원자적인지는 아직 기기에서 확인하지 않았습니다.

([ServerSaveStorage.cs](Assets/Scripts/App/Save/ServerSaveStorage.cs), [StartPlan.cs](Assets/Scripts/App/Save/StartPlan.cs), [SaveSyncGuard.cs](Assets/Scripts/App/Save/SaveSyncGuard.cs), [ISaveStorage.cs](Assets/Scripts/App/Save/ISaveStorage.cs), [PlayerSaveFormat.cs](Assets/Scripts/Game/Save/PlayerSaveFormat.cs), [SaveDataValidator.cs](Assets/Scripts/Game/Save/SaveDataValidator.cs), [AtomicFile.cs](Assets/Scripts/Game/Save/AtomicFile.cs), [ProgressCheck.cs](Assets/Scripts/FakeServer/ProgressCheck.cs), [FakeServerDatabase.cs](Assets/Scripts/FakeServer/FakeServerDatabase.cs), [GameRunner.cs](Assets/Scripts/App/GameRunner.cs), [docs/SERVER_DESIGN.md](docs/SERVER_DESIGN.md) 8-17~8-21)

---

### 9. 오브젝트 풀링

풀은 두 겹입니다. 시뮬레이션 쪽은 `EnemyRoster`가 몬스터 id별로 `Combatant`를 다시 쓰고(전투 중 할당 0), 그림 쪽은 `PoolManager`가 Unity 내장 `ObjectPool<GameObject>`로 몬스터·플레이어 그림, 데미지 숫자, 히트 파티클, 보상 드랍, 스킬 VFX를 프리팹별로 관리합니다. 그림은 전투원의 `Joined`·`Left` 사건으로 붙고 떨어지므로, 풀에서 다시 쓴 전투원에도 옛 그림이 남지 않습니다. 다른 스테이지에 들어가면 이전 스테이지의 몬스터 풀을 비웁니다.

([EnemyRoster.cs](Assets/Scripts/Game/EnemyRoster.cs), [BattleView.cs](Assets/Scripts/View/BattleView.cs), [PoolManager.cs](Assets/Scripts/View/PoolManager.cs))

---

### 10. 개발자 도구

에디터와 개발 빌드에만 있는 패널입니다(스테이지 이동, 보스 도전, 골드·경험치, 레벨 지정, 백업·복원·새로 시작, 배속, 판정 몸 표시, UI 상태 표시, 가짜 서버의 보석 지급·초기화·통신 흉내·다른 기기 흉내). 어셈블리의 define constraint가 `UNITY_EDITOR || DEVELOPMENT_BUILD`라 릴리스 빌드에는 통째로 없고, 게임 코드는 도구를 모릅니다. 도구 전용 게임 API를 만들지 않아서, 더하는 명령은 보상 경로를, 바꾸는 명령은 진행도 교체(`LoadSnapshot`) 하나를 지납니다. 덮어쓰기 전에는 자동으로 백업합니다.

([DevCommands.cs](Assets/Scripts/DevTools/DevCommands.cs), [docs/DEV_TOOLS.md](docs/DEV_TOOLS.md))

---

### 11. 서버 판정 대비: 가챠

```mermaid
flowchart LR
    BTN["상점 탭의 뽑기 버튼<br/>ShopTabPresenter"] --> FLOW["ServerCommandFlow<br/>입력 차단 · 거절 토스트 · 응답 없음 확인창"]
    FLOW --> SVC["ServerCommandService<br/>요청 ID · 시간 제한 · 같은 ID 재시도 · 리비전 순서"]
    SVC -->|"Send / Pump"| SRV["IGameServer<br/>FakeGameServer: 지연·유실 흉내, 정수 굴림 뽑기, 원자적 DB"]
    SRV -->|"응답(바뀐 뒤의 전체 상태)"| SVC
    SVC -->|"internal 적용"| SOS["ServerOwnedState<br/>보석 · 장비 → 보유 효과"]
    SOS --> STATS["PlayerStats.CombatStats<br/>레벨 + 업그레이드 + 보유 효과"]
```

- **두 구역.** 골드·레벨·업그레이드처럼 전투로 버는 것은 클라이언트가 판정하고(UI가 기다리지 않는다), 보석·뽑기는 서버가 판정합니다. 서버 소유 상태는 바깥에 읽기 전용이고 적용 함수가 `internal`이라 화면 코드에서는 컴파일되지 않습니다. 명령 서비스를 만드는 곳(조립 지점)과 서버 접점을 구현하는 곳(가짜 서버)은 구조 테스트가 묶습니다.
- **명령은 결과 값입니다.** `Success` / `Rejected(이유)` / `NetworkError` / `Timeout` / `Busy`. 시도마다 제한 시간(실제 시간, 배속 무관)이 있고 넘으면 같은 요청 ID로 한 번 더 보냅니다. 서버는 처리한 ID를 기억해서 다시 처리하지 않으므로, 응답이 사라진 뒤의 재시도에도 보석이 한 번만 빠집니다. 늦게 온 옛 응답은 리비전으로 걸러져 새 상태를 되돌리지 않습니다.
- **요청·응답은 봉투 + 명령별 내용입니다.** 봉투에는 모든 명령이 같이 쓰는 것(요청 ID, 종류, 판정, 전체 상태, 서버 시각)만 있고, 명령마다 다른 것은 그 명령의 내용 형식에 있습니다. 종류와 내용 형식의 짝은 정의 하나(`ServerApi`)를 클라이언트와 서버가 같이 쓰고, 같은 요청 ID의 "같은 내용" 비교는 내용 전체라 명령에 칸을 더해도 고칠 것이 없습니다.
- **화면 규칙은 한 곳.** 결과까지 입력을 막고, 거절은 이유를 토스트로, 결과를 모르면 확인창("다시 시도" = 같은 ID, "취소" = 상태 다시 조회)입니다. 보석이 모자라면 서버에 보내지 않고 알리며(클라이언트 미리 판정), 연결이 끊겼으면 "연결 필요"를 보이되 누르면 그대로 보냅니다(보내는 것이 곧 연결 확인). 서버가 요청을 받지 않으면(점검·고장: 거절 이유 `Unavailable`) "서버 점검 중"을 보이고 같은 규칙입니다.
- **보유 효과는 능력치 계산 한 곳의 맨 끝에 더합니다.** 효과가 0이면 비트 단위로 같아서 전투 기준선이 그대로입니다. 확률 표시와 실제 뽑기는 같은 함수(`GachaOdds`, 정수 굴림)라 어긋나지 않습니다.
- 시험: 무작위 장시간(지연·유실·오프라인·포기·재시도를 섞어 6개 시드)에서 "서버 보석 = 처음 지급 + 무료 보석 − 처리된 요청마다 비용", "같은 요청 ID는 한 번만 처리", "모든 명령이 상한 시간 안에 끝남", "끝에 클라이언트 = 서버"를 봅니다.

([ServerOwnedState.cs](Assets/Scripts/Game/Server/ServerOwnedState.cs), [ServerCommandService.cs](Assets/Scripts/Game/Server/ServerCommandService.cs), [ServerProtocol.cs](Assets/Scripts/Game/Server/ServerProtocol.cs), [FakeGameServer.cs](Assets/Scripts/FakeServer/FakeGameServer.cs), [ServerCommandFlow.cs](Assets/Scripts/UI/Server/ServerCommandFlow.cs), [ShopTabPresenter.cs](Assets/Scripts/UI/Tabs/ShopTabPresenter.cs), [docs/SERVER_DESIGN.md](docs/SERVER_DESIGN.md) 8장)

---

## 테스트와 검증

- **EditMode 테스트 1054개**(`Assets/Tests/EditMode/`): 지금 수치에서 통과하는지가 아니라 불변식과 극단값을 봅니다. 예: 기대 시각을 오차 0으로 비교, 단계보다 짧은 공격 간격, 이동 속도 1e6에서도 몸을 통과하지 않음, HP·데미지 1e30, 전투 중 할당 0, 흐름의 정확한 대기와 무작위 데이터 장시간 진행, 창 스택의 로드 순서 뒤바뀜, 진행도 교체 뒤 화면 일치, 서버 명령의 무작위 장시간(지연·유실·재시도), 이상치 검사의 상한 경계(딱 맞으면 받고 바로 위의 double은 거절)와 "가장 빠른 정상 플레이도 상한의 절반 아래", 어셈블리 경계(참조 방향, 공개 면, 개발자 도구가 쓰는 internal을 IL로).
- **프레임률 무관**: 같은 세이브로 30fps, 120fps, 렉을 섞은 실행, 애니메이터를 끈 실행의 처치·타격 시각과 스테이지 입장 시각이 같습니다. 전투 루프(`SimulationLoop`)가 Unity를 모르는 순수 C#이라, 씬·뷰 없이 실제 게임 데이터로 같은 전투를 돌리는 헤드리스 실행이 이것을 테스트로 확인합니다(정지를 처음 재현한 세이브와 시드로 1500초 진행 포함). 헤드리스 기록은 에디터 플레이 기록과 비트 단위로 같습니다.
- **실기기**: Android(Galaxy S24 Ultra) 개발 빌드에 adb로 설치해 화면 캡처, 실제 터치·뒤로가기 키, logcat으로 확인합니다. 가챠와 서버 명령(응답이 사라진 뒤 같은 요청 ID로 다시 시도), 마지막 구조 검토의 수정(2026-12-01: 전환 도중 연결이 끊겼을 때 묻는 창이 눌리는지, 늦게 성공한 재시도 뒤의 서버 시각, 확인창 줄)까지 기기에서 확인했습니다.

## 트러블슈팅

### 프레임이 한 번 튀면 게임이 영구히 멈춤
몬스터가 `속도 × deltaTime`만큼 순간이동하고 이동 중에는 판정이 없어서, 긴 프레임 한 번에 플레이어 뒤로 넘어갈 수 있었습니다. 플레이어는 앞쪽만 찾고 인카운터 종료는 앞뒤를 다 세서, 뒤로 넘어간 몬스터는 영원히 살아 있는 것으로 남았습니다. 렉을 섞는 재현법(시드 1~3)에서 각각 301초, 312초, 71초에 멈췄습니다.
→ 전투를 고정 타임스텝 + 보간으로 옮기고, 이동을 sweep 하나로, 대상 규칙을 "앞뒤 무관 가장 가까운 상대"로 바꿨습니다. 같은 재현법에서 셋 다 1500초까지 진행합니다.

### 공격 간격 0.1초 설정이 실제 0.14초
공격이 끝났는지를 애니메이터 전이와 끝 이벤트가 알려 줘서(Attack → Idle → Attack 왕복), 간격이 짧을수록 실제 간격이 늘어났습니다. 보스는 데이터(1.0초) 대신 클립 길이(약 1.7초)를 따랐습니다.
→ 행동의 길이는 데이터가, 타격 시점은 구운 시간표가 정하게 했습니다. 기본 공격 사이 간격이 설정의 float 값과 비트 단위로 같습니다.

### 0.5초 대기가 25단계가 아니라 26단계
Unity 6은 고정 단계를 유리수로 저장해서 `Time.fixedDeltaTime`이 0.02가 아니라 0.0199999921로 들어옵니다. 시간을 단계 수로 바꾸면 데이터의 초와 맞지 않았습니다.
→ 시계는 설정이 뜻하는 값(유효숫자 6자리로 읽은 0.02)을 쓰고, 흐름 시간 데이터는 double로 둡니다.

### 필드 이름을 바꿨더니 데이터가 조용히 사라짐
ScriptableObject는 C# 필드 이름을 YAML 키로 씁니다. 데이터 클래스의 `_stageNumber`를 `stageNumber`로 바꾸자 기존 에셋의 값이 기본값으로 읽혀 스테이지를 찾지 못했고, 캐릭터가 달리지 않고 배경도 바뀌지 않았습니다. 컴파일 에러도 런타임 에러도 없었습니다.
→ 이름을 바꿀 때는 `[FormerlySerializedAs]` 또는 데이터를 같이 옮기는 규칙을 두고, 변환기는 클래스의 필드에 해당하는 열이 없으면 거부합니다. 시작할 때 저장된 스테이지가 데이터에 없으면 시작 오류 창으로 멈춥니다(서버의 세이브는 바꾸지 않습니다).

### 불완전한 세이브가 진행도를 덮어씀
`{"gold":5}`처럼 일부가 빠진 세이브가 레벨 1로 로드되고, 종료할 때 그대로 저장돼 원래 진행도가 사라졌습니다.
→ 변환 전 검사(`SaveDataValidator`)와 "읽을 수 없으면 멈추고 원본 보존"으로 바꿨습니다. 변조한 입력 30만 건에서 검사를 통과한 뒤 값이 달라진 경우는 0건이었습니다. 지금은 세이브가 서버에만 있고, 같은 검사를 서버가 받을 때와 클라이언트가 읽을 때 씁니다.

### 할당 0 시험이 언제나 통과함
창 연출과 레드닷 판정의 "할당 0" 시험이 `GC.GetAllocatedBytesForCurrentThread()`의 차이를 0과 비교했습니다. 목록 측정에서 할당이 줄 수와 상관없이 늘 0으로 나와 확인해 보니, 이 Unity 런타임(Mono)에서 그 함수는 101KB를 할당해도 0을 돌려줬습니다. 두 시험은 아무것도 재지 못하고 있었습니다.
→ 전투의 할당 시험처럼 Unity 프로파일러 기록기(`Is.Not.AllocatingGCMemory()`)로 바꿨고(둘 다 통과, 코드는 실제로 할당하지 않았습니다), 시험 어셈블리의 IL에서 그 함수를 부르는 곳을 구조 테스트가 막습니다.

### 스테이지 전환 중에 연결이 끊기면 아무것도 누를 수 없음
기초 구조(UI, 가짜 서버)를 끝낸 뒤의 마지막 검토에서 직접 재현해 찾았습니다. 연결이 끊기면 게임을 멈추고 "다시 시도 / 게임 종료"를 묻는데, 멈추는 순간이 스테이지 전환(화면이 어두워지고 입력을 막는 동안)이면 전환은 게임 시간이라 끝나지 않고 입력 차단도 풀리지 않았습니다. 묻는 창은 차단과 어두운 화면 밑에 깔려서, 앱을 강제로 끄는 것 말고는 벗어날 길이 없었습니다. 전환 길이나 재시도 간격을 바꾸면 드물어질 뿐 없어지지 않았습니다.
→ "멈춤"을 실행기 안의 사실에서 게임의 상태(`Game.Suspended`)로 옮겼습니다. 전환 페이드는 그 상태를 구독해 멈춘 동안에는 입력 차단을 쥐지 않고, 그리는 순서도 시스템 창 밑으로 내렸습니다. 처음 떠올린 "전환이 끝난 뒤에 멈춘다"는 전환 길이가 데이터라 버렸습니다. 전환 길이 0~30초 × 재시도 설정 × 프레임률 × 끊기는 시점 80가지에서 "게임이 멈춘 동안 게임 쪽 입력 차단이 남지 않는다"를 시험이 봅니다.

### 늦게 성공한 재시도가 서버 시각을 뒤로 돌림
같은 검토에서 재현했습니다. 같은 요청 ID를 다시 받으면 서버가 처음 응답을 그대로 돌려주는데, 거기에 처음 처리한 시각까지 실려 있어서 재시도가 늦게 성공할수록 클라이언트의 서버 시각 추정(무료 보석의 남은 시간)이 그만큼 뒤로 갔습니다.
→ 서버는 응답을 보낼 때 시각을 찍고(내용은 처음 그대로), 클라이언트는 진행 중인 요청을 끝낸 응답으로만 추정을 맞춥니다. "추정을 앞으로만 가게"는 서버 시계가 뒤로 고쳐질 수 있어 쓰지 않았습니다.

### 판정 몸 위치 보정
<img width="1024" height="618" alt="Image" src="https://github.com/user-attachments/assets/e99a215c-97a8-446f-aa05-3ed365a8e1bb" />

> 피벗 중심 거리만으로 사거리를 재면 덩치가 다른 캐릭터의 판정이 부정확합니다. 스프라이트 바운드로 몸의 중심과 폭을 자동 계산하려 했지만 바운드가 실루엣보다 크게 잡히거나 애니메이션 프레임마다 달라져서 판정이 흔들렸습니다. 그래서 자동 계산을 지우고 값을 직접 넣게 했고, 판정과 이펙트 위치가 같은 몸을 씁니다. 그 뒤 반너비는 교전 거리를 바꾸는 밸런스 값이라 데이터(엑셀 `halfWidth`)로 옮겼고, 프리팹에는 그림을 몸 중심에 맞추는 오프셋(`BodyAnchor`)만 남았습니다. 반너비가 0 이하이면 에디터·빌드 검사가 에러를 냅니다.

([BodyAnchor.cs](Assets/Scripts/View/BodyAnchor.cs), [GameData.cs](Assets/Scripts/Game/GameData.cs))

## 알려진 한계

숨기지 않기 위해 적어 둡니다. 전체 목록은 [docs/TODO.md](docs/TODO.md)입니다.

- **저장**: 세이브가 서버에만 있어서 서버(지금은 기기 안의 가짜 서버)에 닿지 못하면 시작하지 못합니다. 끊긴 것은 올리기(저장 계기 또는 30초 간격)로만 드러나고, 앱이 죽으면 서버가 마지막으로 받은 뒤의 진행도(최대 30초)를 잃습니다. 서버가 보관한 최근 기록과 거절한 세이브를 게임 안에서 되살리는 길은 없습니다(문의 대응 때 손으로). 형식 변환 함수는 하나입니다(v1 → v2: 서버 세이브 번호). 가짜 서버 DB의 쓰기는 원자적이지만 Android에서 파일 교체가 원자적인지는 기기에서 확인하지 않았습니다. WebGL 데모는 새로고침하면 세이브가 사라집니다(템플릿 설정).
- **서버**: 같은 계정을 두 기기에서 동시에 돌리면 나중에 올린 쪽이 서버의 진행도로 바뀌고, 그 기기에서 서버가 받지 못한 진행도는 잃습니다(안내는 합니다). 가짜 서버 DB가 기기의 세이브 폴더에 있어 앱을 지우면 계정도 지워지고, 진짜 재설치·새 기기의 받아오기는 보일 수 없고 흉내만 냅니다. 이상치 검사의 상한은 정상 플레이보다 아주 넉넉해서(최대 능력치로 초당 0.23 처치, 상한 10) 아주 큰 위조만 막고, 되돌리면 마지막으로 받은 세이브 뒤의 정상 진행도도 빠집니다(받지 않은 세이브는 서버의 계정 기록에 남습니다). 진짜 서버가 없어 릴리스도 기기 안의 가짜 서버를 씁니다. 보석·장비·세이브가 기기의 파일에 있어 변조를 막지 못합니다(보이는 것은 구조이지 보안이 아닙니다). 서버 DB를 읽지 못하면 시작할 수 없고("서버 점검 중"), 벗어나려면 파일을 고치거나 지워야 합니다(개발자 도구는 시작한 뒤에 붙습니다. 진짜 서비스라면 운영이 서버를 고칠 일이라 클라이언트에 고치는 길을 두지 않았습니다). 기다리는 중에 앱이 꺼지면 그 뽑기의 결과 창은 다시 볼 수 없습니다(보석·장비는 다음 시작의 계정 받기로 맞음). 기기가 잠든 긴 시간 뒤의 서버 시각 추정은 기기에서 확인하지 못했습니다(다시 앞으로 올 때 서버에 물어 맞추게 했습니다).
- **게임 기능**: 오프라인 보상이 없습니다. 스킬 쿨다운은 저장하지 않습니다.
- **구조**: Game 어셈블리는 데이터 행·표 에셋 때문에 Unity를 참조합니다(그래서 "게임 규칙에 MonoBehaviour 없음"은 컴파일러가 아니라 테스트가 봅니다). 바깥이 전투를 진행하는 구체 형식을 쥐지 않는지는 필드·인자·반환형만 보고, 메서드 안의 형 변환은 보지 못합니다.
- **화면**: 안전 영역(SafeArea)은 S24 한 기종에서만 확인했습니다. Android 몰입 모드에서 가장자리를 쓸면 잠깐 나오는 시스템 바는 OS가 위에 덮는 것이라 막지 못합니다. 시작·연결 오류 창의 제목이 S24에서 창 틀의 윗변과 겹쳐 보입니다(모양).
- **현지화**: 자리만 있고 언어는 한국어 하나입니다(패키지는 두 번째 언어 때). 글꼴(맑은 고딕)을 앱에 넣어 배포해도 되는지는 아직 확인하지 않았습니다.
- **밸런스 수치는 기준이 아닙니다.** 구조를 먼저 만들고 있어서 지금 값(예: 슬라임 처치 보상)은 시험용입니다.

## 문서

| 문서 | 내용 |
|---|---|
| [docs/CODEBASE.md](docs/CODEBASE.md) | 지금 코드가 어떻게 돌아가는가: 계층별 구조, 규칙의 이유와 과거 사례 |
| [docs/EDITOR_WORKFLOW.md](docs/EDITOR_WORKFLOW.md) | 검증 절차: 켜 둔 에디터, 검증용 사본, 배치 모드, Android 기기 |
| [docs/COMBAT_ARCHITECTURE.md](docs/COMBAT_ARCHITECTURE.md) | 전투 구조 재설계: 요구사항, 단계별 설계와 결정, 검증 결과 |
| [docs/COMBAT_DESIGN.md](docs/COMBAT_DESIGN.md) | 고정 타임스텝 + 보간 + CCD 설계와 측정 |
| [docs/UI_DESIGN.md](docs/UI_DESIGN.md) | UI 시스템 설계(정렬 구분, 창, 반응형, View/Presenter)와 결정 변경 이력 |
| [docs/SERVER_DESIGN.md](docs/SERVER_DESIGN.md) | 서버 판정 대비 규칙(데이터 소유권, 비동기 명령, 요청 ID)과 가챠·서버 세이브(올리기, 이상치 검사, 세이브는 서버에만, 연결 끊김)의 설계·결정·구현 기록 |
| [docs/DEV_TOOLS.md](docs/DEV_TOOLS.md) | 개발자 도구 |
| [docs/CONFIG_DESIGN.md](docs/CONFIG_DESIGN.md) | 상수·설정의 자리(코드 정의, 엑셀, 클라이언트 설정, 프리팹, 서버 응답, 엔진 설정)와 읽는 쪽 |
| [docs/TODO.md](docs/TODO.md) | 다음 작업과 알려진 한계 |

## 프로젝트 구조

```
DataTables/GameData.xlsx     # 게임 데이터 원본(엑셀)
DataTables/Json/             # 변환된 JSON(게임은 읽지 않음, git 비교용)
Assets/
├─ Scripts/
│  ├─ Core/          # GameNumber, 반응형(ReactiveProperty, Subject, DerivedProperty), GameLog — 엔진 없음
│  ├─ Simulation/    # 엔진 없음: Combat(Combatant, CombatWorld, 사건, 시계·스케줄러, 행동, 입력 구조, 읽기 접점), Skill, Flow(EncounterDirector, SimulationLoop)
│  ├─ Game/          # Game(게임 한 판), GameData(데이터 → 시뮬레이션 입력), EnemyRoster, PlayerCombat, Data/(데이터 행·표·튜닝), Progress/(진행도), Save/(저장 형식·검사), Server/(서버 소유 상태, 명령 서비스, 계약)
│  ├─ View/          # BattleView, Presentation(그림 자산), Combatants/(호스트·애니메이션·HP 바), Effects/, Stage/(카메라·배경), 풀, 바닥 높이
│  ├─ UI/            # Core(UIRoot, WindowManager, 창 베이스), 탭·HUD·창별 View와 Presenter
│  ├─ App/           # GameInitializer(조립), GameRunner(실행), UnityLogSink, 클라이언트 설정, Save/(서버 세이브 저장소, 시작 계획, 연결 지킴이, 프로필), Server/(시계)
│  ├─ FakeServer/    # 가짜 서버(다른 기계를 어셈블리로): 판정, 통신 흉내, DB
│  └─ DevTools/      # 개발자 도구(에디터·개발 빌드 전용 어셈블리)
├─ Editor/           # Excel → JSON → ScriptableObject 변환, 행동 시간표 굽기, 데이터 검사
├─ Data/             # 데이터베이스·시간표·창 레지스트리 에셋
├─ Prefabs/          # 플레이어·몬스터 프리팹(데이터가 이름으로 연결)
├─ Textures/         # 캐릭터·배경·스킬 아이콘 그림(Resources를 쓰지 않아 참조된 것만 빌드에 들어간다)
└─ Tests/            # EditMode 테스트, 테스트용 창(Support)
```
