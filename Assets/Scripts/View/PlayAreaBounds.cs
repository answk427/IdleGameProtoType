using System;
using System.Collections.Generic;
using UnityEngine;

// 카메라(Orthographic)가 보여주는 월드 영역과, 화면 하단 UI가 차지하는 자리를 기준으로
// '몬스터/플레이어가 위치해야 하는 플레이 가능 영역(월드 좌표)'을 계산하는 유틸리티. Y는 그림만의 값이다(전투는 x만 쓴다).
//
// 바닥 = 하단 UI(HUD의 BottomUIRoot)의 윗변. 하단 UI의 높이는 그 RectTransform 한 곳이 원천이라(탭 창의 자리도 같은 HUD에서 나온다)
// 하단 UI를 바꾸면 BattleView(전투원 그림의 바닥 높이)와 배경(BackgroundFitter)이 따라온다. 예전에는 같은 비율이 여기(숫자)에도 있었다.
// 비율은 화면 영역이 정해졌을 때 다시 잰다(Refresh: 조립 지점이 UI의 안전 영역을 적용한 뒤, 그 뒤로는 UIRoot.LayoutChanged).
// 조립 지점(GameInitializer)이 필요한 쪽에 넘긴다(정적 조회 없음).
public class PlayAreaBounds : MonoBehaviour
{
    [SerializeField] private Camera targetCamera;

    [Tooltip("화면 하단 UI 영역(HUD의 BottomUIRoot). 이 영역의 윗변이 플레이 영역의 바닥이다")]
    [SerializeField] private RectTransform bottomUiArea;

    [Tooltip("화면 상단에 남겨둘 여백 비율 (선택, 상단 HUD 등과 겹치지 않도록)")]
    [SerializeField] private float topUiScreenRatio = 0f;

    [Tooltip("바닥(MinPlayableY)에서 캐릭터 발 위치까지 추가로 띄울 여백(월드 유닛). 피벗이 발이면 보통 0.")]
    [SerializeField] private float groundOffset = 0f;

    // 하단 UI 윗변의 화면 비율(0~1). Refresh가 잰다.
    private float bottomUiScreenRatio;

    // 바닥(하단 UI 비율)이 바뀌었다. 배경 맞춤이 구독한다.
    public event Action Changed;

    private void Awake()
    {
        if (targetCamera == null) targetCamera = Camera.main;
        Refresh();
    }

    // 하단 UI의 윗변을 다시 잰다(그 Canvas 안의 비율, ScreenSpace). 바뀌었으면 알린다. 에디터(편집 중)는 배경 맞춤이 매번 부른다.
    // 잴 수 없으면(연결이 없거나 Canvas에 아직 크기가 없음) 지난 값을 그대로 둔다.
    public void Refresh()
    {
        if (!ScreenSpace.TryNormalizedRect(bottomUiArea, out Rect area)) return;
        float ratio = Mathf.Clamp01(area.yMax);
        if (ratio == bottomUiScreenRatio) return;
        bottomUiScreenRatio = ratio;
        Changed?.Invoke();
    }

    // 하단 UI 윗변의 화면 비율(0~1).
    public float BottomUiScreenRatio => bottomUiScreenRatio;

    // 씬 구성 검사(조립 지점이 모은다).
    public void CollectReferenceErrors(List<string> errors)
    {
        if (bottomUiArea == null) errors.Add("[PlayAreaBounds] bottomUiArea(HUD의 BottomUIRoot)가 연결되지 않았습니다.");
    }

    // 카메라가 보여주는 전체 세로 절반 높이 (orthographicSize)
    private float HalfHeight => targetCamera.orthographicSize;
    private float HalfWidth => HalfHeight * targetCamera.aspect;

    // 플레이 가능 영역의 월드 Y 최저값 (이 아래는 하단 UI 영역)
    public float MinPlayableY => -HalfHeight + (HalfHeight * 2f * bottomUiScreenRatio);

    // 플레이 가능 영역의 월드 Y 최고값 (상단 여백 고려)
    public float MaxPlayableY => HalfHeight - (HalfHeight * 2f * topUiScreenRatio);

    // 카메라가 보여주는 월드 X 범위 (좌우는 보통 스폰 anchor로 별도 관리하지만 참고용으로 제공)
    public float MinPlayableX => -HalfWidth;
    public float MaxPlayableX => HalfWidth;

    // 플레이어/몬스터가 '항상 바닥에 서 있는 것처럼' 보이도록 쓰는 고정 Y값.
    // 범위(Min~Max) 안 임의 위치가 아니라, 이 한 값만 사용한다.
    public float GroundY => MinPlayableY + groundOffset;

    // 주어진 월드 Y가 플레이 가능 영역(=UI에 가려지지 않는 영역) 안에 있는지 검사
    public bool IsWithinPlayableArea(float worldY)
    {
        return worldY >= MinPlayableY && worldY <= MaxPlayableY;
    }

    // 월드 Y를 플레이 가능 영역 안으로 강제 클램프
    public float ClampToPlayableY(float worldY)
    {
        return Mathf.Clamp(worldY, MinPlayableY, MaxPlayableY);
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (targetCamera == null) return;
        if (!Application.isPlaying) Refresh();

        float halfW = HalfWidth;
        float minY = MinPlayableY;
        float maxY = MaxPlayableY;

        // 플레이 가능 영역의 상/하단 경계선
        Gizmos.color = Color.green;
        Gizmos.DrawLine(new Vector3(-halfW, minY, 0), new Vector3(halfW, minY, 0));
        Gizmos.DrawLine(new Vector3(-halfW, maxY, 0), new Vector3(halfW, maxY, 0));

        // 하단 UI에 가려지는 영역을 반투명 빨간 박스로 표시
        float bottomUiHeight = minY - (-HalfHeight);
        Vector3 bottomUiCenter = new Vector3(0, -HalfHeight + bottomUiHeight / 2f, 0);
        Vector3 bottomUiSize = new Vector3(halfW * 2f, bottomUiHeight, 0.1f);
        Gizmos.color = new Color(1f, 0f, 0f, 0.25f);
        Gizmos.DrawCube(bottomUiCenter, bottomUiSize);

        // 상단 여백 영역(있다면) 표시
        if (topUiScreenRatio > 0f)
        {
            float topUiHeight = HalfHeight - maxY;
            Vector3 topUiCenter = new Vector3(0, HalfHeight - topUiHeight / 2f, 0);
            Vector3 topUiSize = new Vector3(halfW * 2f, topUiHeight, 0.1f);
            Gizmos.DrawCube(topUiCenter, topUiSize);
        }
    }
#endif
}
