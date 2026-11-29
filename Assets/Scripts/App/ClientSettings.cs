using System.Collections.Generic;
using UnityEngine;

// 클라이언트 설정 한 벌(docs/CONFIG_DESIGN.md "클라이언트 설정 에셋"). 클라이언트만 쓰는 제품 동작 값 가운데 여러 곳이 같이 쓰거나,
// 다른 값과 관계가 있거나, 환경·플랫폼·(나중에) 원격으로 달라질 수 있는 것을 칸별로 모은다:
//   - 화면(UISettings): 화면 시간 규칙(스피너 지연, 더블탭 간격), 스타일(장비 등급 색). UIRoot.Prepare에 넘긴다.
//   - 통신(ServerCommandSettings): 서버 명령의 시간 제한·자동 재시도·간격. 명령 서비스에 넘긴다. 진짜 서버가 생기면 원격 설정의 기본값이 된다.
//   - 화면 출력(DisplaySettings): 목표 렌더 프레임률. 조립 지점이 시작할 때 엔진에 적용한다(플랫폼마다 달라질 수 있는 첫 값).
//   - 세이브 올리기(SaveUploadSettings): 서버 사본을 올리는 최소 간격. 세이브 저장소(ServerSaveStorage)에 넘긴다.
// 게임 규칙 수치(엑셀), 한 연출만 쓰는 값(프리팹 필드), 정의·진단 값(코드 const)은 여기 두지 않는다.
//
// 조립 지점(GameInitializer)이 씬 참조로 받아 값으로 나눠 준다(정적 조회 없음). 받는 쪽은 읽기만 한다.
// 검사는 칸마다(CollectErrors)이고 층을 넘는 관계(통신의 최대 대기 < 입력 차단 경고)는 여기서 본다(게임 층의 통신 설정은 UI를 모른다).
// 환경(개발·QA·라이브)마다 값이 달라지면 환경별 에셋을 두고 빌드 프로필이 고른다. 지금은 다른 값이 없어 한 벌이다.
// 코드에는 새 에셋의 기본값을 두지 않는다: 빈 값(0)은 검사가 거부한다(필드 이름을 바꾸면 값이 소리 없이 0이 되는 직렬화 함정).
[CreateAssetMenu(fileName = "ClientSettings", menuName = "Data/Client Settings")]
public sealed class ClientSettings : ScriptableObject
{
    [Tooltip("화면: 시간 규칙과 스타일")]
    [SerializeField] private UISettings ui = new UISettings();
    [Tooltip("통신: 서버 명령의 시간 규칙(시도 제한, 자동 재시도, 간격). 최대 대기는 입력 차단 경고보다 짧아야 한다")]
    [SerializeField] private ServerCommandSettings network;
    [Tooltip("화면 출력: 목표 렌더 프레임률")]
    [SerializeField] private DisplaySettings display;
    [Tooltip("세이브 올리기: 서버 사본을 올리는 최소 간격")]
    [SerializeField] private SaveUploadSettings saveUpload;

    public UISettings UI => ui;
    public ServerCommandSettings Network => network;
    public DisplaySettings Display => display;
    public SaveUploadSettings SaveUpload => saveUpload;

    // 씬 구성 검사(에디터, 빌드 전)와 시작할 때의 참조 검사가 부른다. 비어 있으면 정상.
    public void CollectErrors(List<string> errors)
    {
        if (ui == null) errors.Add($"[ClientSettings] {name}: 화면 설정이 없습니다.");
        else ui.CollectErrors(errors);
        network.CollectErrors(errors, InputBlocker.WarningSeconds);
        display.CollectErrors(errors);
        saveUpload.CollectErrors(errors);
    }
}
