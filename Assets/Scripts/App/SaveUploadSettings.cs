using System;
using System.Collections.Generic;
using UnityEngine;

// 세이브 올리기 설정(클라이언트 설정의 세이브 올리기 칸, docs/SERVER_DESIGN.md 8-17, docs/CONFIG_DESIGN.md "클라이언트 설정 에셋").
// 서버 사본을 얼마나 자주 갱신할지는 클라이언트의 통신 동작이라 엑셀이 아니다. 조립 지점이 세이브 저장소(ServerSaveStorage)에 넘긴다.
[Serializable]
public struct SaveUploadSettings
{
    [Tooltip("세이브 올리기 사이의 최소 간격(초, 실제 시간). 저장 계기가 이보다 자주 와도 요청은 간격마다 하나다")]
    [SerializeField] private double intervalSeconds;

    public SaveUploadSettings(double intervalSeconds)
    {
        this.intervalSeconds = intervalSeconds;
    }

    public double IntervalSeconds => intervalSeconds;

    // 0보다 큰 유한한 수(0은 빈 값: 직렬화 함정. 0이면 저장할 때마다 보내게 된다).
    public void CollectErrors(List<string> errors)
    {
        if (!(intervalSeconds > 0d) || double.IsInfinity(intervalSeconds))
            errors.Add($"[ClientSettings] 세이브 올리기 간격 {intervalSeconds}초는 0보다 큰 유한한 수여야 합니다.");
    }
}
