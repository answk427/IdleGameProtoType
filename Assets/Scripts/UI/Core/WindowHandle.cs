using System;
using UnityEngine;

public enum WindowStatus
{
    Closed,       // 창이 스스로 닫음 (닫기 버튼, 결과 반환)
    Dismissed,    // 밖에서 닫음 (뒤로가기, 바깥 터치, 탭 전환, handle.Close)
    AlreadyOpen,  // 같은 창이 이미 열려 있어 열지 않음
    Failed,       // 열기 실패 (로그 남음)
    Cancelled,    // UIRoot가 사라져 취소됨
}

public readonly struct WindowResult<T>
{
    public WindowStatus Status { get; }

    // Status가 Closed일 때만 의미가 있다.
    public T Value { get; }

    public WindowResult(WindowStatus status, T value)
    {
        Status = status;
        Value = value;
    }
}

// Open이 즉시 돌려주는 손잡이. 실패도 예외가 아니라 Closed의 결과로 온다.
public sealed class WindowHandle
{
    private readonly AwaitableSignal<WindowStatus> closed = new AwaitableSignal<WindowStatus>();

    internal Action RequestClose;

    internal WindowHandle() { }

    // 읽을 때마다 새 Awaitable을 준다. 꺼낸 것을 변수에 담아 두 번 await하지는 말 것.
    public Awaitable<WindowStatus> Closed => closed.Wait();

    public void Close() => RequestClose?.Invoke();

    internal void Complete(WindowStatus status)
    {
        RequestClose = null;
        closed.Set(status);
    }
}

public sealed class WindowHandle<T>
{
    private readonly AwaitableSignal<WindowResult<T>> closed = new AwaitableSignal<WindowResult<T>>();

    internal Action RequestClose;

    internal WindowHandle() { }

    public Awaitable<WindowResult<T>> Closed => closed.Wait();

    public void Close() => RequestClose?.Invoke();

    internal void Complete(WindowResult<T> result)
    {
        RequestClose = null;
        closed.Set(result);
    }
}
