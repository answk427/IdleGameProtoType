using TMPro;
using UnityEngine;

// 프리팹·씬에 고정으로 놓인 글 하나(현지화 자리, docs/UI_DESIGN.md 10-11): 버튼 이름, 창 제목, 머리 글.
// 키만 갖고 글은 화면 글 표에서 온다. 창은 WindowManager가 만들 때, HUD는 UIRoot.Prepare가 채운다(ApplyAll).
// 프리팹에 적힌 글은 편집할 때 보는 자리 글이다(실행하면 표의 글로 바뀐다).
// - 키는 TextKeys의 상수여야 한다(구조 테스트가 UI 프리팹과 씬을 훑는다).
// - 값이 바뀌는 글(코드가 쓰는 글)에는 붙이지 않는다. 기호(닫기 "X")도 글이 아니라 붙이지 않는다.
// 두 번째 언어(Unity Localization)가 오면 LocalizeStringEvent가 이 자리다.
[RequireComponent(typeof(TMP_Text))]
[DisallowMultipleComponent]
public sealed class TextLabel : MonoBehaviour
{
    [SerializeField] private string key;

    public string Key => key;

    public void Apply(UIText text) => GetComponent<TMP_Text>().text = text.Get(key);

    // root 아래(꺼진 것 포함)의 고정 글을 모두 채운다.
    public static void ApplyAll(GameObject root, UIText text)
    {
        foreach (TextLabel label in root.GetComponentsInChildren<TextLabel>(true)) label.Apply(text);
    }
}
