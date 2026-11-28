using System;
using System.Collections;
using UnityEngine;

// 보상 그림 하나의 움직임. 모양(포물선, 회전, 머무는 시간, 사라짐)은 보상 연출의 씬 설정(RewardDropMotion)이 넘긴다.
public class RewardDropEffect : MonoBehaviour
{
    private SpriteRenderer spriteRenderer;
    private Coroutine playRoutine;

    private Action<GameObject> onComplete;
    private RewardDropMotion motion;

    // 튀어나와 떨어지는 궤적의 시작과 끝(월드). 원점 재설정 때 같이 옮긴다.
    private Vector3 startPosition;
    private Vector3 endPosition;

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
        {
            spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
        }
    }

    public void Play(
        Sprite sprite,
        Color color,
        Vector3 startPosition,
        Vector3 landingOffset,
        float duration,
        float size,
        int sortingOrder,
        bool rotate,
        in RewardDropMotion motion,
        Action<GameObject> returnAction)
    {
        if (playRoutine != null)
        {
            StopCoroutine(playRoutine);
        }

        spriteRenderer.sprite = sprite;
        spriteRenderer.color = color;
        spriteRenderer.sortingOrder = sortingOrder;
        transform.position = startPosition;
        transform.localScale = Vector3.one * size;

        onComplete = returnAction;
        this.motion = motion;
        this.startPosition = startPosition;
        endPosition = startPosition + landingOffset;
        playRoutine = StartCoroutine(PlayRoutine(duration, rotate));

    }

    // 원점 재설정(CombatEffectManager.ShiftOrigin): 궤적과 지금 위치를 같은 양만큼 옮긴다.
    public void ShiftOrigin(float delta)
    {
        startPosition.x -= delta;
        endPosition.x -= delta;
        Vector3 position = transform.position;
        position.x -= delta;
        transform.position = position;
    }

    private IEnumerator PlayRoutine(float duration, bool rotate)
    {
        float elapsed = 0f;
        Color startColor = spriteRenderer.color;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            Vector3 position = Vector3.Lerp(startPosition, endPosition, t);
            position.y += Mathf.Sin(t * Mathf.PI) * motion.ArcHeight;
            transform.position = position;

            float squash = 1f + Mathf.Sin(t * Mathf.PI) * motion.Squash;
            transform.localScale = new Vector3(transform.localScale.x, squash * Mathf.Abs(transform.localScale.x), 1f);

            if (rotate)
            {
                transform.Rotate(0f, 0f, motion.SpinDegreesPerSecond * Time.deltaTime);
            }

            yield return null;
        }

        yield return new WaitForSeconds(motion.LingerSeconds);

        elapsed = 0f;
        float fadeDuration = motion.FadeSeconds;
        while (elapsed < fadeDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / fadeDuration);
            spriteRenderer.color = new Color(startColor.r, startColor.g, startColor.b, 1f - t);
            transform.position += Vector3.up * (Time.deltaTime * motion.FadeRiseSpeed);
            yield return null;
        }

        onComplete.Invoke(gameObject);
    }
}
