# 에디터 조작 — Claude의 검증 절차

2026-11-28에 CLAUDE.md "외부 도구"에서 옮긴 자세한 절차다(CLAUDE.md가 40k자 경고를 넘어서, 규칙은 CLAUDE.md에 남기고 절차는 여기로 옮겼다. 내용은 옮길 때 그대로다).
기계별 경로(에디터 설치 위치, 사본 위치)는 이 문서가 아니라 Claude 메모리에 있다. 번호 1~5는 CLAUDE.md "외부 도구"의 번호와 같다.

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
   - **플레이 모드 확인:** `[InitializeOnLoad]` 임시 스크립트에서 `EditorApplication.EnterPlaymode()/ExitPlaymode()/Exit()`를 쓴다. 플레이 진입 시 도메인 리로드로 정적 변수가 초기화되므로 단계는 `SessionState`에 저장한다. 사용자 세이브(세이브는 서버에만 있어 가짜 서버 DB `fake_server.json`·`fake_server_save.json`, 옮기기 전의 옛 `player_save.json`, SERVER_DESIGN 8-20)가 이미 있으면 덮어쓰지 않도록 중단하고, 확인용으로 만든 세이브는 끝나고 지운다.
   - **실행 후 정리(알려진 부작용):** `git status`로 의도치 않은 변경을 확인할 것.
     - `BackgroundFitter`가 `[ExecuteAlways]`라 배치 모드에서 씬을 저장하면 배경 오브젝트의 `m_LocalScale`이 화면 비율에 맞춰 바뀐다 → 되돌린다.
     - 테스트 실행은 `persistentDataPath`(`LocalLow/DefaultCompany/IdleGameProtoType/`)에 `TestResults.xml`과 `Unity/` 폴더를 남긴다 → 지운다.
     - 로그의 `UnityEditor.Search.SearchDatabase` `ArgumentOutOfRangeException`은 배치 모드 에디터 내부 예외로 프로젝트 코드와 무관하다.
   - 한계: 화면을 볼 수 없다. UI가 제대로 보이는지는 사용자 확인이 필요하다.
4. **Android 실기기 (adb)** — 최종 확인은 Android 빌드를 실기기에 설치해서 한다. 개발 빌드(`Development`)에는 개발자 도구가 들어 있다(CODEBASE.md "개발자 도구").
   - **adb는 PC 전체에서 한 버전만 쓴다.** adb 서버는 PC에 하나(포트 5037)이고, 버전이 다른 adb가 명령을 보내면 서버를 끄고 자기 버전으로 다시 띄운다. 그래서 다른 프로젝트(liveeye_kr 웹 개발)와 같은 PC에서 쓰면 서로의 서버를 꺼 버린다. 기준은 **Unity에 딸린 adb**이고, 다른 도구가 쓰는 SDK의 `platform-tools`도 같은 것으로 맞춰 둔다(회사 PC: `~/android-dev/sdk/platform-tools`를 Unity 것으로 교체, 원본은 `platform-tools-37.0.1-backup`). **Unity를 업그레이드하면 adb 버전이 바뀌므로 그쪽 `platform-tools`도 다시 맞춘다.**
   - 설정은 PC별 `.claude/settings.local.json`(원본: claude-sync `setup/`)의 `env`에 있다: `ADB`(Unity의 adb 경로), `ANDROID_SERIAL`(이 프로젝트 테스트 기기). `ANDROID_SERIAL`이 있으면 adb가 `-s` 없이도 그 기기에만 명령을 보낸다. 같은 PC에 다른 프로젝트가 쓰는 기기가 함께 연결돼 있을 수 있으므로 다른 기기에는 설치·실행·입력을 하지 않는다.
   - `adb kill-server`/`start-server`는 권한 규칙으로 막혀 있다(두 프로젝트 모두). 서버를 다시 띄우는 판단은 사용자가 한다.
   - 빌드: 사본 에디터(2)의 `build run`, 또는 원본 배치 모드 `-buildTarget Android`로 APK만 만들고(Build & Run을 쓰지 않음), 설치는 `"$ADB" install -r <apk>`. 확인은 `screencap`, `logcat -s Unity:*`, `shell input`. **배치 모드 에디터는 종료할 때 출력 폴더 `Temp/AndroidBuild/`를 지운다**(2026-11-24 확인). 그래서 출력은 git이 무시하는 `Builds/`(예: `Builds/idleproto.apk`)에 둔다. `Library/` 안으로는 Unity가 빌드를 거부한다. 빌드 캐시의 `Library/Bee/Android/Prj/IL2CPP/Gradle/launcher/build/outputs/apk/release/launcher-release.apk`에서 설치해도 된다. 배치 빌드에는 임시 `-executeMethod` 스크립트(`BuildPipeline.BuildPlayer`)를 쓰고 끝나면 지운다.
5. **Unity MCP(`mcp__UnityMCP__*`)** — 과거 세션에서 쓰던 방식. 세션에 연결돼 있을 때만 쓸 수 있다. `execute_code`는 종종 mono.exe 경로 길이 문제로 환경적 오류가 나는데, 코드 내용과 무관한 툴 자체 이슈인 경우가 있음 — 의심되면 `return 1+1;` 같은 최소 코드로 먼저 격리 확인.
