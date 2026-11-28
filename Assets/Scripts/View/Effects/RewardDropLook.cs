using System;
using UnityEngine;

// 보상 연출의 모양(docs/CONFIG_DESIGN.md "프리팹 필드"): 한 연출만 쓰는 값이라 그 연출의 씬 설정(CombatEffectManager의 직렬화 필드)에 있다.
// 그림(동전·상자 스프라이트, 드랍 프리팹)과 같은 자리에서 고친다. 게임 쪽 보상(골드·경험치)과는 무관하다.

// 보상 하나(동전 또는 상자)가 튀어나오는 모양.
[Serializable]
public struct RewardDropStyle
{
    [Tooltip("처치 위치 위로 시작하는 높이(월드 유닛)")]
    [SerializeField] private float startHeight;
    [Tooltip("떨어질 자리의 가로 흩어짐(±, 월드 유닛)")]
    [SerializeField] private float spreadX;
    [Tooltip("떨어질 자리의 세로 흩어짐(±, 월드 유닛)")]
    [SerializeField] private float spreadY;
    [Tooltip("튀어나와 떨어지는 시간(초). 이 범위에서 고른다")]
    [SerializeField] private float minDurationSeconds;
    [SerializeField] private float maxDurationSeconds;
    [Tooltip("크기(배율). 이 범위에서 고른다")]
    [SerializeField] private float minSize;
    [SerializeField] private float maxSize;
    [Tooltip("떨어지는 동안 돈다")]
    [SerializeField] private bool spin;

    public RewardDropStyle(float startHeight, float spreadX, float spreadY, float minDurationSeconds, float maxDurationSeconds,
        float minSize, float maxSize, bool spin)
    {
        this.startHeight = startHeight;
        this.spreadX = spreadX;
        this.spreadY = spreadY;
        this.minDurationSeconds = minDurationSeconds;
        this.maxDurationSeconds = maxDurationSeconds;
        this.minSize = minSize;
        this.maxSize = maxSize;
        this.spin = spin;
    }

    public float StartHeight => startHeight;
    public float SpreadX => spreadX;
    public float SpreadY => spreadY;
    public float MinDurationSeconds => minDurationSeconds;
    public float MaxDurationSeconds => maxDurationSeconds;
    public float MinSize => minSize;
    public float MaxSize => maxSize;
    public bool Spin => spin;
}

// 보상 그림의 움직임(동전·상자 공통): 포물선으로 떨어지며 눌렸다 펴지고, 잠시 머문 뒤 위로 떠오르며 사라진다.
[Serializable]
public struct RewardDropMotion
{
    [Tooltip("포물선의 높이(월드 유닛)")]
    [SerializeField] private float arcHeight;
    [Tooltip("떨어지는 동안 세로로 늘어나는 정도(0 = 그대로)")]
    [SerializeField] private float squash;
    [Tooltip("도는 보상의 회전 속도(도/초)")]
    [SerializeField] private float spinDegreesPerSecond;
    [Tooltip("떨어진 뒤 머무는 시간(초)")]
    [SerializeField] private float lingerSeconds;
    [Tooltip("사라지는 시간(초)")]
    [SerializeField] private float fadeSeconds;
    [Tooltip("사라지는 동안 떠오르는 속도(월드 유닛/초)")]
    [SerializeField] private float fadeRiseSpeed;

    public RewardDropMotion(float arcHeight, float squash, float spinDegreesPerSecond, float lingerSeconds, float fadeSeconds, float fadeRiseSpeed)
    {
        this.arcHeight = arcHeight;
        this.squash = squash;
        this.spinDegreesPerSecond = spinDegreesPerSecond;
        this.lingerSeconds = lingerSeconds;
        this.fadeSeconds = fadeSeconds;
        this.fadeRiseSpeed = fadeRiseSpeed;
    }

    public float ArcHeight => arcHeight;
    public float Squash => squash;
    public float SpinDegreesPerSecond => spinDegreesPerSecond;
    public float LingerSeconds => lingerSeconds;
    public float FadeSeconds => fadeSeconds;
    public float FadeRiseSpeed => fadeRiseSpeed;
}
