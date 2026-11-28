using UnityEngine;
using UnityEngine.UI;

// 입력 차단 중 기다림이 길어지면 보이는 스피너(docs/UI_DESIGN.md 7장). 모양(그림, 크기, 색)과 회전 속도는 이 프리팹이 갖는다
// (UIRoot가 참조하고 InputBlocker가 차단 층에 하나 만든다). 언제 보일지는 InputBlocker가 정한다(화면 설정의 스피너 지연).
// 전용 아트가 생기면 이 프리팹의 그림만 바꾼다.
[RequireComponent(typeof(Image))]
public sealed class InputSpinner : MonoBehaviour
{
    [Tooltip("회전 속도(도/초, 시계 방향). 화면 시간으로 돈다(게임이 멈춰도 돈다)")]
    [SerializeField] private float degreesPerSecond = 180f;

    private Image image;

    private Image Image => image != null ? image : image = GetComponent<Image>();

    public bool Visible
    {
        get => Image.enabled;
        set => Image.enabled = value;
    }

    // InputBlocker.Tick이 보이는 동안 매 프레임 부른다.
    public void Spin(float unscaledDeltaSeconds) => transform.Rotate(0f, 0f, -degreesPerSecond * unscaledDeltaSeconds);
}
