using System;
using System.Collections.Generic;
using UnityEngine;

// 화면 출력 설정(클라이언트 설정의 화면 출력 칸, docs/CONFIG_DESIGN.md "클라이언트 설정 에셋"). 플랫폼·환경마다 달라질 수 있는 값이다.
// 조립 지점(GameInitializer)이 시작할 때 엔진에 적용한다.
[Serializable]
public struct DisplaySettings
{
    [Tooltip("목표 렌더 프레임률(fps). Android는 정하지 않으면 30으로 그린다. 전투는 고정 단계(50Hz)와 화면 보간이라 결과는 이 값과 무관하고 움직임의 부드러움과 배터리만 바뀐다")]
    [SerializeField] private int targetFrameRate;

    public DisplaySettings(int targetFrameRate)
    {
        this.targetFrameRate = targetFrameRate;
    }

    public int TargetFrameRate => targetFrameRate;

    // 0보다 커야 한다: 0은 빈 값(직렬화 함정)이고, -1(플랫폼 기본값)은 쓰지 않기로 했다(정한 값을 명시한다).
    public void CollectErrors(List<string> errors)
    {
        if (targetFrameRate <= 0)
            errors.Add($"[ClientSettings] 목표 프레임률 {targetFrameRate}은 0보다 커야 합니다(플랫폼 기본값에 맡기지 않는다).");
    }
}
