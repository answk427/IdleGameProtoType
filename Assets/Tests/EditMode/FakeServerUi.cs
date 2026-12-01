using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// 서버 명령 UI 시험 도구(docs/SERVER_DESIGN.md 8-11 ServerCommandFlowTests): 확인창과 입력 차단의 가짜.

// 확인창: 물은 것을 쥐고 있다가 Answer로 답한다(답하기 전에는 기다리는 쪽이 멈춰 있다).
// 진짜 서비스처럼 묻는 쪽이 취소하면 닫히고 "아니오"다(DialogService). 줄 세우기는 흉내 내지 않는다(한 번에 하나만 묻는 시험용).
public sealed class FakeDialogs : IDialogService
{
    public readonly List<ConfirmArgs> Asked = new List<ConfirmArgs>();
    private AwaitableCompletionSource<bool> pending;

    public bool IsOpen => pending != null;

    public Awaitable<bool> Confirm(ConfirmArgs args, CancellationToken cancellation = default)
    {
        Asked.Add(args);
        var source = new AwaitableCompletionSource<bool>();
        pending = source;
        if (cancellation.CanBeCanceled) cancellation.Register(() => { if (pending == source) Answer(false); });
        return source.Awaitable;
    }

    public void Answer(bool yes)
    {
        AwaitableCompletionSource<bool> source = pending ?? throw new InvalidOperationException("떠 있는 확인창이 없다");
        pending = null;
        source.SetResult(yes);
    }
}

// 입력 차단: 지금 쥔 차단 수와 이유.
public sealed class FakeInputBlock
{
    public readonly List<string> Reasons = new List<string>();
    public int Active { get; private set; }

    public IDisposable Acquire(string reason)
    {
        Reasons.Add(reason);
        Active++;
        return new Lease(this);
    }

    private sealed class Lease : IDisposable
    {
        private FakeInputBlock owner;

        public Lease(FakeInputBlock owner)
        {
            this.owner = owner;
        }

        public void Dispose()
        {
            if (owner == null) return;
            owner.Active--;
            owner = null;
        }
    }
}

// 명령 서비스의 가짜: 명령마다 끝나지 않은 ServerCall을 주고, 시험이 Complete로 결과를 낸다. 부른 것을 기록한다.
public sealed class FakeServerCommands : IServerCommands
{
    public readonly ReactiveProperty<ServerConnection> ConnectionValue = new ReactiveProperty<ServerConnection>(ServerConnection.Online);
    public readonly ReactiveProperty<bool> FreeGemReadyValue = new ReactiveProperty<bool>(false);
    public readonly List<string> Log = new List<string>();
    private int nextId;

    public FakeServerCommands()
    {
        Clock = new ServerClock(() => 0d);
    }

    public IReadOnlyReactiveProperty<ServerConnection> Connection => ConnectionValue;
    public IReadOnlyReactiveProperty<bool> FreeGemReady => FreeGemReadyValue;
    public ServerClock Clock { get; }
    public bool IsBusy { get; set; }

    public ServerCall<GachaReward> LastGacha { get; private set; }
    public ServerCall<long> LastFreeGems { get; private set; }

    public ServerCall<GachaReward> Gacha(int productId)
    {
        Log.Add("Gacha:" + productId);
        return LastGacha = new ServerCall<GachaReward>(TestRequests.Gacha("f" + (++nextId), productId));
    }

    public ServerCall<long> ClaimFreeGems()
    {
        Log.Add("ClaimFreeGems");
        return LastFreeGems = new ServerCall<long>(TestRequests.FreeGems("f" + (++nextId)));
    }

    public ServerCall<long> RefreshState()
    {
        Log.Add("RefreshState");
        return new ServerCall<long>(TestRequests.Query("f" + (++nextId)));
    }

    public bool TryRetry<T>(ServerCall<T> unknown, out ServerCall<T> retried)
    {
        Log.Add("Retry:" + unknown.RequestId);
        retried = new ServerCall<T>(unknown.Request);
        if (retried is ServerCall<GachaReward> gacha) LastGacha = gacha;
        if (retried is ServerCall<long> free) LastFreeGems = free;
        return true;
    }

    public bool Abandon<T>(ServerCall<T> unknown)
    {
        Log.Add("Abandon:" + unknown.RequestId);
        return true;
    }

    public static void Complete<T>(ServerCall<T> call, CommandResult<T> result) => call.Complete(result);
}
