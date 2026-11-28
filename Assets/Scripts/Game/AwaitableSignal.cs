using System.Collections.Generic;
using UnityEngine;

// 여러 번, 여러 곳에서 기다릴 수 있는 1회성 완료 신호. 창의 Closed(UI_DESIGN 6-3)와 서버 명령의 Completed(docs/SERVER_DESIGN.md 8-6)가 쓴다.
// Awaitable은 풀에서 재사용돼 같은 인스턴스를 두 번 await하면 예외가 나므로, 기다리는 쪽마다 따로 만든다(Wait를 부를 때마다 새것).
// 예전에는 UI 안의 WindowSignal이었다. 서버 명령(게임 층)도 같은 모양으로 기다려서 여기로 옮겼다.
// 메인 스레드 전용이다. 이어지는 코드는 Set 안에서 바로 돈다.
public sealed class AwaitableSignal<T>
{
    private readonly List<AwaitableCompletionSource<T>> waiters = new List<AwaitableCompletionSource<T>>();
    private bool isSet;
    private T value;

    public bool IsSet => isSet;

    public Awaitable<T> Wait()
    {
        var source = new AwaitableCompletionSource<T>();
        Awaitable<T> awaitable = source.Awaitable;

        if (isSet) source.SetResult(value);
        else waiters.Add(source);

        return awaitable;
    }

    // 처음 한 번만 받는다(두 번째부터는 무시).
    public void Set(T result)
    {
        if (isSet) return;
        isSet = true;
        value = result;

        // 이어지는 코드가 다시 기다릴 수 있으므로 복사본을 순회한다.
        AwaitableCompletionSource<T>[] current = waiters.ToArray();
        waiters.Clear();
        foreach (AwaitableCompletionSource<T> waiter in current) waiter.SetResult(value);
    }
}
