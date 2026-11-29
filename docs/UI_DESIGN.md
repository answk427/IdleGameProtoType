# UI 시스템 설계

화면 UI의 뼈대 설계 문서. 대화로 검토하며 확정한 내용과, 도중에 뒤집힌 결정과 그 이유를 함께 남긴다.
**상태: 설계 확정. 0단계, 1차(뼈대), 2차(서비스), 4차(서버 판정 기능: 가챠) 구현 완료, 3차(품질)는 일부** — 수직 슬라이스(스킬 관리 창), HUD 위젯 이관(전투 4-B), 세이브 오류 창(10-4), 탭 2개 이관(10-5, 2026-11-26)으로 1차가 끝났고, 2차(확인창, 토스트, 공용 버튼, 레드닷, 해금, UI 상태 표시)는 10-6(2026-11-26). 이 설계 이전 단계의 `UIBase`/`UIManager`는 탭 이관에서 지웠다. 4차는 2026-11-28(SERVER_DESIGN 8-14·8-15, S24 확인 포함). 3차는 어셈블리 분리, SafeArea·하단 UI 영역, 바깥 터치 유예까지(10-7), 창 전환 연출(10-9, 2026-11-29)이고, 세이브 오류 창의 복구 선택지는 10-8(2026-11-29)이다. 재사용 스크롤·Addressables 로더·현지화는 아직이다(서브 Canvas는 쟀더니 필요 없었다, [TODO](TODO.md) "성능 / 로딩", 9장).

## 1. 목표와 원칙

- 상용 게임을 서비스하는 회사 수준의 구조를 목표로 한다. 단, **기능을 다 만드는 것이 아니라 나중에 붙일 자리가 구조에 있는 것**을 기준으로 삼는다. 지금 쓰지 않는 것은 만들지 않는다.
- 개별 증상(예: 버튼 연타)을 그 자리에서 막지 않고, 같은 종류의 문제를 모두 해결하는 시스템(예: 입력 차단)으로 푼다.
- 나중에 바꾸면 비용이 커지는 결정(모델 API, 창 API 모양)은 지금 정한다.

## 2. 프레임워크: uGUI

UI Toolkit도 검토했으나 uGUI를 유지한다.

- 방치형은 이펙트가 많은 UI가 핵심인데, UI Toolkit은 UI 위 파티클/이펙트 처리가 약하고 월드 스페이스 지원 사례가 적다.
- 기존 프리팹이 전부 uGUI이고, 모바일 게임 업계에서 가장 검증된 방식이다.
- UI Toolkit의 최대 장점인 내장 데이터 바인딩은 자체 반응형 타입(5장)으로 대체한다.
- 대신 **Presenter가 uGUI 타입(`Image`, `Button` 등)을 모르게** View를 인터페이스 뒤에 둔다. 프레임워크를 바꿔도 View만 다시 만들면 된다.

## 3. 전체 구조

```
GameInitializer (조립 지점 = Composition Root, 씬 수명) — 생성 순서를 한 곳에서 결정
  0. UIRoot.Prepare — 창 시스템만 (세션 없이). 시작의 성공·실패와 무관하게 항상
  1. 세이브 로드                                            ─┐ 실패하면 UIRoot.ShowSaveError
  2. GameSession 생성 (PlayerStats, GoldWallet, 스테이지 진행 — 10-2) ─┘ (세이브 오류 창, 10-4. 고른 복구 뒤 1부터 다시, 10-8)
  3. 플레이어 캐릭터 스폰 (모델을 주입받음)
  4. UIRoot.BindGame (모델/서비스를 주입)

UIRoot (화면 UI의 유일한 진입점)
  ├ HUD 위젯          씬에 배치. PlayerHud, TabBar, BossButton
  ├ WindowManager    창 로드/열기/닫기, 스택, 정렬 순서, 뒤로가기, 열린 창 Tick
  └ InputBlocker     참조 카운트 입력 차단 + 지연 스피너

창 하나의 구성
  View (MonoBehaviour, 프리팹)  ←값 표시 / 사용자 이벤트→  Presenter (순수 C#)
                                                              ↑ 명령     ↓ 상태·사건 구독
                                                                  모델 / 게임 서비스
```

월드 스페이스 HP바(`HpBar.prefab`)는 UIRoot 밖, 지금처럼 캐릭터에 부착한다.

**UIRoot 준비는 두 단계다.** 시작에 실패하면(세이브를 읽지 못함) 그 사실을 보여 줄 창이 필요한데, 창을 띄울 WindowManager가 세션·플레이어·흐름을 받는 조립 안에 있으면 실패 때는 만들 수 없다.
- `Prepare(화면 설정)`: 정렬 구분, InputBlocker, WindowManager, 뒤로가기, 세션이 필요 없는 창(세이브 오류 창)의 `Bind`. GameInitializer가 참조 검사 직후 **항상** 부른다.
- `BindGame(세션, 스킬 목록, 플레이어, 흐름)`: HUD Presenter(탭바 포함), 세션이 필요한 창(탭 내용, 스킬 관리)의 `Bind`, 페이드. 시작에 성공했을 때만.
- 실패 때만 쓰는 조립 경로를 따로 두지 않는다. 그런 경로는 평소에 실행되지 않아 검증되지 않는다. 이렇게 나누면 창 시스템은 성공과 실패 모두 같은 코드로 준비된다. 기각: `Initialize`에 null 세션을 허용하고 안에서 분기(모든 Presenter 생성에 null 검사가 퍼진다).
- 값을 보이는 HUD 위젯(HUD, 보스 버튼, 스테이지 안내)은 Presenter가 켜기 전에는 숨어 있다(`Awake`에서 숨고, Presenter가 보이게 한 표시를 본다). 그래서 `BindGame`이 없으면 빈 값이나 씬에 저장된 글("Stage 1")이 보이지 않는다. 탭바는 보일 값이 없어 숨지 않고, Presenter가 없으면 모든 탭이 잠긴 모양이다(10-5).

## 4. 그리는 순서

### 4-1. 정렬 구분: `UISortBand` (코드 enum → sortingOrder 구간)

화면 UI는 Screen Space - Overlay다. Overlay Canvas에는 Sorting Layer가 적용되지 않으므로 **sortingOrder 구간으로만 순서를 정한다.**

| `UISortBand` | 기준값 | 내용 |
|---|---|---|
| Fx | 0 | 데미지 숫자 등 런타임 이펙트 텍스트 (HUD를 덮지 않도록 가장 아래) |
| Hud | 1000 | 상시 위젯 |
| Window | 2000 | 탭 내용 등 창 |
| Popup | 3000 | 모달 팝업 |
| Toast | 4000 | 토스트(창이 아니라 UIRoot의 층 하나, 터치를 받지 않음, 10-6) |
| System | 9000 | 입력 차단 스피너, 화면 전환 페이드, 치명 오류 |

- 지금 쓰는 것만 정의하고 간격을 1000으로 넓게 둔다. sortingOrder 범위가 -32768~32767이라 아낄 이유가 없다. 토스트는 2차에서 4000에 더했다(10-6). 튜토리얼은 쓰는 때 그 근처에 더한다.
- 창의 sortingOrder = `구분 기준값 + 깊이 × 10`. 창마다 자기 Canvas(`overrideSorting`)를 가진다.
  - **`overrideSorting`은 WindowManager가 활성 상태에서 설정한다.** 비활성 상태에서 넣은 값은 무시되고 order 0으로 남는다. 사람이 프리팹에서 켜는 값이 아니다.
  - **깊이는 같은 구분 안에서 센다.** 창 2개 위에 처음 뜬 팝업은 깊이 0이라 `3000 + 0`이다.
  - **×10은 창 하나가 쓰는 칸이다.** `−1`: 공용 딤(맨 위 모달 바로 아래), `0`: 창 본체, `+1 ~ +8`: 창 안에서 자기 Canvas로 위에 떠야 하는 요소(드롭다운 목록, 툴팁 등).
  - **한도:** 구분마다 깊이 100까지(간격 1000 ÷ 10). 넘으면 한도에서 멈추고 에러 로그를 낸다. 다른 구분을 조용히 침범하는 대신 바로 드러나게 한다.
  - **주의:** uGUI 기본 드롭다운(`Dropdown`/`TMP_Dropdown`)은 펼친 목록용 Canvas를 sortingOrder 30000으로 만드는 것으로 알고 있다(구현 시 확인). 그대로 두면 System 구분까지 뚫고 올라가므로 창의 `+1~+8` 칸으로 맞춰 준다.
- **Fx Canvas에는 GraphicRaycaster를 두지 않는다.** 데미지 숫자가 버튼과 팝업의 터치를 가로채지 않게 한다. 텍스트마다 `raycastTarget`을 끄는 것에 기대지 않는다.
- **런타임에 나타나는 것의 순서는 시스템이 정한다.** 하이어라키 배치 순서에 의존하지 않는다.
- **창 프리팹 내부 요소는 하이어라키 순서를 쓴다.** 디자이너가 저작 시점에 정하는 순서라 정당하다.
- 스택은 "닫는 순서", 정렬 구분은 "그리는 순서"를 정한다. 둘은 분리한다.

### 4-2. 이름이 `UISortBand`인 이유

Unity 용어와 겹치지 않으면서 실체("sortingOrder 숫자의 구간")를 드러내는 이름을 골랐다.

| 후보 | 기각 이유 |
|---|---|
| `UILayer` | 업계에서 가장 흔한 이름이지만 GameObject Layer, Sorting Layer와 충돌. 설계 논의 중 실제로 혼동이 생김 |
| `UISortGroup` | Unity의 `SortingGroup` 컴포넌트와 충돌 |
| `UIDepth` | `Camera.depth`, Z 깊이와 혼동 |
| `UIPlane` | Canvas의 `planeDistance`와 혼동 |

### 4-3. Sorting Layer를 쓰지 않는 이유

- Overlay Canvas에는 적용되지 않는다.
- Camera 모드였더라도: 프로젝트 전역 설정(`TagManager.asset`)에 UI 내부 구분이 섞이고, 코드가 문자열/ID로 참조해서 오타나 삭제 시 에러 없이 `Default`로 떨어진다. enum + sortingOrder 구간은 같은 2단계 비교를 컴파일러 검사 아래에서 한다.
- Sorting Layer가 필요한 곳은 월드 렌더링(배경/캐릭터/이펙트/HP바)이며 [TODO](TODO.md)에 별도로 기록했다.

### 4-4. 창마다 Canvas를 두는 비용

Canvas끼리는 배칭이 합쳐지지 않으므로 **보이는 Canvas마다 최소 1개의 배치가 늘어난다.** 의도적인 교환이다.

- 하나로 합쳐도 1번이 되지 않는다. TMP 텍스트와 이미지가 번갈아 겹치면 Canvas 안에서도 배치가 끊기고, 겹친 창끼리는 순서를 지켜야 해서 합쳐지지 않는다.
- 숨긴 창(`Canvas.enabled = false`)은 비용이 0이다. 동시에 보이는 Canvas는 5~6개 수준이다.
- 대신 얻는 것: **리빌드 범위 축소.** 하나의 큰 Canvas면 골드 숫자 하나가 바뀔 때 열린 모든 창의 메시를 다시 만든다.
- 오버드로(전체 화면 배경/딤 중첩)는 Canvas 분리와 무관하며, "전체 화면 창이면 아래 창 숨김" 옵션으로 해결한다.
- 1차 구현 후 Frame Debugger와 Profiler UI 모듈로 실측한다. → (쟀다, 2026-11-28 S24) 그려지는 Canvas 7~8장, UI 갱신 0.26~0.48ms/프레임, SetPass 16~24, 일반 드로콜 28~46. 지금 구조로 충분하다([TODO](TODO.md) "성능 / 로딩").

## 5. 데이터 흐름

### 5-1. 상태와 사건, 그리고 반응형

- **상태:** 언제 물어봐도 현재 값이 있는 것 (골드, 레벨, HP).
- **사건:** "방금 일어난 일". 현재 값이라는 개념이 없다 (몬스터 사망, 레벨업 순간).
- 판단 기준 한 줄: **화면이 보여주는 게 "지금 값"이면 상태, "방금 일어난 일"이면 사건.** 같은 골드에서도 상단 골드 숫자는 상태, 떠오르는 "+100 골드"는 사건이다.

C# 이벤트만으로 상태를 다루면 사람이 기억해야 하는 지점이 세 곳 생긴다: 값을 바꾸는 모든 경로에서 알림 호출, 구독 직후 현재 값으로 한 번 그리기, 닫을 때 해제. 빠뜨려도 컴파일 에러가 없고 화면에 틀린 값이 조용히 보인다. (예: 현재 `PlayerHud`는 구독 5줄, 직접 그리기 4줄, 해제 5줄이 서로 짝이 맞아야 한다.)

`ReactiveProperty<T>`는 **값 + 이벤트를 묶은 작은 타입**이다. 값이 바뀌면 자동으로 알리고, 구독하는 순간 현재 값을 한 번 주고, 같은 값은 무시하고, 구독 해제 손잡이(`IDisposable`)를 돌려준다. 여러 상태를 조합한 파생 값(예: `CanLevelUp = exp >= requiredExp`)도 선언 한 줄로 만들 수 있다.

### 5-2. 하나의 구독 모양으로 통일

종류 구분 자체는 없앨 수 없다(사건을 반응형 값으로 만들면 구독 시 지난 사건이 재생되고, 같은 값이 연속되면 누락된다). 대신 **구독하는 쪽의 모양을 통일한다.**

```
Observable<T>                 공통 모양: Subscribe(콜백) → IDisposable
├─ ReactiveProperty<T>        상태: .Value 있음, 구독 시 현재 값 줌, 같은 값은 무시
└─ Subject<T>                 사건: 현재 값 없음, 구독 이후 일어난 것만, 같은 값도 매번
```

```csharp
// 모델 — 종류는 여기서 단 한 번 정함
public IReadOnlyReactiveProperty<int> Gold => gold;       // 상태
public Observable<int> GoldGained => goldGained;          // 사건

// UI — 종류와 상관없이 같은 모양
wallet.Gold.Subscribe(view.SetGold).AddTo(disposables);
wallet.GoldGained.Subscribe(view.PlayGainEffect).AddTo(disposables);
```

- 구독하는 쪽(창 수십 개)은 고를 것이 없다. 사건도 `IDisposable`을 주므로 해제 누락이 사라진다.
- 종류를 고르는 곳은 모델 정의 한 곳뿐이다.
- 타입이 잘못된 사용을 막는다: 사건에는 `.Value`가 없고, 외부에 읽기 전용으로 노출된 상태는 밖에서 바꿀 수 없다.

### 5-3. 적용 범위 규칙

```
Q1. 아무 일이 없어도 시간이 흐르는 것만으로 계속 바뀌나?   예 → 매 프레임 값 (폴링)
Q2. "지금 값이 뭐야?"에 답이 있나?                         아니오 → 사건 (Subject)
Q3. 다른 상태들로부터 계산되나?                            예 → 파생 상태 / 아니오 → 상태
```

| 종류 | 예 | 수단 |
|---|---|---|
| 상태 | Level, Exp, Gold, Hp, 업그레이드 단계, 장착 슬롯, BossAvailable | `ReactiveProperty<T>` (외부엔 읽기 전용) |
| 파생 상태 | CanLevelUp, 항목별 구매 가능, RedDot | 원본에서 계산되는 읽기 전용 값 |
| 사건 | 레벨업 순간, 골드 획득, 몬스터 사망, 스테이지 전환 | `Subject<T>` |
| 매 프레임 값 | 스킬 쿨다운 비율, 보스 제한 시간 | 폴링 (원인은 상태로: "쿨다운 끝나는 시각") |

- **모음 데이터**(배운 스킬, 슬롯 5개 = `PlayerStatsSaveData.SkillSlotCount`)는 목록 전체를 새 목록으로 교체하는 방식(`ReactiveProperty<IReadOnlyList<T>>`). 항목 단위 반응형 컬렉션은 이 규모에서 얻는 것이 없다.
- **파생 상태의 위치:** 게임 규칙(레벨업 가능, 구매 가능, 해금)은 모델/게임 서비스에, 표시용 가공(`"EXP 45.20%"`, `"1.2K"`)은 Presenter에.
- **상태와 사건을 겸하던 이벤트는 둘로 나눈다.** `OnLevelUp` → `Level` + `LevelReached`, `OnStageChanged` → `CurrentStageNumber` + `StageChanged`.
- **재분류: 보스 도전 가능.** 지금은 `OnBossChallengeAvailable` 사건이지만 "지금 도전 가능한가?"에 답이 있으므로 상태다(`StageManager.BossAvailable`이 이미 존재). 버튼은 `BossAvailable && !보스전 중`을 구독해 켜지고 꺼지기만 하며, 클릭 시 스스로 `Hide()`하던 코드가 사라진다.
  - **구현(2026-11-25, 전투 4-A):** 주인은 흐름(`EncounterDirector.BossChallengeAvailable`)이다. 도전을 받는 순간, 전환이 시작될 때, 스테이지에 들어갈 때 꺼지므로 "보스전 중"을 따로 볼 필요가 없다. 버튼은 View + Presenter(`BossChallengePresenter`)이고 누르면 명령(`RequestBossChallenge`)의 결과를 받는다([COMBAT_ARCHITECTURE.md](COMBAT_ARCHITECTURE.md) 10절).
- **적용 경계:** 시스템 경계를 넘는 알림(모델 → UI, `GlobalGameEvents`/`GlobalCombatEvents` 이벤트 버스)은 전부 이 타입들로 통일한다. 한 오브젝트 안의 내부 신호(애니메이션 이벤트 `OnHitEvent` 등)는 C# 이벤트로 둔다.
- **정적 버스에는 사건만 둔다. 상태는 그 상태의 주인이 `ReactiveProperty`로 갖는다.** 정적 버스에 상태를 두면 어디서든 읽고 쓰는 전역 변수가 되어 정적의 단점이 커진다. 현재 버스 항목의 분류:

  | 현재 항목 | 종류 | 갈 곳 |
  |---|---|---|
  | `OnMonsterDied`, `OnAnyTargetDamaged`, `OnHealed`, `OnBossKilled`, `OnStageCleared`, `OnPlayerDied`, `OnStageChanged`(전환 순간) | 사건 | 버스에 `Subject`로 (이름은 과거형: `MonsterDied` 등) |
  | `OnScrollChanged(bool)` | 상태 | `GameManager.IsScrolling` → `ReactiveProperty` |
  | `OnBossChallengeAvailable` | 상태 | `StageManager.BossAvailable` → `ReactiveProperty` (4-A: `EncounterDirector.BossChallengeAvailable`) |
  | `OnGameStarted` | **없앰(4-A)** | GameInitializer가 모든 구독을 연결한 뒤 흐름을 시작(`director.Begin`)해서 처음 값이 반응형으로 전달된다. HUD는 조립 끝에 `UIRoot`가 켠다 |

  4-A 결과: 흐름 쪽 항목(`OnBossKilled`, `OnStageCleared`, `OnPlayerDied`, `OnStageChanged`)은 버스로 옮기지 않고 없앴다. 흐름이 지난 단계의 결과를 월드에 직접 묻고(처치, 전멸), 스테이지는 `EncounterDirector`의 상태(`CurrentStageNumber`)와 사건(`StageEntered`)이 됐다. `GlobalGameEvents`는 삭제했다. `GlobalCombatEvents`의 `Subject`화는 4-B다.

- **정적 이벤트 버스는 원칙의 예외로 유지한다.** "예외"는 접근 방식(주입 대신 정적)에 대한 것이고, 알림 수단은 다른 경계 알림과 같이 반응형(`Subject`)이다. 처음에는 `GlobalGameEvents`/`GlobalCombatEvents`를 정적으로 남겼다(풀에서 생성되는 몬스터까지 참조를 넘기는 비용 대비 얻는 것이 적다). 둘 다 지금은 없다: 흐름 쪽은 4-A에서, 전투 쪽은 전투 5-A에서 월드의 사건(드라이버가 배달, [COMBAT_ARCHITECTURE.md](COMBAT_ARCHITECTURE.md) 11절)으로 바뀌어 정적일 이유가 사라졌다. 남은 예외는 버튼 클릭 사건(`UIButtonEvents`, 소리가 듣는다, 10-6) 하나다(버튼은 프리팹·View·목록 항목이 만들고 HUD 버튼은 UIRoot 밑에 없다). 밖으로 내는 사건만 정적으로 두고, 정적으로 무엇을 묻는 길(서비스 찾기)은 두지 않는다. 대신 `[RuntimeInitializeOnLoadMethod]`로 플레이 시작 시 구독자를 비운다. 도메인 리로드를 끄면(Enter Play Mode Options) 정적 상태가 플레이 세션 사이에 남아, 지난 플레이의 파괴된 구독자에게 알림이 가기 때문이다. 현재 프로젝트 설정은 도메인 리로드를 하므로 지금은 안전하지만 설정이 바뀌어도 안전하게 해 둔다.

### 5-4. 이름 규칙

종류를 잘못 고르는 실수는 이름에서 드러나게 한다.

- 상태는 명사/형용사: `Gold`, `Level`, `BossAvailable`, `CanLevelUp`
- 사건은 과거형: `GoldGained`, `LevelReached`, `MonsterDied`, `StageChanged`
- 모델을 정의하거나 리뷰할 때 확인 질문: "지금 값이 있나?"

### 5-5. 반응형 타입 구현 규약

- **자체 구현, R3와 같은 모양.** `Observable<T>`, `ReactiveProperty<T>`, `Subject<T>`, `.Value`, `Subscribe()` → `IDisposable`, `AddTo()`. 시간 기반 연산자(디바운스 등)가 필요해지면 R3로 옮기기 쉽게 하기 위해서다. 직접 만드는 이유: 필요한 범위가 작고, R3는 NuGet 경유 설치라 Unity 도입에 마찰이 있으며 기능 대부분이 불필요하다.
- **알림 중 구독/해제:** 알림은 구독자 목록의 복사본을 순회한다. 콜백 안에서 구독을 해제해도 순회가 깨지지 않는다.
- **알림 중 값 변경(재진입):** 콜백 안에서 같은 속성의 값을 바꾸면 그 변경은 현재 알림이 끝난 뒤 이어서 알린다. 무한 루프는 개발 빌드에서 알림 한 번이 이어서 일으킨 **총 전달 수**(1000)로 감지해 에러를 낸다. 깊이로는 못 잡는다 — 구독자 둘이 각각 값을 바꾸면 알림이 갑절로 늘어 깊이 100에 닿기 전에 멈춘다.
- **예외 격리:** 한 구독자의 예외가 다른 구독자 알림을 막지 않는다. 예외는 로그로 남긴다.

### 5-6. 저장 DTO는 반응형으로 바꾸지 않는다

`PlayerSaveData`/`PlayerStatsSaveData`는 평범한 필드로 유지한다. `JsonUtility`는 필드 이름으로 매칭하므로 구조를 바꾸면 기존 세이브가 조용히 초기화된다(CLAUDE.md "직렬화 함정"과 같은 종류). 모델이 로드 시 DTO 값을 반응형 값에 옮겨 담고, 저장 시 반대로 꺼낸다.

### 5-7. View / Presenter (Passive View)

- **View:** UI 요소 참조만 갖는다. 값을 받아 표시하고 사용자 이벤트를 내보낸다. 로직 없음.
- **Presenter:** 순수 C#. 서비스를 생성자로 주입받는다(`GameManager.Instance`를 찾지 않는다). 모델 상태/사건을 구독해 View에 넣고, 사용자 입력을 모델 명령으로 바꾼다.
- **UI는 모델을 직접 바꾸지 않는다.** 명령을 보내고 결과를 받는다. 명령은 동기 + 실패 이유를 담은 결과 반환(10-1).
- **구독은 창 수명에 묶는다.** 창마다 `IDisposable` 묶음을 두고 닫힐 때 일괄 해제한다.
- **Presenter 생성:** 창 타입별 생성 함수를 UIRoot가 WindowManager에 등록한다(`Bind`). View는 자기 Presenter를 모른다. Presenter는 열 때마다 새로 만들고 닫을 때 버린다.
- **의존성 주입:** DI 프레임워크 없이 GameInitializer 하나가 서비스를 만들어 넘긴다. 규모가 커지면 VContainer 등으로 옮길 수 있는 모양이다.
- **테스트:** Presenter가 순수 C#이라 가짜 View로 단위 테스트한다(`Assets/Tests/EditMode/`, 예: `PlayerHudPresenterTests`, `SaveErrorPresenterTests`). WindowManager는 로드 완료를 늦출 수 있는 가짜 로더로 시험한다(`WindowManagerTests`). 테스트용 창(MonoBehaviour)은 EditMode 어셈블리(에디터 전용)에 두면 GameObject에 붙일 수 없어서 `Assets/Tests/Support/`(`IdleGameProtoType.TestSupport`, 테스트가 있을 때만 컴파일)에 둔다.

### 5-8. 게임 규칙은 게임 쪽이 소유

해금 조건("스테이지 3 클리어 시 장비 탭 해금"), 레드닷 조건("레벨업 가능")은 게임 규칙이므로 게임 쪽 서비스가 판단하고, UI는 그 결과(반응형 값)를 구독만 한다.

## 6. 창 (Window)

### 6-1. 옵션: 구조는 코드, 연출은 프리팹

창의 성격은 서로 독립적인 여러 축이라 서브클래스로 조합하면 클래스 수가 곱으로 늘어난다. 그래서 `UIWindow` 베이스 하나 + `WindowOptions`로 표현한다. 축마다 **"이 값을 바꾸면 코드의 가정이 깨지는가?"**로 위치를 정한다.

| 축 | 위치 |
|---|---|
| 정렬 구분, 스택 방식, 모달, 바깥 터치로 닫기, 뒤로가기 처리, 전체 화면, 캐시 정책, 화면 영역(안전 영역 / 탭 내용 영역, 10-7) | 코드 (가상 프로퍼티 + 프리셋) |
| 딤 색/투명도, 열기/닫기 애니메이션, 시간 | 프리팹 (직렬화) |

```csharp
public class SkillManageWindow : UIWindow<SkillManageArgs>
{
    public override WindowOptions Options => WindowOptions.ModalPopup;   // 프리셋 + 필요시 수정
}
```

- 구조를 프리팹에 두지 않는 이유: 동작이 프리팹 YAML에 숨어 코드 리뷰에서 안 보이고, 코드와 프리팹이 에러 없이 어긋날 수 있으며, 필드 이름 변경 시 직렬화 함정이 생긴다.
- `WindowRegistry`에 두지 않는 이유: Registry는 "어떤 프리팹을 어떻게 로드하나"만 담당한다.
- 어트리뷰트 방식(`[Window(...)]`)도 검토했다. 로드 전에 타입만으로 옵션을 알 수 있다는 장점이 있지만, 로드 중에는 InputBlocker가 입력을 막으므로 결정적이지 않고, 프리셋 재사용이 어려워 기각.

### 6-2. 로드 규칙

- **HUD:** 항상 떠 있으므로 씬에 배치한다.
- **창(탭 내용, 팝업):** `WindowRegistry`(ScriptableObject, 창 타입 → 프리팹)로 필요할 때 생성한다. 로더는 인터페이스로 두어 Addressables로 교체 가능하게 한다.

### 6-3. 수명 주기와 API

- 로드 → 초기화(1회) → 열림(타입 있는 인자 받음) → 닫힘 → 캐시 또는 파괴. 열림과 닫힘은 그 자리에서 끝나고, 전환 연출은 그림만 따라간다(10-9. 처음에는 "열림 완료(전환 후)·닫힘 완료" 단계를 두려 했으나 연출이 규칙을 정하지 않게 했다).
- 인자는 창이 선언한다: `Open<SkillManageWindow>(new SkillManageArgs(...))`. 인자 타입이 자기 창을 가리키므로(`SkillManageArgs : IWindowArgs<SkillManageWindow>`) 다른 창의 인자를 넘기면 컴파일되지 않는다.
- **결과와 닫힘 대기.** 열기는 핸들을 돌려주고, 핸들로 닫힐 때까지 기다리거나(`await handle.Closed`) 타입 있는 결과를 받는다(`UIWindow<TArgs, TResult>`). 확인창(`bool ok = await dialogs.Confirm(...)`)과 시작 팝업 순서(오프라인 보상 → 공지 → 출석: 하나 닫히면 다음)가 이것으로 해결된다. 순서 처리는 호출하는 쪽의 연속된 `await`로 한다. 아래 "요청 큐 없음"과는 다른 것이다 — 큐는 경쟁 상태 방지 장치였고, 이건 의도한 순서대로 보여 주는 기능이다.
- API는 비동기 모양(Unity 6 내장 `Awaitable`). 지금은 동기 로드라도, Addressables/전환 애니메이션이 들어와도 호출부가 바뀌지 않게 한다.
- **`Closed`는 읽을 때마다 새 `Awaitable`을 준다.** `Awaitable`은 풀에서 재사용돼 같은 인스턴스를 두 번 await하면 예외가 난다. `await handle.Closed`는 여러 곳에서 여러 번 써도 되고, 꺼낸 `Awaitable`을 변수에 담아 두 번 await하지는 않는다.
- **요청 큐는 두지 않는다.** 경쟁 상태의 대부분은 사용자 연타이며, 창 전환 중 InputBlocker로 막는다. 나머지는 창별 상태(Opening/Open/Closing/Closed) 확인으로 처리한다.
- **실패와 취소:** 로드 실패 시 에러를 남기고 열기 결과로 실패를 돌려준다(예외로 흐름을 끊지 않음). 로드 중에 닫기 요청이 오거나 UIRoot가 파괴되면 `CancellationToken`으로 열기를 취소하고, 늦게 도착한 프리팹은 바로 정리한다.
- 숨김은 `SetActive(false)` 대신 `Canvas.enabled = false` + `GraphicRaycaster` 비활성화. 재표시 비용(`OnEnable`, 레이아웃 재계산)이 없다. 입력(레이캐스터)과 그림(Canvas)은 따로 켜고 끈다: 입력은 논리 상태, 그림은 보임 진행(10-9).
  - **창 안의 자식 Canvas와 GraphicRaycaster까지 끄고 `CanvasGroup.interactable = false`로 둔다.** 자식 Canvas(`+1~+8`칸)는 부모를 꺼도 터치를 받고, 안 보이는 버튼도 Submit에는 눌린다. 다시 보일 때는 숨길 때 껐던 것만 켠다.
- **창은 `Update`를 쓰지 않는다.** 숨긴 창도 `Update`는 계속 돌기 때문이다. 갱신은 반응형 구독으로 하고, 매 프레임 값(쿨다운)이 필요한 창은 **WindowManager가 열린 창에만 호출하는 `Tick()`**에서 폴링한다. (HUD 위젯은 항상 보이므로 `Update` 사용 가능.)

### 6-4. 내비게이션

- **통합 스택:** 탭 = Exclusive(스택을 비우고 바닥이 됨), 팝업 = Overlay(쌓임).
- **스택은 정렬 구분 순서를 지킨다.** 스택은 항상 **[로드된 창: 구분 순, 같은 구분은 열린 순] + [로드 중인 창]**이다. 그래서 스택 맨 위가 늘 화면 맨 위다. 열린 순서대로 끝에 넣으면, System 창(세이브 오류) 위로 Popup이 열렸을 때 화면에서는 밑에 깔린 Popup이 뒤로가기로 닫힌다.
  - 창의 구분은 프리팹을 로드해야 안다(6-1, 옵션은 View의 가상 프로퍼티). 그래서 로드 중인 창은 맨 위에 두고(뒤로가기를 먹기만 한다), 로드가 끝나는 순간 자기 구분 자리로 옮긴다. 늦게 로드된 창은 같은 구분에서 먼저 보인 창 위로 간다.
  - 깊이(구분 안의 순서)와 정렬 값은 지금처럼 스택에서 계산한다. 스택이 구분 순이라 바뀌지 않는다.
- **Exclusive(탭 전환)는 System 구분 밑의 창만 닫는다**(`WindowManager.CloseBelow(UISortBand.System)`). System 구분은 치명 오류·강제 안내처럼 화면 이동과 상관없이 남아야 하는 것이다. Exclusive 창(`WindowOptions.Stack`)이 열리면서 같은 함수를 쓴다(10-5).
  - **언제, 무엇에:** 스택 방식도 구분처럼 프리팹을 로드해야 안다. 그래서 로드가 끝나 옵션을 아는 순간, **자기보다 먼저 열기를 요청한 창에만** 적용한다(창마다 요청 순번). 결과가 "요청할 때 알았던 것"과 같다: 나중에 요청한 팝업은 새 탭 위에 남고, 먼저 요청됐지만 아직 로드 중인 창은 로드가 끝날 때 닫힌다(아래 규칙). 새 탭이 보이기 전까지는 이전 탭이 남아 있고, 새 탭의 로드가 실패하면 화면이 바뀌지 않는다.
  - 기각: 요청 즉시 닫기(그때는 옵션을 모른다), 탭바가 먼저 닫고 열기(Exclusive가 창의 성격이 아니라 부르는 쪽의 습관이 된다).
  - 로드 중인 창은 구분을 모르므로 그 자리에서 닫지 않는다. 열기 요청 뒤에 받은 가장 높은 닫기 기준을 기억해 두었다가, 로드가 끝날 때 구분이 그보다 낮으면 바로 닫는다(`Dismissed`, Presenter를 만들지 않음). 결과가 "구분을 처음부터 알았던 것"과 같다.
  - 기각: 로드 중인 창도 바로 닫기(로드 중인 System 창이 사라진다), 그대로 남기기(탭 전환 전에 연 팝업이 새 탭 위에 뜬다).
- **뒤로가기:** Input System 액션 하나로 받아 `WindowManager`에 보낸다. 맨 위 창이 먼저 처리할 기회를 받고(`OnBack()`이 `true`면 처리 완료), 아니면 닫힌다. 입력 차단 중에는 무시한다. (UI 어셈블리 `IdleGameProtoType.UI`가 `Unity.InputSystem`을 참조한다.)
- **스택이 비었을 때:** 종료 확인창(DialogService). 뒤로가기 한 번의 처리는 `BackNavigator` 하나다: 입력 차단 중 무시 → 맨 위 창 → 창이 없으면 종료 확인창(10-6).

### 6-5. 시간 규칙

- UI 애니메이션, 지연 스피너, 입력 차단 타임아웃은 `unscaledTime`을 쓴다. 게임 시간이 멈춰도 UI는 움직여야 한다.
- **화면 시간의 규칙 값은 클라이언트 설정의 화면 칸에 이름으로 둔다**(스피너 지연, 더블탭 간격. 10-7에서는 코드 const `UITimings`였고 2026-11-28 같은 날 설정 에셋으로 옮겼다, [CONFIG_DESIGN.md](CONFIG_DESIGN.md) 9장. 입력 차단 경고는 진단 값이라 `InputBlocker.WarningSeconds`). 쓰는 곳에 숫자를 적지 않는다. 뜻이 같으면 한 이름, 숫자만 같으면 따로 두고, 값 사이의 관계(서버 명령 최대 대기 < 입력 차단 경고)는 검사로 둔다.
- 스킬 쿨다운의 "끝나는 시각" 같은 게임 쪽 시간은 게임 시간(scaled)을 쓴다. 게임이 멈추면 같이 멈춰야 한다.
- **창은 `timeScale`을 바꾸지 않는다.** 방치형은 팝업이 떠 있어도 전투가 계속된다.
- **실제 시각(날짜, 경과 시간)이 필요하면 `IClock`을 통해서만 얻는다.** `DateTime.Now`를 직접 쓰지 않는다. 오프라인 보상처럼 시간 기반 보상은 서버 시간을 기준으로 하기 때문이다([SERVER_DESIGN.md](SERVER_DESIGN.md) 1장 규칙 3). 지금은 해당 코드가 없어 규칙만 둔다.

## 7. 입력 차단 (InputBlocker)

```csharp
using (inputBlocker.Acquire("StageTransition"))   // 스코프를 벗어나면 자동 해제
{
    await fade.PlayAsync();
}
```

- 참조 카운트: 여러 곳에서 동시에 걸어도 마지막 해제 때 풀린다.
- 스코프 기반 해제: 예외가 나도 잠긴 채 남지 않는다.
  - **코루틴의 지역변수로 `using`하지 않는다.** `StopCoroutine`이나 오브젝트 파괴로 끊기면 `finally`가 실행되지 않는다. `async` + `destroyCancellationToken`에서 쓰거나, 수명이 있는 객체가 필드로 들고 `OnDisable`에서도 해제한다.
- 지연 스피너: 차단은 즉시, 스피너는 일정 시간(화면 설정의 스피너 지연, 0.3초) 넘을 때만 표시해 깜빡임을 없앤다. 스피너의 모양(그림, 크기, 색, 회전 속도)은 프리팹 `InputSpinner`(UIRoot가 참조, 2026-11-28, [CONFIG_DESIGN.md](CONFIG_DESIGN.md) 10장).
- 이유 기록 + 타임아웃 경고: 영구 잠금 디버깅용.
- 사용처: 창 전환(자동), 화면 페이드(현재 `FadeController`의 `blocksRaycasts`를 대체), 서버가 필요한 명령(결제 등, 생길 때) 대기, 튜토리얼(전체 차단에 구멍 하나를 뚫는 변형, 2차 이후).

## 8. 성능

- 창 단위 Canvas (4-4 참고).
- 매 프레임 바뀌는 위젯(쿨다운 게이지)의 서브 Canvas 분리는 프로파일러 측정 후 적용. → (2026-11-28 측정: 스킬 탭의 UI 갱신이 0.48ms로 탭 없음보다 0.2ms 많은 정도라 하지 않는다. 다시 볼 때: 기기에서 UI 갱신이 1ms를 넘을 때)
- 긴 목록 재사용 스크롤은 목록이 길어질 때 도입.

## 9. 단계

| 단계 | 내용 |
|---|---|
| **0단계 (게임 쪽 선행)** | GameInitializer와 GameSession(10-2), `GameNumber`(10-3). 게임 동작이 바뀌지 않는 리팩터, UI 작업과 별도 커밋 |
| **1차 (뼈대)** | 반응형 타입과 모델 전환, UIRoot와 `UISortBand`, WindowManager(옵션 기반 창, 스택, 정렬, 뒤로가기, Tick), 창 수명 주기와 타입 있는 인자, WindowRegistry, InputBlocker, View/Presenter와 구독 자동 해제, 기존 패널 이관 |
| **2차 (서비스)** — 구현 2026-11-26(10-6) | DialogService, ToastService, 공용 버튼(`UIButton`: 사운드, 연타 방지, 차단 인지 → 구현에서 "한 프레임에 클릭 하나"로 정리, 11장), RedDot, 해금(탭 잠금 이관), 디버그 도구(창 스택·입력 차단 이유 오버레이. 치트 메뉴는 개발자 도구로 앞당겨 만들었다, [DEV_TOOLS.md](DEV_TOOLS.md)) |
| **3차 (품질)** — 일부 구현(어셈블리 분리 2026-11-27, SafeArea·하단 UI 영역 2026-11-28, 10-7) | 전환 애니메이션, SafeArea, 하단 UI 영역을 `PlayAreaBounds`에 전달, 재사용 스크롤, 서브 Canvas, Addressables 로더, 현지화, 어셈블리 분리 |
| **4차 (서버 판정 기능: 가챠)** — 구현 2026-11-28(1~5단계, SERVER_DESIGN 8-14·8-15. S24 확인도 같은 날) | 서버가 판정하는 첫 기능으로 가챠를 붙이고, 그 기능과 함께 서버 대비 부품을 만든다: `FakeGameServer`(지연·실패율·타임아웃 조절), `ServerCommandService`(요청 ID, 재시도, 타임아웃), `ServerOwnedState`와 전용 저장 DTO, 비동기 명령 + InputBlocker + 지연 스피너, 실패/재시도 안내, 오프라인 안내(버튼은 비활성화 대신 모양만 불가로 바뀜, SERVER_DESIGN 8-9). 상세는 [SERVER_DESIGN.md](SERVER_DESIGN.md) 3·5장, **상세 설계는 SERVER_DESIGN 8장**(2026-11-27, UI는 8-9) |

**1차 진행 방식은 수직 슬라이스.** `SkillManagePopup` 하나를 Registry 로드 → WindowManager → Presenter → 반응형 구독/자동 해제 → InputBlocker까지 처음부터 끝까지 새 구조로 통과시켜 인터페이스를 확정한 뒤, 나머지 창을 옮긴다.

3차 항목 보충:
- **SafeArea:** 보정은 창의 콘텐츠 루트와 HUD/탭바의 콘텐츠에 적용한다. Canvas 루트, 딤, 전체 화면 배경은 보정 밖에 둔다. 루트에 걸면 노치와 홈 인디케이터 쪽에 어두워지지 않은 띠가 남기 때문이다. 구현은 10-7(창의 "내용 칸"과 HUD Canvas에 적용, 하단 UI 영역과 함께).
- **현지화:** 지금은 `"Stage {n}"`, `"Lv."` 같은 문자열이 코드에 박혀 있다. 표시 문자열은 Presenter의 포맷팅에서만 만든다는 규칙을 1차부터 지키면, 나중에 Unity Localization을 그 한 곳에 연결하면 된다.
- **부트 씬:** 지금은 씬이 하나라 GameInitializer가 씬 수명이어도 된다. 타이틀/로그인 씬이 생기면 앱 수명(세이브 저장소, 설정)과 게임 수명(세션, UI)으로 나눈다.
- **4차 가챠를 따로 두는 이유:** 가짜 서버만 먼저 만들면 부르는 코드가 없어 검증할 수 없는 죽은 코드가 된다. 서버가 판정하는 기능 하나와 함께 만들어야 비동기 명령, 입력 차단, 요청 ID, 실패와 재시도가 실제로 돌아간다. 정한 것(SERVER_DESIGN 8-13): 결과물은 장비(보유 효과), 재화는 보석(서버 소유), 지급은 처음 지급 + 무료 보석 + 개발자 도구.
- **4차의 UI(SERVER_DESIGN 8-9, 8-15):** 서버 명령은 이 문서의 원칙(10-1 "UI가 결과를 기다려야 하는 명령만 비동기", 7장 입력 차단, 10-6 토스트·확인창·`UIButton.Available`)을 그대로 쓴다. 명령마다 Presenter가 따로 짜지 않고 `ServerCommandFlow` 한 곳(결과까지 입력 차단 → 성공은 알리지 않음, 거절은 이유 토스트, 결과를 모르면 확인창: 다시 시도 = 같은 요청 ID, 취소 = 상태 조회)이 규칙이다. 기다리는 모양은 창의 `Closed`와 같은 `Awaitable`(신호는 게임 층 `AwaitableSignal<T>`로 옮겨 창과 서버 명령이 같이 쓴다). 상점·장비 탭은 Tab, 결과 창은 ModalPopup이고, 상점 탭 레드닷은 무료 보석(서버 시각 추정)이다.
- **어셈블리 분리:** 끝났다(2026-11-27, 전투 5-C, [COMBAT_ARCHITECTURE.md](COMBAT_ARCHITECTURE.md) 13절). `Core ← Simulation ← Game ← View ← UI ← App` 한 방향이라 "모델은 UI를 모른다"를 컴파일러가 강제한다. 반응형은 Core에 있다.

## 10. 게임 쪽 선행 결정

### 10-1. UI 명령은 동기 + 결과 반환

UI 명령이란 UI가 게임 모델에 보내는 요청이다: 업그레이드, 레벨업, 스킬 학습/장착/해제, 보스 도전.

- **창 API(6-3)와 다른 것이다.** 창 열기는 UI 자신이 시간이 걸리는 일(프리팹 로드, 전환 애니메이션 — 3차에 확정적으로 들어옴)이라 비동기 모양으로 잡는다. 명령은 로컬이 즉시 판정하므로 동기다. 기준은 같다: **"실제로 시간이 걸리는 일이 생길 것이 확실한가."**
- 서버 권한 구조로 바꾸는 일은 판정 로직 서버 이동, 응답 대기 중 상태, 실패 롤백, 오프라인 보상 계산까지 바뀌는 전체 구조 변경이다. UI 모양은 그중 작은 부분이라 미리 비동기로 잡아도 얻는 것이 적다. 반대로 지금 비동기로 하면 실제로 실행되지 않는 경로(응답 사이 상태 변화, 실패 처리)를 검증 없이 안고 간다.
- 서버가 꼭 필요한 명령(결제, 가챠 등)이 생기면 **그 명령만** 비동기로 만든다. 변경 범위는 그 명령의 호출부다.
- 결과는 실패 이유를 담는다. 지금 `PlayerController.TryUpgrade`는 `bool`이라 "최대 단계"와 "골드 부족"을 구분하지 못한다 → 예: `UpgradeResult { Success, MaxLevel, NotEnoughGold }`. UI는 이유별로 안내한다.
- 서버가 생겨도 이 결정은 유지된다. 동기/비동기를 가르는 기준은 "서버가 있는가"가 아니라 **"UI가 결과를 기다려야 하는가"**다. 업그레이드처럼 자주 누르는 명령은 서버가 있어도 클라이언트가 즉시 판정하고 서버는 검증만 하며, UI가 결과를 기다려야 하는 명령(가챠, 결제 등)이 생기면 그 명령만 비동기로 한다. 상세는 [SERVER_DESIGN.md](SERVER_DESIGN.md).

### 10-2. 진행도는 GameSession이 소유하고 GameInitializer가 생성한다

**현재:**
- `PlayerController.Awake()`가 세이브를 로드하고 `PlayerStats`를 초기화한다. 밸런스 데이터(`statData`, `upgradeConfig`)도 캐릭터 프리팹의 필드다.
- 골드는 `GameManager`(`GoldWallet`), 스테이지는 `StageManager`가 들고 있어 세이브 파일 하나에 주인이 셋이다. `SaveGame()`이 세 곳에서 값을 모아 `player.SaveData`에 써넣는다.
- UI 패널은 열릴 때 `GameManager.Instance.GetPlayer()`로 모델을 찾는다.
- 업그레이드 규칙(골드 차감 + 스탯 증가)이 캐릭터(`PlayerController.TryUpgrade`)에 있고 `GameManager.Instance.Wallet`에 직접 접근한다.

**문제:** 진행도의 수명이 캐릭터 오브젝트에 묶여 있고(캐릭터 교체/씬 재로드 시 위험), 생성 순서가 여러 `Awake`/`Start`의 암묵 규칙에 흩어져 있으며, UI가 싱글턴을 거쳐야만 모델에 닿아 주입할 수 없다.

**변경:**

```
GameInitializer.Start()  — 씬에 하나, [DefaultExecutionOrder(-1000)]로 다른 Start보다 먼저
  uiRoot.Prepare()                                     // 창 시스템만. 실패해도 안내할 수 있게 항상 먼저(3장)
  saveData = storage.Load()                            // 예외 → uiRoot.ShowSaveError, 중단
  session  = new GameSession(밸런스 데이터)              // PlayerStats, GoldWallet, 스테이지 진행
  session.Apply(saveData)                              // 로드도 Apply 경로로
  저장된 스테이지가 데이터에 없으면                         // → uiRoot.ShowSaveError, 중단(캐릭터를 만들기 전)
  player   = spawner.Spawn(session)                    // 캐릭터는 스탯을 읽기만
  gameManager.Initialize(session, player)
  uiRoot.BindGame(session, 서비스)
```

- **시작 실패는 월드를 만들기 전에 판정한다.** 세이브를 지키려고 멈추는 경우(읽지 못함, 저장된 스테이지가 데이터에 없음)는 세이브 오류 창으로 안내하고(10-4), 참조 누락과 플레이어 생성 실패는 개발 오류라 콘솔 에러만 낸다. 어느 경우든 `gameManager.Initialize`를 부르지 않으므로 저장 경로(종료·일시정지 저장 포함)가 아무것도 쓰지 않는다. `GameInitializer.Session`도 시작에 성공해야 생긴다.

- 저장 데이터 조립은 `session.ToSaveData()` 한 곳, 반대 방향은 `session.Apply(스냅샷)` 한 곳.
- **`Apply`는 객체를 새로 만들지 않고 값만 덮어쓴다.** Presenter들이 GameSession과 그 안의 반응형 값을 구독하고 있어서, 객체를 새로 만들면 구독이 옛 객체에 남는다. 값만 덮어쓰면 반응형 구조라 화면이 자동으로 따라온다(실행 중 교체를 처음 써 보고, 레벨·경험치가 아직 반응형이 아니라서 성립하지 않는 빈틈을 찾았다. 과도기 장치 `PlayerStats.OnReloaded`로 막아 두었다가, 전투 4-B에서 진행도 모델 전체가 반응형이 되어 없앴다. [DEV_TOOLS.md](DEV_TOOLS.md) T6, [COMBAT_ARCHITECTURE.md](COMBAT_ARCHITECTURE.md) 10-10). 세이브 로드와 서버 거절 시 되돌리기([SERVER_DESIGN.md](SERVER_DESIGN.md) 2장)가 같은 코드가 된다. GameSession 설계 자체에 관한 것이라 0단계에서 이렇게 만든다.
- 업그레이드 같은 게임 규칙 명령은 캐릭터에서 GameSession 쪽으로 옮긴다.
- 규칙: **다른 객체에 의존하는 초기화는 각자의 `Awake`/`Start`가 아니라 GameInitializer가 부르는 `Initialize()`에서 한다.**
- **Awake가 아니라 Start인 이유(구현 중 수정):** 처음에는 Awake로 적었으나, 그러면 다른 객체의 Awake(UI의 `OnGameStarted` 구독, 싱글턴 등록, `PlayAreaBounds`의 바닥 위치 계산)보다 먼저 돌 수 있다. 예: 게임 시작 알림이 HUD의 구독보다 먼저 나가 HUD가 안 뜨고, 플레이어가 바닥 위치 계산 전에 스폰된다. Unity 규약대로 "Awake = 자기 자신, Start = 다른 객체와 연결"로 나누고 실행 순서 -1000으로 다른 Start보다 먼저 돌게 했다.
- **이동속도는 캐릭터로 옮겼다(구현 중 결정).** `PlayerStats.RunSpeed`는 저장되지 않는 캐릭터 속성이라 "저장되는가" 기준에 따라 `PlayerController.RunSpeed`로 옮겼다.

**무엇을 옮기고 무엇을 남기나 — 기준은 "저장되는가":**

| 종류 | 예 | 주인 |
|---|---|---|
| 진행도 (저장됨) | 레벨, 경험치, 골드, 업그레이드 단계, 배운 스킬, 장착 슬롯, 스테이지 번호 | GameSession |
| 전투 상태 (저장 안 됨) | 현재 HP, 스킬 쿨다운, 현재 타겟, FSM 상태 | 캐릭터 |

기존 결정("스테이지 중간 진행도와 전투 중 HP는 저장 안 함")과 맞는다. HUD의 HP 바는 세션이 아니라 캐릭터의 HP를 구독한다.

**비용과 위험:**
- 바뀌는 곳: `PlayerController`, `PlayerSpawner`, `GameManager`, `StageManager` 일부, 밸런스 데이터 참조 위치, CLAUDE.md 저장 시스템 섹션.
- **세이브 파일 형식(DTO)은 그대로 둔다** → 마이그레이션 없음. 위험을 낮추는 핵심 조건이다.
- 밸런스 데이터 참조를 캐릭터 프리팹에서 옮길 때 인스펙터 재연결이 필요하다. 빠지면 조용히 null이 되므로 GameInitializer 시작 시 참조를 검증해 에러 로그를 낸다.
- 범위 밖: `GameDatabaseManager`(읽기 전용 정적 데이터), `PoolManager`(인프라)는 UI가 쓰지 않으므로 싱글턴을 유지한다. 모든 싱글턴 제거가 목표가 아니다.

**진행:** UI 1차 앞의 **0단계**로, 게임 동작이 바뀌지 않는 리팩터를 UI 작업과 별도 커밋 단위로 한다. 섞으면 문제가 생겼을 때 원인을 분리하기 어렵다. 반응형 전환은 기존 패널의 구독 방식까지 바뀌므로 0단계가 아니라 1차에서 패널 이관과 함께 한다. 검증: 플레이 모드에서 기존 세이브 로드 → 업그레이드 → 재시작 후 유지 확인.

### 10-3. 재화 숫자는 `GameNumber`

**현재:** 골드, 업그레이드 비용, 경험치, 숫자 포맷터(`NumberFormatUtility.Format(int)`)가 전부 `int`(최대 약 21억)다. 업그레이드 최대 단계가 29라 지금은 문제없지만(공격력 비용 `80 × 1.18^단계`가 2만 대에서 끝남), 최대 단계를 104로만 올려도 공격력 비용이 `int` 범위를 넘는다.

**결정:** 재화는 상한 없이 지수적으로 커지는 방치형 경제로 설계한다. 그래서 재화와 그에 엮인 수치를 `GameNumber` 구조체로 감싼다.

- **핵심은 표현이 아니라 감싸는 것.** API에는 `GameNumber`라는 이름만 노출된다. 내부는 `double`(약 10^308까지)로 시작하고, 부족해지면 "가수 + 지수" 방식으로 구조체 내부만 바꾼다.
- 1차에서 모델이 `ReactiveProperty<GameNumber>`로 바뀌기 전에 정해야 한다. 그 뒤에 바꾸면 Presenter, 파생 상태, 레드닷, 포맷터, 세이브까지 전부 다시 고쳐야 한다.
- 대상: 골드, 업그레이드 비용, 몬스터 처치 보상(런타임 값). 레벨/업그레이드 단계/슬롯 번호 같은 개수는 `int` 유지.
- **0단계 구현에서 범위를 좁힌 것:** 경험치는 `int`로 남겼다(필요 경험치가 엑셀 데이터 테이블 값이라 데이터 포맷까지 바뀌므로, 경제 규모가 실제로 커질 때 따로 한다). 몬스터 기본 보상(`MonsterData.goldReward`)도 데이터 테이블은 `int` 그대로 두고, 스테이지 배율을 곱한 런타임 보상만 `GameNumber`로 만든다 — 커지는 쪽은 배율이라 기본값은 작고, 데이터 쪽을 안 건드리면 `.asset` 직렬화 위험이 없다.
- 구조체 요건: 불변, 사칙연산과 비교 연산자, `IEquatable`(반응형 값의 같은 값 무시에 필요), 포맷터는 `NumberFormatUtility.Format(GameNumber)`로 이동.
- `double`의 한계: 약 9×10^15을 넘으면 1 단위 정확도가 사라진다. 방치형의 표시("1.2aa")와 구매 가능 비교에는 문제가 없는 수준으로 판단.

**직렬화 경계 — 저장/데이터 쪽은 기본 타입으로 둔다:**
- 세이브 DTO(`PlayerSaveData.gold`)와 데이터 테이블에는 `GameNumber`를 넣지 않는다(세이브는 `double`, 데이터 테이블은 위 이유로 `int` 유지). 구조체를 넣으면 YAML/JSON 모양이 중첩 구조로 바뀌어 기존 값이 조용히 사라진다(CLAUDE.md "직렬화 함정"). 런타임 모델에서만 `GameNumber`로 바꾼다.
- `int` → `double` 타입 변경도 위험 지점이었다. **확인 결과:** `JsonUtility`가 예전 형식(`"gold":12345`)을 `double` 필드로 그대로 읽는다(배치 모드에서 확인). 데이터 테이블은 타입을 안 바꿨으므로 `.asset` 확인은 불필요.

### 10-4. 시작 실패: 세이브 오류 창 (2026-11-26 구현)

세이브를 지키려고 시작을 멈췄을 때 그 사실을 알린다. 첫 System 구분 창이라 3장의 두 단계 준비와 6-4의 스택 규칙을 이 작업에서 함께 만들었다. 전에는 콘솔 에러만 남고 탭바가 눌렸으며(캐릭터 탭이 없는 세션에 접근해 예외), 스테이지가 데이터에 없을 때는 캐릭터가 서 있는 채로 멈췄다.

| 결정 | 이유 |
|---|---|
| 창은 `SaveErrorWindow`(View) + `SaveErrorPresenter` + `SaveErrorArgs`(`Assets/Scripts/UI/SaveError/`). System 구분, 모달, 바깥 터치와 뒤로가기로 닫지 않음(뒤로가기는 먹는다). Presenter에 닫는 길이 없다(`IWindowContext`를 쓰지 않는다). 버튼은 "게임 종료" 하나, 종료 함수는 UIRoot가 주입(빌드 `Application.Quit`, 에디터는 플레이 종료) | 모달 딤(System −1칸)이 밑의 HUD·탭바 터치를 모두 막고, 모달이 떠 있으면 키보드 이동도 꺼진다. "닫히지 않고 탭바를 막는다"가 새 장치 없이 기존 옵션으로 된다. 탭 전환도 System을 닫지 않는다(6-4) |
| 글: 제목 "진행도를 불러오지 못했습니다", 본문 "세이브 파일을 읽을 수 없어 게임을 시작하지 않았습니다. 세이브 파일은 바꾸지 않았습니다.", 작은 글씨로 이유 한 줄. 버튼 글까지 전부 Presenter가 만든다(9장 현지화) | 사용자에게 가장 중요한 정보는 "진행도는 안전하다"이다. 이유 줄은 문의와 디버깅용 |
| 이유 줄: 검사기의 손상 메시지(`InvalidDataException`)는 그대로, 그 밖의 예외(읽기 오류 등)는 형식 이름만("읽기 오류 (IOException)"). 스테이지가 없으면 "저장된 스테이지가 게임 데이터에 없음 (스테이지 N)". 인자는 표시 문자열이 아니라 이유 종류(`SaveErrorKind`)와 예외·스테이지 번호를 든다 | 파일 경로는 화면에 내지 않고 로그에만 남긴다(PC 사용자 이름이 들어 있다). .NET 입출력 예외의 메시지에는 경로가 들어 있다 |
| 멈추는 경우는 둘: ① `Load()` 예외(손상, 읽기 오류) ② 저장된 스테이지가 데이터에 없음. 둘 다 "세이브를 지키려고 시작하지 않는" 경우라 같은 창을 쓰고 이유만 다르다. ②는 플레이어 스폰 **앞에서** 판정한다. 참조 누락과 플레이어 생성 실패는 개발 오류라 창 없이 콘솔 에러만 | 실패는 월드를 만들기 전에 판정한다. 개발 오류에서는 창을 띄울 UI가 없을 수도 있다 |

**실패 상태에서 남는 것:**

| | 동작 | 근거 |
|---|---|---|
| 저장 | 아무것도 쓰지 않는다(종료·일시정지 포함) | `GameManager.Initialize`를 부르지 않는다 |
| HUD, 보스 버튼, 스테이지 안내 | 보이지 않는다 | Presenter가 없으면 숨는 규칙(3장). 보스 버튼은 프리팹 기본이 켜짐, 스테이지 안내는 씬에 "Stage 1"이 보이는 채로 저장돼 있어 같은 규칙을 넣었다 |
| 탭바 | 보이지만 딤 밑이라 눌리지 않는다 | 모달 딤 |
| 개발자 도구 | 없다(`Initialized`를 내지 않는다) | 복원·새로 시작은 세션이 있어야 하는 길(`LoadSnapshot`)이다 |
| 전투, 흐름, 페이드 | 없다 | `BindGame`을 부르지 않는다 |

**범위 밖이었던 것(2026-11-29 했다, 10-8):** 복구 수단(백업으로 되돌리기, 확인받고 새로 시작 — 새로 시작은 손상된 원본을 지우지 않고 보관하는 방식)과 다시 시도. 아래 표의 "버튼은 게임 종료 하나"는 10-8에서 바뀌었다.

**구현하면서 정한 것(승인된 설계에서 구조는 그대로, 세부만):**
- 이유 줄의 예외 처리(위 표 셋째 줄): 설계는 "예외 메시지"였으나 .NET 입출력 예외 메시지에 경로가 들어 있어 "경로를 화면에 내지 않는다"와 부딪혔다. 검사기 메시지만 그대로 보인다.
- 스테이지 판정은 세션을 만든 뒤(세션이 정규화한 번호로), 스폰 앞에서 한다. `GameInitializer.Session`은 성공 뒤에만 공개해서 실패 상태 = 세션 없음이 모든 실패 경로에서 성립한다.
- 보스 버튼(프리팹 기본 켜짐)뿐 아니라 스테이지 안내도 씬에 "Stage 1"이 보이는 채로 저장돼 있어 같은 숨김 규칙을 넣었다.
- 제목은 한 줄 + 자동 크기(28~46pt). 처음 만든 46pt 줄바꿈 제목이 S24에서 "못했습 / 니다"로 끊겼다. TMP 한글 줄바꿈 규칙(`TMP Settings`의 Modern Hangul Line Breaking)이 프로젝트 전체에서 꺼져 있어 본문도 단어 중간에서 끊긴다 — 전체 글에 영향을 주는 설정이라 이 작업에서는 바꾸지 않았다([TODO](TODO.md) "UI").
- 테스트용 창은 `IdleGameProtoType.TestSupport` 어셈블리에 둔다(5-7).

**검증** (2026-11-26. 테스트·플레이는 검증용 사본 에디터, `claude` 세이브 프로필과 경고 확인)

| 항목 | 결과 |
|---|---|
| EditMode 테스트 | 215개 모두 통과(기존 196 + `WindowManagerTests` 10 + `SaveErrorPresenterTests` 9). 사본에서만 스택 자리 옮기기와 로드 중 닫기 기준을 빼 옛 동작으로 돌리면 새 규칙을 보는 5개가 실패한다(구분 순서 삽입, 로드 중 창의 자리 이동, 순서가 바뀐 로드, 로드 중 받은 기준) |
| 사본 플레이 ① 손상 세이브(JSON 잘림) | 창이 System 9000, 딤 8999. 세션 없음, 캐릭터 없음. HUD·보스 버튼·스테이지 안내 숨김. 탭 버튼 3곳과 HUD 자리의 레이캐스트가 모두 딤(`DimImage`)에 먼저 맞음. 키보드 이동 꺼짐. 뒤로가기(`UIRoot.HandleBack`) 3번에도 창이 남고 레거시 탭도 그대로. "게임 종료"로 플레이 종료. 종료 저장 경로를 지난 뒤 세이브 SHA-256 동일. 콘솔 에러는 의도한 1건뿐 |
| 사본 플레이 ② 스테이지 999 | ①과 같고, 이유 줄이 "저장된 스테이지가 게임 데이터에 없음 (스테이지 999)", 캐릭터를 만들지 않음(전에는 서 있었다). 해시 동일 |
| 사본 플레이 ③ 정상 세이브 | 평소대로 시작(레벨 5, 스테이지 2, HUD 표시, 오류 창 없음). 뒤로가기로 스킬 창 닫힘, 탭 전환으로 스킬 창 닫힘(`CloseBelow`), 보스 버튼은 도전 가능해지면 Presenter가 켬, 스테이지 안내 재생 후 숨음. 에러 0 |
| Android S24(개발 빌드, 사본에서 빌드) | 기기 세이브를 먼저 받아 두고(SHA-256 `79476d71…`) 앞 60바이트만 남긴 손상본을 넣어 실행: 창이 뜨고(세로 화면, 탭바는 딤 밑), 뒤로가기 키 3번에도 앱과 창이 그대로, 탭바(캐릭터·스킬·동료 자리)를 눌러도 아무것도 열리지 않고 예외 없음(전에는 캐릭터 탭이 예외를 냈다). "게임 종료"로 프로세스 종료, 손상본 해시(`b3e06dd7…`) 그대로. 제목 수정 뒤 다시 빌드해 같은 순서를 두 번 더 했다: 한 번은 첫 종료 탭이 반응하지 않았고(그 무렵 창 크기 재설정 로그, 원인 미확정) 두 번째 탭에 1초 안에 종료, 다른 한 번은 첫 탭에 0.2초 만에 종료. 끝나고 원본을 앱 권한(`run-as`)으로 되돌려 주인·권한·해시가 처음과 같음을 확인 |
| 한계 | 창 없는 사본 에디터는 게임 뷰를 캡처할 수 없고(화면 640×480), 키 입력 흉내가 Input System 액션까지 닿지 않아 뒤로가기는 `UIRoot.HandleBack`을 직접 불렀다. 화면과 실제 뒤로가기 키는 S24에서 봤다. 스테이지 999는 에디터에서만 봤다(기기에서는 손상본만) |

### 10-5. 탭 2개 이관 (2026-11-26 구현, UI 1차 끝)

옛 `UIManager`(탭 스택)와 `UIBase`/`UITabPanel`을 지우고, 탭 두 개를 창으로 옮겼다. 이제 창은 전부 WindowManager가 열고 닫고, 두 시스템을 잇던 UIRoot의 "이관 기간 연결"이 없다.

| 결정 | 이유 |
|---|---|
| **탭 = Exclusive 창**(`WindowOptions.Tab`: Window 구분, `Stack = Exclusive`, 모달 아님, 뒤로가기로 닫힘). 스택 방식은 bool이 아니라 6-1의 "스택 방식" 축 그대로 `WindowStackMode { Overlay, Exclusive }` | 6-4의 원안(탭 = Exclusive, 팝업 = Overlay). 닫는 시점과 대상은 6-4의 규칙 |
| **탭바 = HUD 위젯**(View `TabBar` + `TabBarPresenter`, `UIRoot.BindHudWidgets`). 다른 탭 → 연다. 같은 탭 → 화면 비우기(`CloseBelow(System)`, 예전 `ToggleTab` → `CloseAll`과 같음). 뒤로가기 → WindowManager 하나 | 탭바는 항상 보이는 씬 위젯이라 창이 아니다. "같은 탭 다시 누름"은 탭 전환과 같은 화면 이동이라 탭 위에 뜬 창도 같이 닫는다 |
| **지금 탭 = Presenter가 연 탭 창 가운데 아직 닫히지 않은 마지막 것**(핸들의 `Closed`로 따라온다). 새 탭을 여는 동안(이전 탭이 Exclusive로 닫히는 동안)은 다시 계산하지 않는다 | "지금 탭" 값을 손으로 맞추면 뒤로가기·로드 실패·밖에서 닫힘마다 맞춰야 한다. 로드가 같은 자리에서 끝나면 이전 탭이 닫히는 순간 새 핸들이 아직 없어 "탭 없음"이 잠깐 지나간다(테스트로 재현) |
| **잠금 = 창이 연결되지 않은 탭.** UIRoot가 탭 → 여는 함수 표를 탭바 Presenter에만 넘긴다. 잠금 데이터(`isUnlockedByDefault`)는 없앴다 | 잠긴 4개(장비, 동료, 모험, 상점)는 모두 내용 창이 없었고, 열린 2개는 모두 창이 있었다. 상점은 프리팹 기본(열림)과 씬 덮어쓰기(잠김)가 달랐다. 탭 창을 여는 길이 그 표뿐이라 잠금 우회가 구조적으로 없다. 게임 규칙 해금은 2차 "해금"(5-8: 게임 쪽 상태를 Presenter가 구독) |
| **선택 강조:** Presenter가 `SetSelected(탭)`, 모양은 버튼 배경색 하나(프리팹의 `selectedColor`) | 상태는 토글에 어차피 필요했다. 모양은 2차 이후 |
| **탭 창**: `CharacterTabWindow` + `CharacterTabPresenter`(옛 `StatUpgradePanel`), `SkillTabWindow` + `SkillTabPresenter`(옛 `SkillSlotBar`). 스크립트는 `.meta` GUID와 직렬화 필드 이름을 유지해서 프리팹 참조가 그대로다. `GameManager.Instance`를 찾지 않는다 | 5-7 |
| **업그레이드 "다음" 값 = `PlayerStats.PreviewUpgrade(종류)`**(실제 능력치와 같은 계산을 단계 +1로). float 표시 API 4개(`GetCurrent/NextStatValue`, `IUpgradeStat.GetCurrent/NextValue`)를 지웠다. 표시는 Presenter: HP·공격력 `NumberFormatUtility`(1000 이상이면 "1.2K"), 공격 간격은 초당 횟수 0.00 | 예전 `GetNextValue` 세 개가 능력치 공식을 따로 다시 썼다(HP +20, 공격력 +3, 간격 max(0.1, −0.02)). 공식이 바뀌면 화면만 조용히 틀린다. 단계는 `long`으로 세어 int 최대 단계에서도 +1이 넘치지 않고, 공격 간격은 예전과 같은 float 계산이라 전투 시각이 비트 단위로 그대로다 |
| **탭 창의 배치:** 프리팹 루트(View)는 HUD의 탭 내용 영역(화면 아래 10.5~35% = `BottomUIRoot` 0~0.35 × `TabContent` 0.3~1)에, 내용(`Panel`)은 그 안에 씬에 있던 여백 그대로. 흰 배경(`TabContent`)은 HUD에 남는다. (2026-11-28 바뀜: 자리는 창의 영역 `WindowRegion.TabContent`가 정하고 프리팹 루트는 꽉 채움, 10-7) | 다른 창 프리팹과 같은 모양(루트가 화면 위 자리). 탭 내용은 Window(2000)라 HUD(1000) 위에 그려지지만 겹치는 HUD 요소가 없다(HUD는 화면 위쪽 66% 이상) |
| 씬: 두 패널을 프리팹으로 빼고 `WindowRegistry`에 등록, `UIManager` 컴포넌트를 지우고 그 오브젝트 이름을 `HudRoot`로 | 남는 것은 HUD Canvas들과 `FadeController` |

**알려진 한계:**
- (해결, 2026-11-28, 10-7) 하단 UI 비율이 세 곳(`BottomUIRoot`, 탭 창 프리팹, `PlayAreaBounds.bottomUiScreenRatio`)에 있다. 3차 "하단 UI 영역을 `PlayAreaBounds`에 전달"에서 한 곳으로 모은다([TODO](TODO.md) "UI").
- 업그레이드 스탯을 더하는 것은 `IUpgradeStat` 하나로 끝나지 않는다: 세이브 필드(형식 변경), `ComputeCombatStats`(효과), 표시(`FormatStat`), 프리팹 목록. 예전 문서의 "구현체 하나 + 등록"은 사실이 아니었다(효과가 `ComputeCombatStats`에 고정돼 있었다).

**검증** (2026-11-26. 테스트·플레이는 검증용 사본 에디터, `claude` 세이브 프로필과 경고 확인. 사본 지문 `fb32f7fa2369`)

| 항목 | 결과 |
|---|---|
| EditMode 테스트 | 253개 모두 통과(기존 215 + 새 38: `WindowManagerTests` Exclusive 7, `TabBarPresenterTests` 10, `CharacterTabPresenterTests` 11, `SkillTabPresenterTests` 7, `PlayerStatsTests` 미리보기 3). 사본에서만 규칙을 빼 보면 그 규칙을 보는 테스트가 실패한다: 요청 순번 거르기를 빼면 `Exclusive_KeepsWindowsRequestedAfterIt`, 여는 동안 다시 계산하지 않기를 빼면 `TapOtherTab_ClosesPrevious_WithoutPassingThroughNone` |
| 사본 플레이 | 탭바: 캐릭터·스킬 열림, 4개 잠김. 캐릭터 탭 → 창이 Window 2000에 열리고 선택 표시. 머리("Lv. 1", 경험치)와 줄("100 → 120", 비용 50). 골드로 HP 업그레이드 → 골드 차감, "Lv.2", "120 → 140", 최대 HP 120. 같은 탭 → 닫힘. 스킬 탭 → 슬롯 5개, 관리 버튼 → 스킬 관리 창 3000, 딤 2999. 그 상태에서 탭 버튼 자리를 누르면 맨 앞이 딤이다. 뒤로가기 → 관리 창, 다음 뒤로가기 → 탭. 탭 내용 가운데는 탭 창(2000)이 HUD 배경(1000)보다 앞. 스킬 → 캐릭터 전환, 잠긴 상점은 반응 없음, 빈 스택의 뒤로가기는 아무 일 없음. 콘솔 에러 0 |
| Android S24(개발 빌드, 사본에서 빌드) | 기기 세이브를 먼저 받아 두고(SHA-256 `79476d71…`) 실제 터치와 뒤로가기 키로 같은 순서: 잠금 표시, 캐릭터 탭이 탭 내용 영역에 열림(선택 강조), HP 업그레이드가 바로 반영("120 → 140", 비용 57), 같은 탭으로 닫힘, 스킬 탭(슬롯 5칸, "스킬 설정"), 스킬 관리 창과 딤, 딤 위에서 탭바를 누르면 관리 창만 닫히고 스킬 탭은 남음, 뒤로가기 키로 스킬 탭 닫힘, 스킬 → 캐릭터 전환, 잠긴 상점 무반응, 뒤로가기 두 번(두 번째는 빈 스택)에도 앱이 앞에 남음. 에러·예외 로그 0. 끝나고 원본 세이브를 앱 권한(`run-as`)으로 되돌려 주인·권한·해시가 처음과 같음 |
| 한계 | 사본 에디터(창 없음)에서는 창을 연 그 프레임에 레이캐스트하면 새 그래픽의 `depth`가 아직 -1이라 잡히지 않는다(처음에 딤이 없는 것처럼 보였다). 프레임을 넘겨 다시 봤다. S24에서는 다른 앱의 떠 있는 창이 화면 위쪽을 덮고 있었다. 캡처 몇 장에서 약 30초 동안 전투 그림이 그대로였는데, 그동안 UI는 반응했고 에러·포커스 변화 로그가 없었으며 그 뒤 골드·경험치는 계속 올랐다. 원인은 확정하지 못했다(탭 변경은 전투를 건드리지 않는다) |

### 10-6. 2차: 서비스 (2026-11-26 구현)

확인창, 토스트, 공용 버튼, 레드닷, 해금, UI 상태 표시. 네 단계(① 토스트·확인창·종료 확인 → ② UIButton → ③ 해금·레드닷 → ④ UI 상태 표시)로 나눠 만들었다. 단계마다 따로 커밋할 수 있는 크기이고, 앞 단계가 뒤 단계의 수단이다(실패 안내 = 토스트, 실패 안내까지 닿으려면 버튼이 "모양만 불가"여야 한다).

**토스트·확인창·뒤로가기**

| 결정 | 이유 |
|---|---|
| **토스트는 창이 아니라 UIRoot의 층 하나**(`UISortBand.Toast` 4000, GraphicRaycaster 없음). 규칙은 `ToastService`(순수 C#), 모양은 `ToastView` 프리팹(보이는 시간도 연출이라 프리팹이 갖는다). 세션 없이 쓸 수 있게 `Prepare`에서 만든다 | 창이면 스택에 들어가 뒤로가기를 먼저 먹고, 같은 창은 `AlreadyOpen`으로 거절되며, 열 때 입력이 막힌다. 토스트는 화면 이동도 입력도 아니다 |
| **한 번에 하나, 새 글이 지금 글을 바꾸고, 마지막 Show부터 시간을 센다**(화면 시간). 대기열 없음 | 대기열이면 연타했을 때 안내가 줄을 서서 늦게 나온다. 누른 것에 대한 답은 바로 보여야 한다. 같은 글을 연타하면 토스트 하나가 다시 나타나는 연출만 한다 |
| **확인창 = 6-3 원안 그대로**: `bool ok = await dialogs.Confirm(new ConfirmArgs(제목, 본문, 확인 글, 취소 글))`. `ConfirmDialogWindow`(ModalPopup) + `ConfirmDialogPresenter`. `DialogService`가 창의 결과 다섯 가지를 bool 하나로 바꾸는 유일한 곳(확인만 true, 취소·뒤로가기·바깥 터치·열기 실패는 false) | 부르는 쪽이 상태를 고르지 않는다. Presenter는 WindowManager 대신 `IDialogService`를 받아 가짜로 시험된다 |
| **확인창은 한 번에 하나.** 이미 떠 있으면 나중 질문은 false + 경고 | WindowManager는 같은 창을 둘 열지 않는다. 모달이라 사용자 입력으로는 겹치지 않는다. 창 타입당 여러 인스턴스는 쓰는 곳이 생길 때 |
| **뒤로가기 = `BackNavigator`(순수 C#)**: 입력 차단 중 무시 → 맨 위 창(`WindowManager.Back`) → 창이 없으면 종료 확인창 → 확인이면 종료(종료 저장은 기존 `OnApplicationQuit`) | 확인창도 스택의 창이라 "확인창이 떠 있을 때 뒤로가기 = 닫기"를 따로 짤 것이 없다. 여는 중인 창이 뒤로가기를 먹으므로 연타해도 확인창이 둘 뜨지 않는다. 세이브 오류 창은 지금처럼 뒤로가기를 먹는다 |
| **실패 안내**: 명령의 결과 → Presenter가 문장 → 토스트. `TryLevelUp`은 bool에서 `LevelUpResult`(성공, 경험치 부족, 최대 레벨)로. 업그레이드(골드 부족, 최대 단계), 레벨업, 학습("Lv.3부터 배울 수 있습니다"), 잠긴 탭("Lv.2부터 열립니다", "스테이지 3부터 열립니다", 내용 없음 "준비 중입니다"). 성공은 알리지 않는다 | 10-1. 성공은 화면이 상태를 따라온다. 숫자 뒤 조사(이/가)가 숫자마다 바뀌지 않게 "부터"를 쓴다 |
| TMP 한글 줄바꿈 규칙을 켰다(`m_UseModernHangulLineBreakingRules`) | 확인창 본문처럼 여러 줄 한글이 처음 생겼다. 10-4에서 미룬 것이다 |

**UIButton (화면 UI의 모든 버튼, `Button` 상속)**

| 결정 | 이유 |
|---|---|
| 기존 `Button`은 같은 컴포넌트의 스크립트만 `UIButton`으로 바꿨다(UI 프리팹 9개, 탭 버튼·확인창 포함). 딤과 스킬 목록 항목(전에는 `IPointerClickHandler`)도 UIButton. 그냥 `Button`이 UI 프리팹이나 씬에 남으면 테스트가 실패한다 | 상속이라 직렬화 필드가 같아서 설정과 참조(fileID)가 그대로 남는다. 규칙을 지나지 않는 클릭이 없어야 규칙이 성립한다 |
| **한 프레임에 UI 클릭 하나**(`UIClickGate`, 모든 UIButton 공통). 꺼진 버튼의 클릭은 프레임을 차지하지 않는다. 시간 간격 연타 방지는 두지 않는다 | 원안의 "연타 방지"를 시험했다: 명령은 모델이 검사하고(두 번째 레벨업·학습은 실패로 돌아온다), 창 열기는 `AlreadyOpen`과 입력 차단이 막아서 시간 간격이 막을 것이 없다(1장 원칙대로 시스템이 이미 막는다). 남은 틈은 같은 프레임이다: 씬 EventSystem은 손가락마다 따로 처리하고(`m_PointerBehavior` 0), 같은 프레임에 켠 그래픽은 그려지기 전이라 레이캐스트에 잡히지 않는다(`depth` -1). 첫 손가락이 모달을 연 그 프레임에 둘째 손가락이 밑의 버튼을 누를 수 있다. 업그레이드처럼 빠르게 누르는 버튼은 그대로 빠르게 눌린다 |
| **입력 차단을 버튼마다 묻지 않는다**(원안 변경, 11장) | 차단 중 입력은 다음 프레임부터 차단막·딤(터치)과 `sendNavigationEvents`(키보드)가 이미 막는다. 남는 틈은 위의 프레임 규칙이 막는다. 버튼마다 물으려면 차단기를 정적으로 찾아야 했다(HUD 버튼은 UIRoot 밑에 없어 주입할 길이 없다) |
| **소리**: 버튼마다 소리 종류(`UIButtonSound`, 기본 Click, 딤은 None), 받아들인 클릭을 정적 사건 `UIButtonEvents.Clicked`로 내보내고 재생은 `UISoundPlayer` 한 곳(종류 → 클립 표 `UISoundSet` 에셋) | 버튼은 프리팹·View·목록 항목이 만들고 HUD는 UIRoot 밑에 없어서 재생기를 넘길 길이 없다. `GlobalCombatEvents`(풀에서 나오는 몬스터)와 같은 이유로 5-3의 정적 버스 예외에 넣었다: 밖으로 내는 사건만 정적이고, 버튼이 정적으로 무엇을 묻는 길(위의 차단 확인)은 두지 않는다. 프로젝트에 오디오 파일이 없어 지금은 소리가 나지 않는다(클립을 넣으면 코드 수정 없이 난다) |
| **`Available`(모양만 불가)**: 꺼진 것처럼 보이지만 클릭은 전달한다. 업그레이드·레벨업 버튼이 쓴다. 정말 눌리면 안 될 때만 `interactable`을 끈다 | 꺼 두면(`interactable = false`) 누를 수 없어 실패 이유를 보여 줄 길이 없다(10-1) |

**해금과 레드닷**

| 결정 | 이유 |
|---|---|
| **해금의 주인은 게임 쪽**: `GameSession.Unlocks`(`ContentUnlocks`)의 `IsUnlocked(콘텐츠)`(파생 상태)와 `ConditionOf(콘텐츠)`(안내 문장용). 조건은 None / `PlayerLevel` ≥ N / `StageReached`(저장된 스테이지 번호 ≥ N) | 5-8. "클리어"가 아니라 "도달"인 이유: 마지막 스테이지는 깨도 같은 스테이지라 클리어를 진행도로 알 수 없다 |
| **해금은 저장하지 않는다**(이미 저장되는 레벨·스테이지 번호에서 계산) | 세이브 형식이 바뀌지 않아 기존 세이브가 깨지지 않고(CLAUDE.md "저장 시스템" ⚠️), 진행도 교체·롤백(`Apply`)에 저절로 맞는다. 대가: 진행도가 내려가면 다시 잠긴다. "한 번 열리면 계속"인 조건(구매, 튜토리얼 완료)이 생기면 그때 저장된 사실로 더한다(세이브 버전이 먼저) |
| 이를 위해 `GameSession.CurrentStageNumber`를 int에서 상태(`IReadOnlyReactiveProperty<int>`)로 | 해금이 구독한다. 진행도의 값은 상태로 둔다(10-10) |
| **조건 데이터는 엑셀 `ContentUnlockDatabase` 시트**(content, conditionType, conditionValue) → JSON → `Assets/Data/Progress/ContentUnlockDatabase.asset`. 모든 콘텐츠에 행이 있어야 한다: 없으면 잠기고 에러 한 번, 데이터 검사(에디터가 열릴 때, 빌드 직전)가 행 없음·레벨 표 밖·없는 스테이지를 잡는다. 지금 값: 캐릭터 None, 스킬 `PlayerLevel` 2 | 데이터 원칙(엑셀이 원본, 튜닝 덮어쓰기가 그대로 된다). 행이 빠졌을 때 조용히 열리는 것보다 잠기는 것이 바로 보인다 |
| 게임의 콘텐츠 목록(`GameContent`: Character, Skill)은 게임에 있는 것만. 탭(`UITabType`) → 콘텐츠의 짝은 UIRoot가 맺는다. 장비·동료·모험·상점은 "준비 중"(4차에 Shop·Equipment가 콘텐츠와 탭 창을 얻었다. 동료·모험은 여전히 "준비 중") | UI → 게임 한 방향. 게임에 없는 콘텐츠를 게임 쪽에 미리 두지 않는다 |
| **탭바**: 열림 = 창이 연결됨(`TabEntry`) 그리고 해금. 열려 있던 탭이 잠기면 화면을 비운다. 잠긴 탭에는 레드닷을 그리지 않는다 | 잠긴 탭의 창이 열려 있는 상태가 없다. 10-5의 "여는 함수는 탭바 Presenter만 받는다"는 그대로라 우회도 없다 |
| **레드닷 조건은 게임 쪽 파생 상태**: `PlayerStats.CanLevelUp`(있던 것), `GameSession.CanBuyUpgrade`(업그레이드 판정 `CheckUpgrade`와 같은 규칙, `TryUpgrade`도 이것을 쓴다), `PlayerStats.HasLearnableSkill`(학습 조건과 같은 규칙, 저장 데이터에서 계산). **어느 버튼에 어느 조건을 묶을지는 UI 조립(UIRoot)**: 캐릭터 탭 = 레벨업 가능 또는 살 수 있는 업그레이드, 스킬 탭 = 배울 스킬 | 조건 하나하나는 게임 규칙(5-8), 화면의 어느 입구에 모을지는 화면 구성이다. 캐릭터 탭 줄의 "살 수 있음"도 같은 `CheckUpgrade`로 바꿨다(예전에는 Presenter가 `!최대 && 골드 ≥ 비용`을 따로 계산했다) |
| 점은 View의 켜기/끄기 하나(`SetBadge`). 따라가면 원인에 닿게: 스킬 탭 → "스킬 설정" 버튼 → 관리 창의 배울 수 있는 줄. 캐릭터 탭 안은 버튼의 "가능" 모양이 그 역할 | 경로 문자열 트리(`"Character/Upgrade"`, 업계에 흔함)는 기각: 점이 몇 개인 지금 얻는 것이 없고 문자열 키는 4-3에서 Sorting Layer를 기각한 이유와 같다. 점이 많아지면 같은 파생 상태 위에 얹는다. "확인하면 꺼지는 점(새 것)"은 본 기록을 저장해야 해서 쓰는 곳이 생길 때 |
| 학습 조건은 스킬 표를 `GameDatabaseManager`에서 찾지 않고 주입받는다(`GameSession` → `PlayerStats.Initialize`의 skills) | "배울 스킬 있음"을 싱글턴 없이 시험한다. 같은 표(튜닝 사본)를 GameInitializer가 넘긴다 |
| `IReadOnlyReactiveProperty<T>`가 `IChangeSignal`을 잇는다 | 받은 상태로 파생 상태를 만든다(탭 레드닷 = 두 조건의 OR) |
| 골드는 처치마다 바뀐다. `CanBuyUpgrade`는 비교 3번이고 값이 같으면 알리지 않는다. 할당 0(테스트) | 처치 경로에 비용을 더하지 않는다 |

**UI 상태 표시**: 개발자 도구의 "UI 상태 표시"(IMGUI, 에디터·개발 빌드에만, [DEV_TOOLS.md](DEV_TOOLS.md) T8). 창 스택(맨 위부터: 창, 구분, 정렬 값, 여는 중/열림, 모달), 딤 자리, 입력 차단을 쥔 이유와 지난 시간, 지금 토스트. 게임 쪽은 읽기 전용 사본(`UIRoot.Describe` → `UIDebugSnapshot`)만 내고, 판정 몸 표시와 같은 모양이다.

**알려진 한계:**
- 토스트에 우선순위가 없다. 나중 글이 앞 글을 바꾼다(지금 토스트는 모두 누른 것에 대한 답이라 문제가 없다. 알림 성격의 토스트가 생기면 본다).
- 확인창은 동시에 하나다.
- 소리 클립이 없어 버튼 소리가 나지 않는다.
- 해금은 진행도가 내려가면 다시 잠긴다(의도). 한 번 열리면 계속인 조건은 없다.
- 한 프레임 규칙은 같은 프레임의 정당한 두 탭도 하나만 받는다(이 UI는 한 손가락 조작이다). 클릭이 아닌 것(흐름의 전환 시작)이 차단을 건 그 프레임의 클릭은 지나간다. 그때의 명령은 흐름이 검사한다(`Busy`).
- (쟀다, 2026-11-28 S24) UI 실측(4-4): 4-4의 측정 결과 참고. 토스트 층이 Canvas 하나를 더한다.

**검증** (2026-11-26. 테스트·플레이는 검증용 사본 에디터, `claude` 세이브 프로필과 경고 확인. 플레이 때 사본 지문 `de69ee4a88bc`, 그 뒤 캐릭터 탭 줄의 판정을 `CheckUpgrade`로 바꾼 최종 코드 `bd186c178942`에서 테스트 299개 다시 통과)

| 항목 | 결과 |
|---|---|
| EditMode 테스트 | 299개 모두 통과(기존 253 + 새 46: `ToastServiceTests` 5, `DialogTests` 12(확인창·뒤로가기), `UIButtonTests` 8(프레임 규칙, `Available`, 소리, 프리팹·씬에 그냥 Button 없음), `ProgressRulesTests` 11(해금 경계·되돌림·행 없음·데이터 검사, `CanBuyUpgrade`·할당 0, `HasLearnableSkill`), `TabBarPresenterTests` +5(잠금 안내, 열린 탭이 잠기면 닫힘, 레드닷), `CharacterTabPresenterTests` +3(실패 안내), `UIDebugSnapshotTests` 2). 사본에서만 규칙을 빼 보면 그 규칙을 보는 테스트가 실패한다: 프레임 게이트를 빼면 `UIButtonTests` 2개, 잠긴 탭 닫기를 빼면 `OpenTab_BecomingLocked_ClosesTheScreen`, 행 없음 에러를 한 번만 내는 것을 빼면 `ProgressRulesTests` 2개 |
| 사본 플레이 ① 토스트·확인창 | 토스트 층 order 4000, GraphicRaycaster 없음, 토스트 자리를 레이캐스트하면 밑의 것(확인창 본문)이 맞음. 잠긴 상점 → "준비 중입니다", 1.6초 뒤 사라짐. 빈 스택 뒤로가기 → 확인창(Popup 3000, 딤 2999, 글 "게임 종료 / 게임을 종료할까요? / 종료 / 취소"), 다시 뒤로가기 → 닫힘, 종료 → 플레이 종료와 종료 저장(세이브 파일 생성) |
| 사본 플레이 ② 전체(시간을 멈추고 실제 UIButton 클릭 경로로) | 레벨 1·골드 0: 캐릭터 탭 점 없음, 스킬 탭 잠김·점 없음(배울 스킬은 있지만 잠긴 탭). 스킬 탭 → "Lv.2부터 열립니다", HP 업그레이드(모양만 불가) → "골드가 부족합니다", 레벨업 → "경험치가 부족합니다". 골드 +100 → 캐릭터 탭 점, HP 버튼 가능. 경험치 +100 → 레벨업 → Lv 2, 스킬 탭 풀림·점. 스킬 탭(캐릭터 탭은 닫힘) → "스킬 설정" 점 → 관리 창: 배울 수 있는 줄 1·6에만 점. 스킬 2 더블탭 → "Lv.3부터 배울 수 있습니다", 스킬 1 더블탭 → 배움, 1의 점 꺼짐. 같은 프레임에 두 줄 탭 → 첫 줄만 선택. UI 상태 사본이 화면과 같음(스킬 탭 Window 2000 > 관리 창 Popup 3000 모달, 딤 2999). UI 상태 표시를 켠 채 여러 프레임. 뒤로가기 네 번: 관리 창 → 탭 → 종료 확인창 → 닫힘. 콘솔 에러 0 |
| Android S24 | **하지 않았다**(2026-11-26, 사용자 결정: 기기가 연결돼 있지 않아 건너뜀). 최종 코드로 만든 개발 APK는 사본의 `Builds/idleproto-ui2.apk`. 기기에서만 확인되는 것이 남았다: 실제 뒤로가기 키 → 종료 확인 → 종료와 저장, 토스트가 보이고 밑의 터치를 막지 않는지, 레드닷·잠긴 탭 안내의 모양, 켜 둔 한글 줄바꿈이 기존 글(탭·HUD·스킬 창)에 주는 영향([TODO](TODO.md) "UI"). (뒤에 한 것: 2026-11-27 S24에서 뒤로가기·종료 저장·토스트·레드닷, 2026-11-28 S24에서 같은 프레임 두 손가락 탭 → 업그레이드 둘 중 하나만·저장 한 번, `UIClickGate` 그대로. TODO "UI") |

### 10-7. 3차 일부: 화면 영역과 화면 시간 규칙 (2026-11-28 구현)

3차 가운데 구조에 해당하는 셋: 팝업 바깥 터치 유예(더블탭), SafeArea, 하단 UI 영역을 한 곳으로. 전환 애니메이션·재사용 스크롤·서브 Canvas·Addressables 로더·현지화는 아직이다.

| 결정 | 이유 |
|---|---|
| **창 내용의 자리 = 창의 영역**(`WindowOptions.Region`: `SafeArea` 기본, `TabContent`는 `WindowOptions.Tab`). `WindowHost`가 프리팹을 "내용 칸" 밑에 놓고, `WindowManager`가 열 때(와 `RefreshRegions`) 칸을 영역의 화면 비율 사각형에 맞춘다. 사각형은 UIRoot가 준다(`Screen.safeArea`, HUD의 `TabContent`가 화면에서 차지하는 사각형) | 자리가 영역이면 프리팹 루트의 앵커는 "영역 안의 배치"가 된다. 탭 창 4개의 루트는 꽉 채움이 되어 하단 비율을 모른다. 영역은 창의 성격이라 다른 옵션처럼 코드에 둔다(6-1) |
| **하단 UI 높이의 원천 = HUD 하나**(씬의 `BottomUIRoot`, 그 안의 `TabBar`·`TabContent`). 탭 창은 `UIRoot.tabContentArea`로, 플레이 영역의 바닥은 `PlayAreaBounds.bottomUiArea`로 같은 HUD를 읽는다 | 같은 0.35가 `BottomUIRoot`, 탭 창 프리팹 루트, `PlayAreaBounds`의 숫자 세 곳에 있었고, 하나만 고치면 에러 없이 어긋났다(10-5 한계). 숫자를 한 곳으로 모으는 대신 "읽는 쪽이 원천의 사각형을 잰다"로 바꿔 둘째 숫자 자체를 없앴다 |
| **안전 영역은 HUD Canvas와 창 내용 칸에 적용**, 딤·페이드·데미지 숫자 층·전체 화면 배경은 화면 전체 | 9장 3차 보충의 원안 그대로. 하단 UI가 안전 영역 안으로 들어가므로 바닥(`PlayAreaBounds`)도 같이 올라간다 |
| **바뀌면 다시 맞춘다**: UIRoot의 프레임 할 일(`CheckLayout`)이 안전 영역·화면 크기를 보고, 바뀌면 HUD와 열린 창을 다시 맞추고 `LayoutChanged`를 낸다. 조립 지점이 그것을 `PlayAreaBounds.Refresh`에 잇고, 바닥이 바뀌면 `PlayAreaBounds.Changed` → 배경 맞춤 | 회전·분할 화면·접는 기기에서 안전 영역이 바뀐다. 바닥은 View 층이라 UI를 모르므로 조립 지점이 잇는다(어셈블리 방향) |
| 화면 픽셀 사각형 계산은 `ScreenSpace.RectOf`(View), 비율 변환·앵커 맞춤은 `UILayout`(UI, 순수 계산) | View(바닥)와 UI(탭 자리)가 같이 쓰는 것은 아래 층에 둔다. (같은 날 바뀜: 화면 크기로 나누면 편집 중 게임 뷰가 그려지지 않을 때 Screen이 640×480이라 틀렸다. 최상위 Canvas 기준 비율 `ScreenSpace.TryNormalizedRect`로, CONFIG_DESIGN 9장) |
| **모달이 보인 뒤 더블탭 간격 동안은 바깥 터치로 닫지 않는다**(`WindowManager`, 그 터치는 딤이 먹기만 한다). 시각은 창이 Open이 된 화면 시간(`OpenedAt`) | 팝업을 여는 버튼을 빠르게 두 번 누르면 둘째 탭이 방금 뜬 딤에 떨어져 팝업이 바로 닫혔다(S24 2026-11-27). 버튼 쪽에서 막으면 모든 여는 버튼이 알아야 한다. 판정은 "바깥 터치로 닫기"의 주인인 WindowManager 한 곳 |
| **화면 시간 규칙 값은 `UITimings` 한 곳**(같은 날 바뀜: 클라이언트 설정 에셋의 화면 칸, 입력 차단 경고는 `InputBlocker` const, CONFIG_DESIGN 9장): `SpinnerDelay`(0.3), `DoubleTapInterval`(0.3: 스킬 관리 창 슬롯 더블탭 인식 + 위의 유예), `InputBlockWarning`(10). 뜻이 같으면 한 이름, 숫자만 같으면 따로, 관계는 검사(`UITimings_KeepTheirRelations`, 서버 명령 설정의 구성 검사) | 유예는 "더블탭의 둘째 탭"을 거르는 것이라 슬롯 더블탭 인식과 뜻이 같다(전에는 `SkillManageWindow.DoubleTapSeconds`에 따로 있었다). 스피너 지연은 숫자만 같다: 스피너를 늦추려고 바꿨을 때 더블탭 판정이 따라 바뀌면 안 된다 |

**알려진 한계:**
- Android 몰입 모드에서 가장자리를 쓸면 잠깐 나오는 시스템 바는 OS가 화면 위에 덮는 것이라 안전 영역으로 막지 못한다(안전 영역은 노치·카메라 구멍·상시 바를 피한다).
- 안전 영역 밖(아래 내비게이션 바 자리 등)에는 배경이 없어 카메라 바탕색이 보인다.
- (2026-11-28 바뀜) 개발자 도구의 `DEV` 버튼은 이제 uGUI이고 오른쪽 안전 영역을 피한다(위에서 16% 자리는 그대로, 개발 빌드에만).
- 이미 서 있는 전투원 그림은 바닥이 바뀌어도 다시 들어올 때까지 옛 높이에 있다(Y는 그림만의 값이라 전투에는 영향 없다).
- 실기기(S24) 확인은 2026-11-28에 했다(아래 표 마지막 줄). 오른쪽 위에 기기의 S Pen 에어 커맨드가 떠 있으면 골드 글자와 `DEV` 버튼을 덮는다(OS가 덮는 것).

**검증** (2026-11-28. 테스트·플레이는 검증용 사본 에디터, `claude` 세이브 프로필과 경고 확인, 사본 지문 `9733ca7b27d5`. 사용자 세이브 MD5 그대로)

| 항목 | 결과 |
|---|---|
| EditMode 테스트 | 595개 모두 통과(기존 590 + 새 5, `WindowManagerTests`: 바깥 터치 유예, 맨 위 모달 기준 유예, 영역이 `RefreshRegions`를 따름, `UILayout` 비율·앵커, `UITimings` 관계) |
| 사본 플레이: 기본 배치(게임 뷰 321×531) | 안전 영역 = 화면 전체에서 바닥 0.35, 상점 탭 내용 칸 [0,0.105]~[1,0.35]: 예전 배치와 같다 |
| 사본 플레이: 바깥 터치 유예 | 스킬 탭 → 스킬 관리 창(모달). 보인 직후의 바깥 터치 → 두 창 그대로, 유예가 지난 뒤의 바깥 터치 → 관리 창만 닫힘 |
| 사본 플레이: 가짜 안전 영역(아래 140px·위 90px를 잘라 낸 값, 검증 스크립트가 넣음) | HUD가 [0,0.264]~[1,0.831]로 들어오고, 상점 탭 내용 칸이 그 안의 탭 내용 영역([0,0.323]~[1,0.462])에, 바닥이 0.462로 올라간다. 확인창 내용 칸은 안전 영역과 같고 딤은 화면 전체(캡처로 확인) |
| Android S24 | 처음에는 하지 않았다(기기 없이 진행, 사용자 결정). 같은 날 집 PC에서 개발 APK로 했다: 안전 영역 = 1080×2340에서 위 96px를 뺀 1080×2244, HUD가 그 아래에서 시작하고 위 96px에는 배경이 보임. "스킬 설정"을 73ms 간격으로 두 번 눌러도 창이 열린 채로 남음(바깥 터치 유예). 탭 내용 영역·바닥이 하단 UI와 맞음(캐릭터·몬스터가 하단 UI 윗변에 섬) |

### 10-8. 세이브 오류 창의 복구 선택지 (2026-11-29 구현, [TODO](TODO.md) 10행 U3)

10-4의 창은 "게임 종료"뿐이라 세이브가 손상되면 사용자가 게임을 계속할 방법이 없었다. 직전 백업(`.bak`, [SERVER_DESIGN.md](SERVER_DESIGN.md) 8-8)으로 되돌리기, 확인받고 새로 시작하기, 일시적일 수 있는 읽기 오류의 다시 시도를 더했다. 원칙은 그대로다: 세이브 파일을 바꾸는 것은 사용자가 고른 복구뿐이고, 바꾸기 전에 지금 세이브를 보관한다.

| 경우(`SaveProblem`) | 선택지 | 이유 |
|---|---|---|
| 원본 손상(`Corrupt`) 또는 원본 없이 `.bak`만(`BackupOnly`), `.bak`이 이 게임에서 온전히 읽힘 | 백업으로 복구 · 새로 시작 · 게임 종료 | 직전 정상본이 있으면 그것이 먼저다 |
| 같은데 `.bak`이 없음·손상·더 새 형식 | 새로 시작 · 게임 종료 | 되돌린 뒤 읽지 못할 백업은 주지 않는다 |
| 원본이 더 새 형식(`TooNew`) | 게임 종료만("앱을 업데이트한 뒤 다시 실행해 주세요") | 업데이트하면 읽히는 진행도라 새로 시작을 주면 그것을 버리게 된다 |
| 입출력 오류(`ReadFailed`: 다른 프로그램의 잠금, 권한) | 다시 시도 · 게임 종료 | 일시적일 수 있다. 원인이 그대로면 같은 창이 다시 뜬다 |
| 저장된 스테이지가 데이터에 없음(`StageMissing`) | 게임 종료만 | 세이브는 멀쩡하고 데이터 쪽 오류라 업데이트로 고친다 |

| 결정 | 이유 |
|---|---|
| **보관하고 나서 바꾼다**: 복구와 새로 시작은 먼저 파일 셋(원본, `.bak`, `.tmp` 가운데 있는 것)을 `<세이브 폴더>/broken/<UTC yyyyMMdd-HHmmss>/`에 같은 이름으로 복사해 디스크까지 내린다(`AtomicFile.CopySetTo`, 같은 초에 또 하면 `-2`, 보관한 것을 덮지 않는다). 보관에 실패하면 아무것도 바꾸지 않는다. 보관 폴더는 지우지 않는다(`ISaveStorage.Delete`도) | 어떤 선택도 진행도를 되돌릴 수 없게 만들지 않는다. 문의가 오면 손으로 살릴 재료가 남는다(몇 KB) |
| **백업으로 복구** = `.bak`을 `PlayerSaveFormat`으로 다시 검사 → 보관 → 손상된 원본을 지움 → `.bak`의 글 그대로 `AtomicFile.Write` | 원본이 있는 채로 쓰면 `AtomicFile`이 손상된 원본을 `.bak`으로 복사해 온전한 백업을 덮는다. 원본이 없는 자리에 쓰므로 도중에 끊겨도 원본 없이 `.bak`만 남고, 다음 시작이 같은 선택지를 준다. 창을 띄운 뒤 `.bak`이 바뀌었어도 실행할 때 다시 검사한다 |
| **새로 시작** = 보관 → 원본과 `.bak`을 둘 다 치움(`AtomicFile.Delete`) | 원본만 치우면 `.bak`만 남아 다음 시작이 다시 막히고(`HasOnlyBackup`), 막지 않더라도 새 진행도의 두 번째 저장이 옛 `.bak`을 덮는다. 서버 소유 상태(보석, 장비)는 그대로다(서버가 기준) |
| **`ISaveStorage.Load`는 결과를 돌려준다**(`SaveLoadResult`: 성공이면 데이터, 실패면 `SaveProblem` + 경로 없는 한 줄 + 고를 수 있는 복구 `SaveRecovery` 목록). 복구는 `TryRecover(선택, out 이유)`. 두 enum은 Game 층(`Game/Save/SaveRecovery.cs`)에 있어 UI와 App이 둘 다 본다. 기각: 예외 유지 + 형식 있는 예외 | 선택지를 정하려면 "무엇이 깨졌고 `.bak`을 쓸 수 있는가"를 알아야 하는데 예외로는 메시지 문자열로만 구분했다. 실패도 정상 결과의 하나다(서버 명령의 `CommandResult`와 같은 규칙). 무엇을 고를 수 있는지는 저장소가 정하므로, S1의 `ServerSaveStorage`가 다른 선택지를 줘도 창은 그대로다 |
| **창은 고르고, 조립 지점이 실행한다**: 창은 결과 창(`UIWindow<SaveErrorArgs, SaveRecovery>`)이고 고른 복구를 결과로 돌려준다(게임 종료는 지금처럼 창이 직접). `GameInitializer`가 결과를 받아 `TryRecover` → 다시 읽기. 복구가 실패하면 그 이유를 이유 줄에 더한 새 인자로 같은 창을 다시 연다. 기각: 창이 복구 처리기를 받아 직접 실행 | UI는 App(저장소)을 모른다. 창이 실행하면 "성공했는가"와 게임을 시작할 시점까지 알아야 한다 |
| **씬을 다시 읽지 않고 이어서 시작한다**: `GameInitializer.Start`를 준비(참조 검사, `Prepare`, 데이터 한 벌: 한 번) → 세이브 얻기(`TryCreateGame`: 실패하면 창의 선택을 기다려 복구하고 다시) → 게임 시작(`StartGame`: 한 번)으로 나눴다(`async void Start`). 세이브가 정상이면 기다리는 일 없이 Start 안에서 끝까지 돈다. 기각: 씬 다시 읽기 | 실패한 시도는 게임 쪽에 아무것도 만들지 않으므로(10-4) 같은 자리에서 다시 할 수 있다. 개발자 도구는 플레이 시작의 첫 씬 로드(`AfterSceneLoad`) 때 한 번만 붙어서 씬을 다시 읽으면 붙지 않는다 |
| 창의 결과는 기다리던 코드를 `Set` 안에서 바로 잇고(`AwaitableSignal`), `WindowManager.Close`는 정리를 다 끝낸 뒤 결과를 알린다. 그래서 버튼을 누른 그 호출 안에서 복구 → 다시 읽기 → 같은 창 다시 열기 또는 게임 시작이 끝나고, 화면에 딤이 빠지는 프레임이 없다. 다시 여는 창은 이미 만든 것을 다시 써서 로드도 없다 | 타이밍 장치 없이 사이가 생기지 않는 이유 |
| **새로 시작 확인은 창 안의 단계**(제목 "새로 시작할까요?", 진행도가 처음부터라는 것·지금 세이브는 보관된다는 것·보석과 장비는 그대로라는 것, [돌아가기][새로 시작], 뒤로가기 = 돌아가기). 공용 확인창(`dialogs.Confirm`)을 쓰지 않는다. 기각: 확인창 인자가 구분을 고르게(창 틀을 바꾸는데 쓰는 곳이 하나), 오류 창을 닫고 확인창 → 취소면 다시 열기(창이 바뀌는 사이가 생기고 UI 흐름이 조립 지점으로 샌다) | 확인창은 Popup 구분이라 System 창 밑에 깔린다(6-4의 스택 규칙, 의도한 것). 치명 오류 창은 다른 창에 기대지 않는 마지막 화면이고, "System 위에는 스피너·페이드뿐"이 그대로 남는다 |
| **버튼 자리는 셋이고 위치가 고정이다**(프리팹의 왼쪽·가운데·오른쪽, 레이아웃 그룹 없음). 선택 단계는 오른쪽으로 붙이고 게임 종료가 오른쪽 끝이다. 확인 단계의 확정은 오른쪽 끝(게임 종료가 있던 자리), 돌아가기는 그 단계를 연 버튼의 자리 | "새로 시작"을 빠르게 두 번 누르면 둘째 탭은 같은 자리에 떨어진다. 그 자리가 돌아가기라 확인을 건너뛸 수 없다(시간 간격이 아니라 자리로 막는다). 레이아웃 그룹이 숨긴 자리를 메우면 버튼이 움직여 이 규칙이 깨지므로 프리팹 시험이 본다 |
| 글은 전부 Presenter(9장 현지화). 본문 = 무슨 일이 있었나 + 무엇을 할 수 있나 + 세이브는 어떻게 되나("어느 쪽이든 지금 세이브는 지우지 않고 보관해 둡니다" / "세이브 파일은 바꾸지 않았습니다"). 이유 줄 = 저장소의 경로 없는 한 줄(검사기 메시지, 예외 형식 이름) + 직전 복구가 실패했으면 그 이유 | 10-4와 같다: 사용자에게 가장 중요한 것은 "진행도는 안전하다". 경로는 로그에만 |
| 저장소가 결과 대신 예외를 내면(구현 결함) 조립 지점이 잡아 `ReadFailed`(다시 시도만)로 다룬다 | 새 데이터로 대신하지 않는 규칙은 결함에도 지킨다 |

**알려진 한계:**
- 보관 폴더는 쌓이기만 한다(정리 수단 없음, 한 번에 몇 KB). 보관한 세이브를 게임 안에서 되살리는 길은 없다(문의 대응 때 손으로).
- 본문이 길어져 TMP 한글 줄바꿈 규칙이 꺼져 있는 영향(단어 중간에서 끊김, [TODO](TODO.md) "UI")이 더 잘 보인다.

**검증** (2026-11-29. 테스트·플레이는 검증용 사본 에디터, `claude` 세이브 프로필과 경고 확인, 사본 지문 `27de600acd5e`. 사용자 세이브 MD5 그대로)

| 항목 | 결과 |
|---|---|
| EditMode 테스트 | 680개 모두 통과. 두 시험 파일이 16개 → 39개: `LocalFileSaveStorageTests`(경우별 선택지, 보관한 바이트가 원래와 같음, 복구 뒤 온전한 `.bak`이 남음, 새로 시작 뒤 두 번 저장해도 보관 그대로, 같은 초에 두 번 보관, 보관 실패면 아무것도 안 바뀜, 파일 잠금 → 다시 시도), `SaveErrorPresenterTests`(경우별 글과 버튼, 결과는 한 번, 확인을 거쳐야만 새로 시작, 더블탭의 둘째 탭이 돌아가기에, 뒤로가기, 인자 검사, 프리팹의 버튼 자리가 고정·같은 줄·겹치지 않음) |
| 사본 플레이 ① 손상 + 온전한 `.bak` | 창 System 9000, [백업으로 복구][새로 시작][게임 종료], 검사기 이유. 복구 → 같은 호출에서 게임 시작(레벨 7, 골드 4321, 스테이지 2 = `.bak`의 값). `broken/<시각>/`에 손상본과 `.bak`이 원래 바이트 그대로, 원본 = `.bak` 바이트. 종료 저장 뒤 레벨 7 |
| ② 손상, 백업 없음 | [-][새로 시작][게임 종료], "쓸 수 있는 백업이 없습니다". 새로 시작 → 확인 단계 [-][돌아가기][새로 시작]. 같은 자리 두 번째 탭(다음 프레임) → 선택으로 돌아옴, 결과 없음. 다시 새로 시작 → 확정 → 레벨 1·골드 0·스테이지 1로 시작, 손상본은 보관 폴더에. 종료 저장 = 레벨 1 |
| ③ 보관 실패(보관 폴더 자리를 파일로 막음) | 복구 → 파일은 그대로, 같은 창이 다시 열리고 이유 줄 끝에 "복구 실패: 지금 세이브를 보관하지 못해 아무것도 바꾸지 않았습니다 (IOException)". 막은 파일을 치우고 복구 → 레벨 7로 시작 |
| ④ 읽기 오류(다른 프로세스가 `FileShare.None`으로 잠금) | [-][다시 시도][게임 종료], "읽기 오류 (IOException)". 잠긴 채 다시 시도 → 같은 창이 다시 열림. 잠금을 풀고 다시 시도 → 레벨 6으로 시작 |
| ⑤ 더 새 형식, ⑥ 스테이지 999 | 게임 종료만, 본문 "앱을 업데이트한 뒤 다시 실행해 주세요". 게임 종료로 플레이 끝, 파일 해시 그대로, 보관 폴더 없음 |
| 콘솔 | 에러는 의도한 것뿐(멈춘 이유 한 줄씩, ③의 보관 실패 두 줄) |
| Android S24 | 아직. 기기가 연결되지 않아 나중에 하기로 했다(사용자 결정, 2026-11-29). 이 코드의 개발 APK는 사본에서 빌드해 두었다. 할 것: 기기 세이브를 받아 둔 뒤 손상 원본 + 실제 세이브를 `.bak`으로 넣고 복구, 새로 시작(더블탭, 실제 뒤로가기 키), 끝나면 원래 파일로 되돌리고 `broken/`을 지운다 |
| 한계 | 클릭은 실제 `UIButton` 클릭 경로(`ExecuteEvents`)로 했고, 뒤로가기 키는 시험(Presenter·창)으로만 봤다. 화면 모양은 S24에서 본다 |

### 10-9. 창 전환 연출 (2026-11-29 구현, [TODO](TODO.md) 10행 U4)

창은 열면 바로 보이고 닫으면 바로 숨었다(연출 없음). 6-1은 "열기/닫기 애니메이션과 시간은 프리팹"이라고만 정했고, 6-3의 수명 주기에는 "열림 완료(전환 후)·닫힘 완료"가 적혀 있었다.

| 결정 | 이유 |
|---|---|
| **연출은 그림만 바꾼다.** 열기·닫기·결과·스택·입력은 지금처럼 그 자리에서 정한다: 닫기 요청이면 결과 완료, Presenter 해제, 스택에서 빠짐, 입력 꺼짐. 남은 그림만 잔상으로 사라지고 잔상은 클릭을 받지 않는다. 열 때도 바로 `Open`(Presenter, 입력)이고 그림만 나타나는 중이다. 기각: `Closing` 상태로 스택에 남겼다가 연출이 끝나면 결과 | 전투의 "애니메이션이 전투 규칙을 정하지 않는다"와 같은 원칙이다. 결과·뒤로가기·스택·다시 열기의 규칙이 그대로라 새 경우의 수가 없다(닫는 중의 뒤로가기, 닫는 중에 다시 열기 같은 조합이 생기지 않는다) |
| **보임 진행 하나**(`WindowHost.Progress`, 0 = 숨음, 1 = 다 보임)와 목표. 열면 목표 1, 닫으면 0. 열리는 중에 닫거나 닫히는 중에 다시 열면 그 자리의 진행에서 방향만 바뀐다. 진행은 시작 시각·시작 진행에서 계산한다(매 프레임 더하지 않는다). 0에 닿으면 지금의 숨김(Canvas 끄기) | 상태를 하나로 두면 "닫는 중에 다시 열기"가 튀지 않고 따로 짤 것이 없다. 더해 가지 않으니 프레임 간격과 무관하게 어긋남이 쌓이지 않고 시험이 시각을 주입한다 |
| **입력과 그림을 나눈다**(`WindowHost`): 입력(레이캐스터, `CanvasGroup.interactable`, 선택 비우기)은 논리 상태를 따라 바로, 그림(Canvas)은 진행을 따라. 바로 숨기는 길(`Hide`)은 로드 중에 닫힌 새 창과 창 관리자가 끝날 때(스택 밖의 잔상까지) | 6-3의 숨김 규칙(자식 Canvas·레이캐스터까지)을 둘로 나눈 것이다 |
| **진행은 `WindowManager.Tick`이 화면 시간으로 한다**(이미 매 프레임 불리고 창마다 격리되며 화면 시간을 주입받는다). 움직이는 창 목록만 돌아 할당이 없다(시험). 기각: Animator(자기 Update로 돌아 시간을 주입·시험할 수 없다), 코루틴(흐름을 코루틴으로 기다리지 않는다), 외부 트윈 패키지(의존성) | 창은 `Update`를 쓰지 않는다(6-3). 화면 시간이라 게임이 멈춰도 움직인다(6-5) |
| **연출의 주인은 프리팹의 선택 컴포넌트 `WindowTransition`**(프리팹 루트, `CanvasGroup`이 같이 붙는다): 여는 시간, 닫는 시간, 숨은 때의 크기 비율과 투명도. 곡선은 코드의 감속 수식(`WindowTransition.Ease`). `Update`는 없고 매니저가 `Apply(진행)`으로 크기·투명도만 바꾼다. 없으면 지금처럼 즉시 | 6-1과 CONFIG_DESIGN 2장: 한 창의 연출 값은 프리팹 필드(딤 색과 같은 자리) |
| **팝업 셋(스킬 관리, 확인창, 뽑기 결과)에만 붙였다**(여는 0.15초, 닫는 0.1초, 0.92배 → 1배, 투명 → 불투명. 숫자는 출발점). 탭(Exclusive)에는 두지 않는다(창 목록 검사가 막는다). 세이브 오류 창(System)에도 두지 않았다 | 탭 전환은 즉시여야 하고 옛 탭의 잔상이 새 탭과 겹친다. 세이브 오류 창은 다른 것에 기대지 않는 마지막 화면이다 |
| 값 검사는 창 목록 검사(`WindowRegistry.CollectErrors` → `WindowTransition.CollectErrors`: 시간 0 이상, 크기 > 0, 투명도 0~1)라 씬 구성 검사로 빌드를 막는다. 0초는 "즉시"라 맞는 값이다 | 설정은 경계마다 검사한다(CONFIG_DESIGN 4장) |
| **딤: 입력은 논리상 맨 위 모달, 그림(투명도)은 딤을 가진 창의 보이는 정도**(`WindowHost.Visibility` = 진행에 같은 곡선). 마지막 모달이 닫히면 입력은 바로 꺼지고 그림은 잔상과 함께 옅어진다. 맨 위 모달이 닫히면 딤은 밑의 모달로 바로 옮겨 간다 | 딤 한 장이 화면의 어둠과 터치 막기를 같이 하는데, 둘의 주인이 다르다(그림 = 연출, 입력 = 스택) |
| 입력 차단은 더하지 않는다. 닫는 잔상 동안 밑이 눌리고(지금도 닫자마자 밑이 눌린다), 여는 중인 창은 이미 `Open`이라 누를 수 있다 | 연출 시간을 입력 차단에 묶으면 스피너 지연과의 관계 검사가 하나 더 생긴다 |
| 잔상은 스택 밖이라 마지막 정렬 순서를 그대로 쓴다. 늦게 온 같은 구분의 새 창이 같은 칸이면 잔상이 사라지는 동안(0.1초) 겹쳐 그려질 수 있다 | 정렬은 스택만 본다(6-4) |

**구현하면서 바꾼 것:** 처음에는 딤이 진행을 곡선 없이 따랐다. 사본 플레이 기록에서 창(감속 곡선)과 속도가 달랐다(닫는 중 같은 프레임에 창 투명도 0.71, 딤 0.20). 딤도 같은 곡선(`Visibility`)을 쓰게 고치고 시험에 "딤 = 기본 딤 투명도 × 창 투명도"를 더했다. 또 창 관리자가 끝날 때 스택 밖의 잔상이 남던 것을 시험이 잡아 고쳤다(`Dispose`가 잔상도 숨긴다).

**검증** (2026-11-29. 사본 지문 `330ec05e8acd`(주석 두 줄을 고친 뒤 테스트를 다시 돌린 것. 사본 플레이는 그 전 `8dc50da1cb94`), `claude` 세이브 프로필과 경고 확인, 사용자 세이브 MD5 그대로. 프리팹 셋은 사용자 에디터에서 스크립트로 고쳤다)

| 항목 | 결과 |
|---|---|
| EditMode 테스트 | 694개 모두 통과(새 9개, `WindowManagerTests`): 열기는 바로 열리고 그림은 시간을 따름(숨은 자리에서 시작, 감속 곡선), 닫기는 결과·스택·입력이 바로이고 잔상은 뒤로가기를 받지 않다가 0에서 숨음, 닫는 중에 다시 열면 그 자리에서 이어짐, 연출 없는 창은 전과 같음, 딤의 입력과 그림(같은 곡선), 맨 위 모달이 닫히면 딤이 밑의 모달로, 창 관리자가 끝나면 잔상도 숨음, 움직이는 동안의 Tick 할당 0, 창 목록 검사(잘못된 값 넷, 탭의 연출) |
| 사본 플레이(레벨 5 세이브, 실제 버튼 클릭 경로, 프레임마다 기록) | 스킬 관리 창(스킬 탭의 "스킬 설정" → 닫기 버튼), 종료 확인창(창이 없을 때 뒤로가기 → 취소), 뽑기 결과 창(상점 뽑기 → 확인) 셋 다: 클릭한 그 프레임에 입력·딤 입력·모달 여부가 바뀌고, 그림은 열기 약 0.13초·닫기 약 0.12~0.13초에 끝남(프레임 간격 약 0.066초), 딤 투명도 = 0.6 × 창 투명도. 닫힌 뒤 그림·딤 모두 꺼짐. 콘솔 에러 0 |
| Android S24 | 아직(U3·S2와 함께 나중에) |

## 11. 결정 변경 이력

설계 중 뒤집힌 결정과 이유. 같은 고민을 반복하지 않기 위해 남긴다.

| 이전 결정 | 변경 | 이유 |
|---|---|---|
| 창 종류를 서브클래스로(`UITabPanel`, `UIPopup` …) | `UIWindow` + `WindowOptions` | 성격이 독립된 여러 축이라 서브클래스 조합이 곱으로 늘어남 |
| 레이어마다 루트 Canvas + 창마다 Canvas | 정렬 구분은 코드 enum, Canvas는 창 단위 | 두 겹 Canvas가 중복. 정렬 구분은 sortingOrder 기준값이면 충분 |
| 최상위 Static/Dynamic Canvas 분리 | 창/HUD 그룹 단위 Canvas, 서브 Canvas는 측정 후 | 최상위 분리는 한 Canvas 전체가 다른 Canvas 전체의 위/아래에 놓여 정렬 구분과 충돌 |
| 정렬 구분 8개 | 5개 | 쓰지 않는 구분을 미리 만들지 않음. 간격을 넓게 둬 추가 비용 없음 |
| 데미지 숫자를 HUD 위 | HUD 아래(Fx 0) | HUD 위면 데미지 숫자가 HUD 바를 덮음 |
| 열기/닫기 요청 큐 | 창 상태 확인 + 전환 중 입력 차단 | 큐가 막으려던 경쟁 상태는 대부분 연타이며 입력 차단으로 해결됨 |
| 반응형 상태 도입 보류(C# 이벤트 + 구독 헬퍼) | 지금 도입 | 보류 근거가 "도메인 코드까지 번진다"는 일정 문제였음. 구조 필요성만 보면 필요하고, 나중에 바꾸면 그 위에 만든 Presenter/RedDot을 전부 다시 써야 함 |
| 사건은 C# 이벤트 유지 | `Subject<T>`로 구독 모양 통일 | 상태/사건을 섞어 쓰면 구독 쪽에서 실수. 공통 `Subscribe → IDisposable`이면 구독 쪽은 고를 것이 없고 해제 누락도 사라짐 |
| 정렬 구분 이름 `UILayer` → 후보 `UISortGroup` | `UISortBand` | `UILayer`는 Unity Layer/Sorting Layer와, `UISortGroup`은 `SortingGroup` 컴포넌트와 충돌 |
| 보스 도전 가능 = 사건 | 상태 | "지금 도전 가능한가?"에 답이 있음. 사건이면 나중에 생성된 버튼이 지나간 알림을 못 받음 |
| 창 옵션 표현 미정(코드 vs 직렬화) | 구조는 코드(가상 프로퍼티 + 프리셋), 연출만 프리팹 | 구조를 프리팹에 두면 동작이 숨고 코드와 어긋날 수 있음 |
| UI 명령도 비동기 모양 검토 | 동기 + 결과 반환, 서버가 필요한 명령만 비동기 | 서버 권한 전환은 UI 모양보다 훨씬 큰 구조 변경이라 미리 비동기로 해도 얻는 것이 적고, 실행되지 않는 경로를 검증 없이 안게 됨 |
| 진행도를 캐릭터(`PlayerController`)가 소유, 로드는 그 `Awake()` | GameSession 소유, GameInitializer가 생성 순서 결정 | 수명이 캐릭터에 묶이고 순서가 암묵 규칙에 흩어지며, UI에 모델을 주입할 수 없음 |
| 재화 `int` | `GameNumber` 구조체 (내부 `double`) | 방치형 경제는 상한 없이 지수적으로 커짐. 모델이 반응형으로 바뀌기 전에 감싸 두면 이후 표현 변경은 구조체 내부만 바뀜 |
| 창 열기는 결과 없음 | 핸들로 닫힘 대기 + 타입 있는 결과 | 확인창 결과와 시작 팝업 순서에 필요. 나중에 넣으면 `Open` 시그니처가 바뀌어 호출부 전부 수정 |
| 정적 이벤트 버스 (예외 규정 없음) | 원칙의 예외로 명시 + 플레이 시작 시 초기화 | 인스턴스화는 비용 대비 효과가 적고, 실제 위험(도메인 리로드 꺼짐 시 잔존 구독자)은 초기화로 막힘 |
| 시작 코드 이름 `Bootstrap` | `GameInitializer` | 웹 CSS 프레임워크 Bootstrap과 헷갈림. 역할(게임 시작 시 객체를 순서대로 만들고 연결)이 이름에 드러나게 함 |
| 정렬 구분 간격 200, 깊이 한도 없음 | 간격 1000, 구분 안 깊이 100까지, 초과 시 에러 | 깊이가 쌓이면 다음 구분을 조용히 침범할 수 있었음. 16비트 범위라 간격을 아낄 이유가 없음 |
| 정적 이벤트 버스에 사건과 상태 혼재 | 버스에는 사건만, 상태는 주인의 `ReactiveProperty` | 정적 버스의 상태는 전역 가변 변수가 됨 |
| 전투 → 연출·보상은 정적 버스 `GlobalCombatEvents`(5-3의 예외) | 월드의 사건(`CombatEvent`), 드라이버가 고정 단계 끝에 배달(전투 5-A) | 정적의 이유는 "풀의 몬스터까지 참조를 넘기기 어렵다"였는데, 월드가 사건을 쌓고 드라이버가 배달하면 넘길 것이 없다. 연출이 시뮬레이션 처리 도중에 끼어들 길도 사라진다([COMBAT_ARCHITECTURE.md](COMBAT_ARCHITECTURE.md) 11-4) |
| 재진입 무한 루프를 깊이 제한으로 감지 | 총 전달 수로 감지 | 구현 중 재현: 구독자 둘이면 깊이 17에서 알림이 30만 번을 넘어 깊이 100에 닿지 못함 |
| 새 팝업은 전부 `UIWindow` | 개발자 도구 화면만 예외: 처음엔 IMGUI, 2026-11-28부터 에셋 없이 코드로 만든 uGUI | 릴리스 빌드에서 통째로 빠져야 해서 에셋을 가질 수 없음. 창 프리팹을 `WindowRegistry`에 등록하면 릴리스 빌드에 스크립트가 빠진 프리팹이 들어간다. IMGUI에서 바꾼 이유: 같은 터치를 IMGUI와 uGUI가 따로 처리해 패널을 여닫는 터치가 밑의 모달을 닫았다. 입력 시스템을 하나로 했다([DEV_TOOLS.md](DEV_TOOLS.md) T3) |
| `UIRoot.Initialize(세션, …)` 하나 | `Prepare`(창 시스템) + `BindGame`(게임) | 시작에 실패하면 세션이 없어 창 시스템을 만들 수 없었다. 실패 전용 조립 경로는 평소에 검증되지 않으므로 두지 않는다(3장) |
| 스택 = 열린 순서 | 구분 순 + 로드 중인 창은 맨 위, 로드가 끝나면 자기 자리 | System 창 위로 Popup이 열리면 밑에 깔린 Popup이 뒤로가기로 닫힌다(6-4) |
| 탭 전환(Exclusive)이 모든 창을 닫음(`CloseAll`) | System 구분 밑만 닫음(`CloseBelow`), 로드 중인 창에는 로드가 끝날 때 적용 | 세이브 오류 같은 System 창은 화면 이동과 상관없이 남아야 한다 |
| 탭 잠금 = 탭바의 데이터(`isUnlockedByDefault`) | 창이 연결된 탭만 열림(UIRoot가 탭바 Presenter에만 여는 함수를 준다) | 잠금의 실제 의미가 "내용 창이 없음"이었고, 데이터가 프리팹과 씬에서 달랐으며, 다른 코드가 탭 패널을 직접 열면 잠금을 우회했다(10-5) |
| 업그레이드 "다음" 값을 스탯마다 공식으로(`IUpgradeStat.GetNextValue`, float) | 진행도의 미리보기(`PreviewUpgrade`, 실제 능력치와 같은 계산), 표시 문자열은 Presenter | 공식이 두 곳이라 바뀌면 화면만 조용히 틀린다. float를 거치면 큰 수의 정밀도가 사라진다(D14) |
| `UIButton`이 입력 차단을 직접 확인(9장 "차단 인지"), 연타 방지(시간 간격) | 둘 다 두지 않고 "UI 버튼 클릭은 한 프레임에 하나" | 차단 중 입력은 다음 프레임부터 차단막·딤·`sendNavigationEvents`가 이미 막고, 시간 간격이 막을 연타는 모델 검사와 `AlreadyOpen`·입력 차단이 막는다. 남는 틈은 차단막·모달이 켜진 그 프레임(새 그래픽은 그려지기 전 레이캐스트에 안 잡힌다)이고 프레임 규칙이 막는다. 버튼마다 차단을 물으려면 정적 접근이 하나 늘었다(10-6) |
| 실패할 명령의 버튼은 꺼 둔다(`interactable = false`) | 모양만 불가(`UIButton.Available`), 누르면 실패 이유 토스트 | 꺼 두면 이유를 보여 줄 길이 없다(10-1) |
| 탭 잠금 = 창이 연결된 탭(10-5) | 창이 연결되고 게임 쪽에서 해금된 탭(해금은 저장하지 않는 파생 상태, 조건은 엑셀) | 5-8. 10-5는 "게임 규칙 해금은 2차"로 비워 두었다. 여는 함수가 탭바 Presenter에만 있는 구조는 그대로 |
| 캐릭터 탭 줄의 "살 수 있음"을 Presenter가 계산(`!최대 && 골드 ≥ 비용`) | 진행도의 판정 `GameSession.CheckUpgrade` 하나(`TryUpgrade`, 레드닷이 같이 쓴다) | 같은 규칙이 UI와 게임에 따로 있으면 바뀔 때 한쪽만 틀린다(5-8) |
| 탭 창 프리팹 루트가 탭 내용 영역 자리를 앵커로 가짐, 바닥은 `PlayAreaBounds`의 비율 숫자(10-5) | 창의 영역(`WindowOptions.Region`)으로 WindowManager가 내용 칸을 맞추고, 바닥과 탭 자리 모두 HUD의 사각형을 잰다 | 같은 하단 비율이 세 곳에 있어 하나만 고치면 에러 없이 어긋났다. SafeArea가 HUD를 옮기면 숫자로 든 자리는 따라갈 수 없다(10-7) |
| 모달의 바깥 터치는 언제나 닫기 | 보인 뒤 더블탭 간격 동안은 먹기만 한다 | 여는 버튼의 더블탭이 방금 뜬 팝업을 닫았다(10-7) |
| 수명 주기에 "열림 완료(전환 후)·닫힘 완료"(6-3) | 열림·닫힘은 즉시, 전환 연출은 그림만(보임 진행 하나, 프리팹의 `WindowTransition`, 딤의 그림도 같은 곡선) | 연출이 결과·스택·입력을 기다리게 하면 닫는 중의 뒤로가기·다시 열기 같은 상태 조합이 생긴다. 전투의 "애니메이션이 규칙을 정하지 않는다"와 같다(10-9) |
| 세이브 오류 창은 "게임 종료"만(10-4) | 저장소가 허락한 복구(백업으로 복구, 새로 시작, 다시 시도) + 게임 종료. 고른 것은 창의 결과이고 조립 지점이 실행한다 | 세이브가 손상되면 사용자가 계속할 방법이 없었다. 바꾸기 전에 보관하므로 "진행도를 잃지 않는다"가 그대로다(10-8) |
| `ISaveStorage.Load()`가 예외를 던지고 창이 예외 형식·메시지로 이유를 고름 | 결과(`SaveLoadResult`: 이유 + 경로 없는 한 줄 + 고를 수 있는 복구) | 선택지에 필요한 구분이 메시지 문자열뿐이었다(10-8) |
| 확인은 언제나 `dialogs.Confirm` | System 구분 창의 확인은 창 안의 단계 | 확인창(Popup)은 System 창 밑에 깔린다(10-8) |
| 화면 시간 숫자를 쓰는 곳마다(`InputBlocker`, `SkillManageWindow`) | `UITimings` 한 곳, 뜻으로 이름을 나눔 | 같은 뜻이 두 곳에 있으면 한쪽만 바뀌고, 숫자가 같다고 묶으면 다른 규칙이 따라 바뀐다(10-7) |
| 화면 시간 규칙 = 코드 const `UITimings`(10-7) | 클라이언트 설정 에셋의 화면 칸(`UISettings`), 창은 `UIWindow.Settings`로 받는다. 입력 차단 경고만 `InputBlocker` const | 스피너 지연·더블탭 간격은 정의가 아니라 튜닝 값이고, 진단 임계값과 섞여 있었다([CONFIG_DESIGN.md](CONFIG_DESIGN.md) 9장) |
| 장비 등급 색 = `EquipmentText.GradeColor`의 switch | 화면 설정의 스타일 칸(등급마다 행, 구성 검사) | 세 창이 같이 쓰는 스타일이 코드에 있었다(CONFIG_DESIGN 9장) |
| 입력 차단 스피너를 `InputBlocker`가 코드로 그림(자리표시) | 프리팹 `InputSpinner`(UIRoot 참조) | 모양은 프리팹이 갖는다. 전용 아트가 생기면 그림만 바꾼다(CONFIG_DESIGN 10장) |
| UI 자리를 화면 크기로 나눠 잰다(`Screen`) | 최상위 Canvas 기준 비율(`ScreenSpace.TryNormalizedRect`) | 편집 중 게임 뷰가 그려지지 않으면 Screen이 640×480이라 바닥이 꼭대기로 가고 배경 높이 0이 씬에 저장됐다 |
