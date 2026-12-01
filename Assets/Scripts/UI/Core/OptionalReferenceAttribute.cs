using System;

// 비워 두어도 되는 직렬화 참조의 표시(docs/UI_DESIGN.md 10-12). 화면 UI의 직렬화 참조는 모두 채워져 있어야 하고(UIReferenceCheck),
// 이 표시가 있는 칸만 비어 있어도 된다. 그런 칸을 읽는 코드는 비어 있는 경우를 다뤄야 한다.
[AttributeUsage(AttributeTargets.Field)]
public sealed class OptionalReferenceAttribute : Attribute
{
}
