using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

// 창 로드/열기/닫기, 스택, 정렬 순서, 뒤로가기, 열린 창 Tick (docs/UI_DESIGN.md 6장).
//
// - 스택(windows)은 닫는 순서, UISortBand는 그리는 순서. 깊이는 저장하지 않고 스택에서 매번 계산한다.
// - 스택은 항상 [로드된 창: 구분 순, 같은 구분은 열린 순] + [로드 중인 창]이다(6-4). 그래서 스택 맨 위가 화면 맨 위다:
//   System 창 위로 Popup이 열려도 Popup은 그 밑에 들어가고, 뒤로가기는 System 창이 받는다.
//   창의 구분은 프리팹을 로드해야 알므로(옵션은 View의 가상 프로퍼티) 로드 중인 창은 맨 위에 두고(뒤로가기를 먹기만 한다),
//   로드가 끝나는 순간 자기 구분 자리로 옮긴다.
// - Exclusive 창(탭)은 열릴 때 System 구분 밑의 창을 닫는다(CloseBelow). 스택 방식도 구분처럼 로드해야 알므로
//   로드가 끝난 순간에 적용하고, 자기보다 먼저 열기를 요청한 창에만 적용한다. 그래서 결과가 요청할 때 알았던 것과 같다
//   (나중에 요청한 팝업은 새 탭 위에 남는다). 새 창의 로드가 실패하면 이전 창은 그대로다.
// - 요청 큐는 없다. 같은 창이 열려 있으면 AlreadyOpen, 로드 중 입력은 InputBlocker가 막는다.
// - 어떤 창이 있고 무엇이 필요한지는 모른다. 조립은 UIRoot가 Bind로 한다.
// - 창 내용의 자리는 창의 영역(WindowOptions.Region)이고 사각형은 UIRoot가 준다(regionOf: 안전 영역, HUD의 탭 내용 영역).
//   열 때마다 맞추고, 안전 영역이 바뀌면 UIRoot가 RefreshRegions를 부른다.
// - 모달이 보인 뒤 더블탭 간격(UITimingSettings.DoubleTapIntervalSeconds) 안의 바깥 터치로는 닫지 않는다(더블탭의 둘째 탭이 방금 뜬 딤에 떨어져 바로 닫히던 것).
// - 전환 연출은 그림만 바꾼다(docs/UI_DESIGN.md 10-9). 열기·닫기·결과·스택·입력은 지금처럼 즉시 정하고, 창의 그림은
//   보임 진행(WindowHost.Progress)을 따라 Tick에서 화면 시간으로 움직인다. 닫힌 창은 스택에서 바로 빠지고 잔상만 남는다
//   (입력을 받지 않고, 마지막 정렬 순서를 그대로 쓴다). 딤의 입력은 논리상 맨 위 모달을, 그림은 그 창의 보이는 정도(같은 곡선)를 따른다.
public sealed class WindowManager : IDisposable
{
    private readonly Transform root;
    private readonly IWindowLoader loader;
    private readonly InputBlocker inputBlocker;
    private readonly WindowDim dim;
    private readonly UISettings settings;
    private readonly UIText text;
    private readonly Func<float> screenTime;
    private readonly Func<WindowRegion, Rect> regionOf;

    private readonly Dictionary<Type, Binding> bindings = new Dictionary<Type, Binding>();
    private readonly Dictionary<Type, WindowHost> hosts = new Dictionary<Type, WindowHost>();
    private readonly Dictionary<UISortBand, int> depths = new Dictionary<UISortBand, int>();

    // 인덱스 0이 바닥, 마지막이 맨 위. 로드 중인 창도 들어 있다(로드 중에 닫을 수 있어야 해서). 순서 규칙은 맨 위 주석.
    private readonly List<Entry> windows = new List<Entry>();

    private readonly ReactiveProperty<bool> hasModal = new ReactiveProperty<bool>();

    // 보임 진행이 움직이는 창(열리는 중, 닫힌 창의 잔상). Tick이 화면 시간으로 진행시킨다.
    private readonly List<WindowHost> animating = new List<WindowHost>();

    private Entry topModal;
    // 맨 위 모달이 없을 때 딤의 그림을 가진, 사라지는 중인 모달의 잔상(입력은 이미 꺼짐). 없으면 null.
    private WindowHost dimFading;
    private bool isDisposed;

    // 열기 요청 순번. Exclusive가 "먼저 요청된 창"을 가리는 데 쓴다(스택 안의 위치는 구분 순이라 요청 순서가 아니다).
    private long nextSequence;

    public IReadOnlyReactiveProperty<bool> HasModal => hasModal;

    // settings: 화면 설정 한 벌(창에 넘기고, 바깥 터치 유예에 쓴다). text: 화면 글(창 프리팹의 고정 글 TextLabel을 만들 때 채운다).
    // screenTime: 화면 시간(초, 기본 Time.unscaledTime). regionOf: 영역의 화면 비율 사각형(기본은 화면 전체). 시험이 주입한다.
    public WindowManager(Transform root, IWindowLoader loader, InputBlocker inputBlocker, UISettings settings, UIText text,
        Func<float> screenTime = null, Func<WindowRegion, Rect> regionOf = null)
    {
        this.root = root;
        this.loader = loader;
        this.inputBlocker = inputBlocker;
        this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        this.text = text ?? throw new ArgumentNullException(nameof(text));
        this.screenTime = screenTime ?? (() => Time.unscaledTime);
        this.regionOf = regionOf ?? (_ => new Rect(0f, 0f, 1f, 1f));
        dim = new WindowDim(root, HandleOutsideClicked);
    }

    // 로드된 창의 자리를 영역에 다시 맞춘다. 안전 영역이나 화면 크기가 바뀌었을 때 UIRoot가 부른다.
    public void RefreshRegions()
    {
        foreach (Entry entry in windows)
        {
            if (entry.IsLoaded && entry.Host.IsAlive) entry.Host.Place(regionOf(entry.Options.Region));
        }
    }

    // ── 조립 ───────────────────────────────────────────────

    public void Bind<TWindow, TArgs>(Func<TWindow, TArgs, IWindowContext, IWindowPresenter> createPresenter)
        where TWindow : UIWindow<TArgs>
        where TArgs : IWindowArgs<TWindow>
    {
        bindings.Add(typeof(TWindow), new Binding(typeof(TArgs),
            (view, args, entry) => createPresenter((TWindow)view, (TArgs)args, entry)));
    }

    public void Bind<TWindow, TArgs, TResult>(Func<TWindow, TArgs, IWindowContext<TResult>, IWindowPresenter> createPresenter)
        where TWindow : UIWindow<TArgs, TResult>
        where TArgs : IWindowArgs<TWindow, TResult>
    {
        bindings.Add(typeof(TWindow), new Binding(typeof(TArgs),
            (view, args, entry) => createPresenter((TWindow)view, (TArgs)args, new ResultContext<TResult>(entry))));
    }

    // ── 열기 / 닫기 ─────────────────────────────────────────

    public WindowHandle Open<TWindow>(IWindowArgs<TWindow> args) where TWindow : UIWindow
    {
        var handle = new WindowHandle();
        var entry = new Entry(this, typeof(TWindow), nextSequence++, (status, _) => handle.Complete(status));
        handle.RequestClose = entry.Dismiss;

        Begin(entry, args);
        return handle;
    }

    public WindowHandle<TResult> Open<TWindow, TResult>(IWindowArgs<TWindow, TResult> args) where TWindow : UIWindow
    {
        var handle = new WindowHandle<TResult>();
        var entry = new Entry(this, typeof(TWindow), nextSequence++, (status, value) =>
            handle.Complete(new WindowResult<TResult>(status, value is TResult result ? result : default)));
        handle.RequestClose = entry.Dismiss;

        Begin(entry, args);
        return handle;
    }

    // 맨 위 창에게 먼저 기회를 주고, 처리하지 않으면 닫는다. 창이 하나도 없으면 false.
    public bool Back()
    {
        if (windows.Count == 0) return false;

        Entry top = windows[windows.Count - 1];
        if (top.State != WindowState.Open) return true; // 여는 중에는 먹기만 한다

        if (!top.Host.View.OnBack() && top.Options.CloseOnBack) Close(top, WindowStatus.Dismissed);
        return true;
    }

    // band보다 낮은 구분의 창을 위에서부터 닫는다(Dismissed). 탭 전환(Exclusive)은 System 밑의 창만 닫는다:
    // System 구분(치명 오류, 강제 안내)은 화면 이동과 상관없이 남아야 한다.
    // 로드 중인 창은 구분을 아직 모르므로 그 자리에서 닫지 않고 기준만 기억해 두었다가, 로드가 끝날 때 같은 규칙을 적용한다.
    // 그래서 결과가 구분을 처음부터 알았던 것과 같다(로드 중인 System 창은 남고, 로드 중인 Popup은 새 탭 위에 뜨지 않는다).
    public void CloseBelow(UISortBand band) => CloseBelow(band, long.MaxValue);

    // requestedBefore보다 먼저 열기를 요청한 창만 본다(Exclusive 창이 자기와 나중에 요청된 창을 건드리지 않게).
    private void CloseBelow(UISortBand band, long requestedBefore)
    {
        Entry[] current = windows.ToArray();
        for (int i = current.Length - 1; i >= 0; i--)
        {
            Entry entry = current[i];
            if (entry.Sequence >= requestedBefore || entry.State == WindowState.Closed) continue;

            if (!entry.IsLoaded) entry.RememberCloseBelow(band);
            else if (entry.Options.Band < band) Close(entry, WindowStatus.Dismissed);
        }
    }

    // 디버그 표시용 읽기 전용 사본(UIRoot.Describe → 개발자 도구).
    public void Describe(UIDebugSnapshot into)
    {
        foreach (Entry entry in windows)
        {
            bool loaded = entry.IsLoaded;
            into.Windows.Add(new UIDebugSnapshot.WindowInfo(
                entry.WindowType.Name,
                loaded,
                loaded ? entry.Options.Band : default,
                loaded && entry.Host.IsAlive ? entry.Host.Order : 0,
                entry.State == WindowState.Open,
                loaded && entry.Options.Modal));
        }

        into.DimOrder = topModal != null && topModal.Host != null && topModal.Host.IsAlive ? UISort.DimOrder(topModal.Host.Order) : (int?)null;
    }

    // 창마다 격리한다(구조 점검 C4): 한 창의 Presenter가 예외를 내도 그 프레임의 나머지 창은 돈다(반응형 코어가 구독자 예외를
    // 격리하는 것과 같은 규칙). 예외를 낸 창은 닫지 않는다(다음 프레임에도 Tick을 받는다, 로그는 지금처럼 프레임마다).
    public void Tick()
    {
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            // Tick 안에서 창이 닫히면 목록이 줄어든다.
            if (i >= windows.Count) continue;

            Entry entry = windows[i];
            if (entry.State != WindowState.Open || entry.Presenter == null) continue;

            try
            {
                entry.Presenter.Tick();
            }
            catch (Exception e)
            {
                Debug.LogException(e, entry.Host != null && entry.Host.IsAlive ? entry.Host.View : null);
            }
        }

        AdvanceTransitions();
    }

    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        CloseEvery(WindowStatus.Cancelled);

        // 스택 밖의 잔상(이미 닫힌 창)도 남기지 않는다.
        foreach (WindowHost host in animating) host.Hide();
        animating.Clear();
        dimFading = null;
        dim.Hide();
    }

    private void Begin(Entry entry, object args)
    {
        if (isDisposed)
        {
            Close(entry, WindowStatus.Cancelled);
            return;
        }

        if (args == null || !bindings.TryGetValue(entry.WindowType, out Binding binding) || binding.ArgsType != args.GetType())
        {
            Debug.LogError($"[WindowManager] {entry.WindowType.Name}을(를) 열 수 없습니다. UIRoot의 Bind와 인자 타입을 확인하세요.");
            Close(entry, WindowStatus.Failed);
            return;
        }

        foreach (Entry other in windows)
        {
            if (other.WindowType != entry.WindowType) continue;

            Close(entry, WindowStatus.AlreadyOpen);
            return;
        }

        windows.Add(entry);
        OpenAsync(entry, binding, args);
    }

    // 예외는 전부 여기서 결과(Failed)로 바꾸므로 async void로 시작해도 새지 않는다.
    private async void OpenAsync(Entry entry, Binding binding, object args)
    {
        try
        {
            // 로더가 취소를 무시해도 잠금이 남지 않도록 lease는 Entry가 들고 Close가 푼다.
            entry.InputLease = inputBlocker.Acquire($"WindowOpen:{entry.WindowType.Name}");

            if (!hosts.TryGetValue(entry.WindowType, out WindowHost host) || !host.IsAlive)
            {
                UIWindow prefab = await loader.LoadAsync(entry.WindowType, entry.Cancellation.Token);

                // 로드 중에 닫혔으면 늦게 온 프리팹은 쓰지 않는다.
                if (entry.State == WindowState.Closed) return;

                if (prefab == null)
                {
                    Debug.LogError($"[WindowManager] {entry.WindowType.Name} 프리팹이 없습니다. WindowRegistry를 확인하세요.");
                    Close(entry, WindowStatus.Failed);
                    return;
                }

                host = new WindowHost(root, prefab, settings, text);
                hosts[entry.WindowType] = host;
            }

            WindowOptions options = host.View.Options;

            // 로드 중에 받은 닫기 기준을, 구분을 처음부터 알았던 것처럼 적용한다(CloseBelow).
            if (entry.ClosesOnLoad(options.Band))
            {
                host.Hide(); // 새로 만든 창은 보이는 채로 생긴다. 다시 쓰는 창은 숨었거나, 지난번의 잔상이 남았으면 지금 지운다.
                Close(entry, WindowStatus.Dismissed);
                return;
            }

            // Exclusive: 먼저 요청된 창을 닫는다. 닫힌 창의 결과를 기다리던 쪽이 이 창을 닫았을 수도 있다.
            if (options.Stack == WindowStackMode.Exclusive)
            {
                CloseBelow(UISortBand.System, entry.Sequence);
                if (entry.State == WindowState.Closed)
                {
                    host.Hide();
                    return;
                }
            }

            entry.Host = host;
            entry.Options = options;
            PlaceByBand(entry);

            host.Place(regionOf(options.Region));
            host.Reveal(screenTime());
            Track(host);
            Reorder();
            host.View.NotifyOpening();

            IWindowPresenter presenter = binding.CreatePresenter(host.View, args, entry);
            if (entry.State == WindowState.Closed)
            {
                // 만들어지는 중에 자기 창을 닫은 경우.
                presenter?.Dispose();
                return;
            }

            entry.Presenter = presenter;
            entry.State = WindowState.Open;
            entry.OpenedAt = screenTime();
            if (entry.Options.Modal) UILayerFactory.ClearSelection();
            presenter?.Tick(); // 첫 프레임에 빈 값이 보이지 않게

            entry.ReleaseInput();
        }
        catch (Exception e)
        {
            // 이미 닫혔으면 취소로 인한 예외다.
            if (entry.State == WindowState.Closed && e is OperationCanceledException) return;

            Debug.LogException(e);
            Close(entry, WindowStatus.Failed);
        }
    }

    private void Close(Entry entry, WindowStatus status, object result = null)
    {
        if (entry.State == WindowState.Closed) return;
        entry.State = WindowState.Closed;
        bool wasTopModal = entry == topModal;

        windows.Remove(entry);
        entry.ReleaseInput();

        try
        {
            entry.Presenter?.Dispose();
            if (entry.Host != null && entry.Host.IsAlive) entry.Host.View.NotifyClosed();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }

        // 논리 상태는 여기서 끝났다. 그림만 잔상으로 사라진다(연출이 없거나 창 관리자가 끝나는 중이면 바로 숨긴다).
        if (entry.Host != null)
        {
            if (isDisposed) entry.Host.Hide();
            else
            {
                entry.Host.Conceal(screenTime());
                Track(entry.Host);
                if (wasTopModal && entry.Host.IsAnimating) dimFading = entry.Host;
            }
        }
        entry.Cancellation.Cancel();
        Reorder();

        // 결과 통지는 정리가 다 끝난 뒤 맨 마지막. 기다리던 쪽이 곧바로 같은 창을 다시 열 수 있다.
        entry.Complete(status, result);
    }

    private void CloseEvery(WindowStatus status)
    {
        Entry[] current = windows.ToArray();
        for (int i = current.Length - 1; i >= 0; i--) Close(current[i], status);
    }

    private void HandleOutsideClicked()
    {
        if (topModal == null || topModal.State != WindowState.Open || !topModal.Options.CloseOnOutside) return;

        // 보인 직후의 바깥 터치는 그 창을 연 탭에 이어진 둘째 탭이다. 딤이 먹기만 한다.
        if (screenTime() - topModal.OpenedAt < settings.Timings.DoubleTapIntervalSeconds) return;

        Close(topModal, WindowStatus.Dismissed);
    }

    // ── 정렬 ───────────────────────────────────────────────

    // 로드가 끝난 창을 자기 구분 자리로 옮긴다: 같거나 낮은 구분의 로드된 창들 바로 위, 높은 구분과 로드 중인 창의 밑.
    private void PlaceByBand(Entry entry)
    {
        windows.Remove(entry);

        int index = 0;
        while (index < windows.Count && windows[index].IsLoaded && windows[index].Options.Band <= entry.Options.Band) index++;

        windows.Insert(index, entry);
    }

    // 깊이는 같은 구분 안에서 센다. 스택이 구분 순이라 아래에서부터 세면 된다.
    private void Reorder()
    {
        depths.Clear();
        topModal = null;

        foreach (Entry entry in windows)
        {
            if (entry.Host == null || !entry.Host.IsAlive) continue;

            UISortBand band = entry.Options.Band;
            depths.TryGetValue(band, out int depth);
            depths[band] = depth + 1;

            entry.Host.SetOrder(UISort.WindowOrder(band, depth));

            if (entry.Options.Modal && (topModal == null || entry.Host.Order >= topModal.Host.Order)) topModal = entry;
        }

        if (topModal != null) dimFading = null; // 딤은 새 맨 위 모달로 옮겨 간다
        RefreshDim();

        hasModal.Value = topModal != null;
    }

    // ── 전환 연출 ───────────────────────────────────────────

    private void Track(WindowHost host)
    {
        if (host.IsAnimating && !animating.Contains(host)) animating.Add(host);
    }

    // 움직이는 창만 본다(할당 없음). 다 움직인 창은 목록에서 빠진다.
    private void AdvanceTransitions()
    {
        if (animating.Count == 0) return;

        float now = screenTime();
        for (int i = animating.Count - 1; i >= 0; i--)
        {
            if (!animating[i].Advance(now)) animating.RemoveAt(i);
        }
        RefreshDim();
    }

    // 딤: 입력은 논리상 맨 위 모달이 있을 때만 막고, 그림의 투명도는 딤을 가진 창(맨 위 모달, 없으면 사라지는 중인 그 잔상)의
    // 보이는 정도를 따른다(창의 그림과 같은 곡선). 잔상이 다 사라지면 딤도 숨는다.
    private void RefreshDim()
    {
        if (dimFading != null && (!dimFading.IsAlive || !dimFading.IsAnimating)) dimFading = null;

        WindowHost owner = topModal != null ? topModal.Host : dimFading;
        if (owner == null || !owner.IsAlive)
        {
            dim.Hide();
            return;
        }

        Color color = owner.View.DimColor;
        color.a *= owner.Visibility;
        dim.Show(UISort.DimOrder(owner.Order), color, blocksInput: topModal != null);
    }

    // ── 내부 타입 ───────────────────────────────────────────

    private enum WindowState
    {
        Opening,
        Open,
        Closed,
    }

    private sealed class Binding
    {
        public readonly Type ArgsType;
        public readonly Func<UIWindow, object, Entry, IWindowPresenter> CreatePresenter;

        public Binding(Type argsType, Func<UIWindow, object, Entry, IWindowPresenter> createPresenter)
        {
            ArgsType = argsType;
            CreatePresenter = createPresenter;
        }
    }

    // 열기 한 번. 같은 창을 다시 열면 새 Entry라서, 지난 Presenter가 뒤늦게 Close를 불러도 새 창은 안 닫힌다.
    private sealed class Entry : IWindowContext
    {
        private readonly WindowManager owner;

        public readonly Type WindowType;
        public readonly long Sequence; // 열기 요청 순번
        public readonly Action<WindowStatus, object> Complete;
        public readonly CancellationTokenSource Cancellation = new CancellationTokenSource();

        public WindowState State = WindowState.Opening;
        public float OpenedAt;        // 보인(Open) 화면 시각. 바깥 터치의 유예(더블탭 간격)가 센다
        public WindowHost Host;
        public WindowOptions Options; // Host가 생긴 뒤에만(IsLoaded) 의미가 있다.
        public IWindowPresenter Presenter;
        public IDisposable InputLease;

        // 로드 중에 받은 가장 높은 닫기 기준(CloseBelow). 없으면 null.
        private UISortBand? closeBelowOnLoad;

        public Entry(WindowManager owner, Type windowType, long sequence, Action<WindowStatus, object> complete)
        {
            this.owner = owner;
            WindowType = windowType;
            Sequence = sequence;
            Complete = complete;
        }

        // 구분(옵션)을 안다. 로드가 끝나 자기 구분 자리에 놓인 뒤다.
        public bool IsLoaded => Host != null;

        public void RememberCloseBelow(UISortBand band)
        {
            if (closeBelowOnLoad == null || band > closeBelowOnLoad.Value) closeBelowOnLoad = band;
        }

        public bool ClosesOnLoad(UISortBand band) => closeBelowOnLoad != null && band < closeBelowOnLoad.Value;

        public void Close() => CloseWith(null);
        public void CloseWith(object result) => owner.Close(this, WindowStatus.Closed, result);
        public void Dismiss() => owner.Close(this, WindowStatus.Dismissed);

        public void ReleaseInput()
        {
            InputLease?.Dispose();
            InputLease = null;
        }
    }

    private sealed class ResultContext<TResult> : IWindowContext<TResult>
    {
        private readonly Entry entry;

        public ResultContext(Entry entry)
        {
            this.entry = entry;
        }

        public void Close(TResult result) => entry.CloseWith(result);
    }
}
