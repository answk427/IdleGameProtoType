using System;
using System.Collections.Generic;

// 서버 소유 상태(보석, 가진 장비, 무료 보석)의 클라이언트 쪽 사본(docs/SERVER_DESIGN.md 8-4). 반응형이고 바깥에는 읽기만 공개한다.
//
// - 바꾸는 길은 서버 응답 하나다(1장 규칙 1). 적용 함수는 internal이라 같은 어셈블리의 ServerCommandService(응답)와
//   Game(시작할 때의 캐시)만 부른다. 화면 쪽 어셈블리와 개발자 도구에서는 부르지 않는다(구조 테스트가 본다, 8-10).
//   진행도(GameSession)와 같은 모양이다: 공개 = 읽기 전용 상태, 쓰기 = internal.
// - 적용은 GameSession.Apply와 같은 규칙이다: 객체를 새로 만들지 않고 값만 덮어쓰고, 받은 것을 복사해 쥔다(D49).
//   사본을 먼저 다 바꾸고 상태를 알린다(리비전이 마지막: 캐시를 쓰는 쪽이 리비전을 구독해 다 바뀐 사본을 읽는다).
// - 순서 규칙: 이번 실행에서 이미 받은 리비전보다 작은 응답은 버린다(늦게 온 옛 응답이 새 상태를 되돌리지 않게).
//   캐시의 리비전과는 비교하지 않는다. 서버가 기준이라 서버 리비전이 내려가도(가짜 서버 DB를 지움) 이번 실행의 첫 응답이 캐시를 이긴다.
// - 보유 효과(EquipmentBonus)는 가진 장비와 장비 표에서 계산하는 파생 상태다. 표에 없는 장비(클라이언트 데이터가 옛것)는 효과가 없다(8-3).
public sealed class ServerOwnedState
{
    private readonly EquipmentDatabase equipmentTable;

    private readonly ReactiveProperty<bool> hasData = new ReactiveProperty<bool>(false);
    private readonly ReactiveProperty<long> revision = new ReactiveProperty<long>(0);
    private readonly ReactiveProperty<long> gems = new ReactiveProperty<long>(0);
    private readonly ReactiveProperty<IReadOnlyList<OwnedEquipment>> equipment =
        new ReactiveProperty<IReadOnlyList<OwnedEquipment>>(Array.Empty<OwnedEquipment>());
    private readonly ReactiveProperty<FreeGemState> freeGem = new ReactiveProperty<FreeGemState>();
    private readonly DerivedProperty<EquipmentBonus> equipmentBonus;
    private readonly Subject<long> changed = new Subject<long>();

    private ServerStateData data; // 지금 상태의 사본(받은 것을 복사해 쥔다). 받기 전에는 null
    private bool receivedThisRun;
    private long highestRevisionThisRun;

    // 빈 상태(받기 전)를 만든다. 앱은 조립 지점이 게임보다 먼저 만들어 명령 서비스가 계정 받기(LoadAccount)의 응답으로 채우고
    // 게임에 넘긴다(docs/SERVER_DESIGN.md 8-20). 씬 없는 실행과 시험은 Game.TryCreate가 상태 데이터로 만든다.
    // 빈 상태를 만드는 것은 서버 소유 값을 바꾸지 않으므로 공개다(바꾸는 길은 여전히 응답 하나). 장비 표가 없으면 보유 효과는 0이다.
    public ServerOwnedState(EquipmentDatabase equipmentTable)
    {
        this.equipmentTable = equipmentTable;
        equipmentBonus = new DerivedProperty<EquipmentBonus>(ComputeBonus, equipment);
    }

    // 캐시나 서버 응답을 한 번이라도 받았다. 아니면 보석 수를 "-"로 보인다(8-9).
    public IReadOnlyReactiveProperty<bool> HasData => hasData;
    public IReadOnlyReactiveProperty<long> Revision => revision;
    // 적용으로 내용이 바뀌었다(값 = 리비전). 모든 상태를 다 알린 뒤에 한 번 낸다. 앱이 구독해 캐시를 쓴다(8-7).
    // 리비전만 보지 않는 이유: 가짜 서버 DB를 지우면 같은 리비전의 다른 내용(새 계정)이 올 수 있다.
    public Observable<long> Changed => changed;
    public IReadOnlyReactiveProperty<long> Gems => gems;
    // 가진 장비(개수 1 이상), 서버가 준 순서. 바뀌면 목록을 통째로 교체한다(UI_DESIGN 5-3 "모음 데이터").
    public IReadOnlyReactiveProperty<IReadOnlyList<OwnedEquipment>> Equipment => equipment;
    // 다음 무료 보석(양, 받을 수 있는 서버 시각).
    public IReadOnlyReactiveProperty<FreeGemState> FreeGem => freeGem;
    // 능력치별 보유 효과의 합(Σ 장비 하나의 효과 × 개수). 전투 능력치(PlayerStats.CombatStats)의 원천이다.
    public IReadOnlyReactiveProperty<EquipmentBonus> EquipmentBonus => equipmentBonus;

    // 그 장비의 개수(없으면 0).
    public long CountOf(int equipmentId)
    {
        IReadOnlyList<OwnedEquipment> owned = equipment.Value;
        for (int i = 0; i < owned.Count; i++)
        {
            if (owned[i].Id == equipmentId) return owned[i].Count;
        }
        return 0;
    }

    // 지금 상태의 사본(캐시 저장용). 데이터가 없으면 null.
    public ServerStateData CreateSnapshot() => data?.Clone();

    // ── 게임 층 안에서만(서버 응답, 시작할 때의 캐시) ──

    // 시작할 때 캐시(지난 실행에서 받은 마지막 상태)로 채운다. 이번 실행의 리비전 기록은 건드리지 않는다:
    // 캐시보다 리비전이 작아도 이번 실행의 첫 응답이 이긴다. null이면 데이터 없음 그대로. 값이 잘못됐으면 쓰지 않는다(캐시라서 잃는 것이 없다).
    internal void ApplyCache(ServerStateData cache)
    {
        if (cache == null) return;
        if (receivedThisRun)
        {
            GameLog.Error("[ServerOwnedState] 서버 응답을 받은 뒤에는 캐시를 적용하지 않습니다.");
            return;
        }

        string error = ServerStateFormat.FindValueError(cache);
        if (error != null)
        {
            GameLog.Warning($"[ServerOwnedState] 서버 상태 캐시가 잘못돼 쓰지 않습니다: {error}");
            return;
        }
        Set(cache.Clone());
    }

    // 서버 응답의 상태를 적용한다. 이번 실행에서 받은 리비전보다 작으면 버린다(false). 값이 잘못됐어도 버린다(에러).
    internal bool ApplyResponse(ServerStateData state)
    {
        if (state == null) return false;
        string error = ServerStateFormat.FindValueError(state);
        if (error != null)
        {
            GameLog.Error($"[ServerOwnedState] 서버 응답의 상태가 잘못돼 적용하지 않습니다: {error}");
            return false;
        }
        if (receivedThisRun && state.revision < highestRevisionThisRun) return false;

        receivedThisRun = true;
        highestRevisionThisRun = state.revision;
        Set(state.Clone());
        return true;
    }

    // 에디터의 튜닝 덮어쓰기로 장비 표가 바뀌면 보유 효과를 다시 계산한다.
    internal void RecomputeFromData() => equipmentBonus.Recompute();

    // 사본을 먼저 바꾸고 상태를 알린다. 리비전이 마지막이고, 내용이 바뀌었으면 그 뒤에 Changed를 한 번 낸다.
    private void Set(ServerStateData next)
    {
        bool contentChanged = data == null || !SameContent(data, next);
        data = next;

        var owned = new OwnedEquipment[next.equipment.Length];
        for (int i = 0; i < owned.Length; i++) owned[i] = new OwnedEquipment(next.equipment[i].id, next.equipment[i].count);

        hasData.Value = true;
        gems.Value = next.gems;
        if (!SameEquipment(equipment.Value, owned)) equipment.Value = Array.AsReadOnly(owned);
        freeGem.Value = new FreeGemState(next.freeGemAmount, next.freeGemReadyAt);
        revision.Value = next.revision;
        if (contentChanged) changed.OnNext(next.revision);
    }

    private static bool SameContent(ServerStateData a, ServerStateData b)
    {
        if (a.revision != b.revision || a.gems != b.gems || a.freeGemAmount != b.freeGemAmount || a.freeGemReadyAt != b.freeGemReadyAt) return false;
        if (a.equipment.Length != b.equipment.Length) return false;
        for (int i = 0; i < a.equipment.Length; i++)
        {
            if (a.equipment[i].id != b.equipment[i].id || a.equipment[i].count != b.equipment[i].count) return false;
        }
        return true;
    }

    private static bool SameEquipment(IReadOnlyList<OwnedEquipment> current, OwnedEquipment[] next)
    {
        if (current.Count != next.Length) return false;
        for (int i = 0; i < next.Length; i++)
        {
            if (!current[i].Equals(next[i])) return false;
        }
        return true;
    }

    // 사본에서 계산한다(GameSession과 같은 규칙: 교체 도중의 조합이 보이지 않는다). 더하는 순서는 서버가 준 순서다.
    private EquipmentBonus ComputeBonus()
    {
        if (data == null || equipmentTable == null) return global::EquipmentBonus.None;

        double maxHp = 0d;
        double attack = 0d;
        foreach (OwnedEquipmentData owned in data.equipment)
        {
            EquipmentData row = equipmentTable.GetById(owned.id);
            if (row == null) continue; // 클라이언트 표에 없는 장비: 효과 없음

            double amount = (double)row.StatValue * owned.count;
            switch (row.StatType)
            {
                case EquipmentStat.MaxHp: maxHp += amount; break;
                case EquipmentStat.Attack: attack += amount; break;
            }
        }
        return new EquipmentBonus(GameNumber.FromDouble(maxHp), GameNumber.FromDouble(attack));
    }
}

// 가진 장비 하나(장비 표의 id, 개수).
public readonly struct OwnedEquipment : IEquatable<OwnedEquipment>
{
    public readonly int Id;
    public readonly long Count;

    public OwnedEquipment(int id, long count)
    {
        Id = id;
        Count = count;
    }

    public bool Equals(OwnedEquipment other) => Id == other.Id && Count == other.Count;
    public override bool Equals(object obj) => obj is OwnedEquipment other && Equals(other);
    public override int GetHashCode() => (Id * 397) ^ Count.GetHashCode();
    public override string ToString() => $"장비 {Id} x{Count}";
}

// 다음 무료 보석: 양과 받을 수 있는 서버 시각(UTC, Unix 밀리초).
public readonly struct FreeGemState : IEquatable<FreeGemState>
{
    public readonly long Amount;
    public readonly long ReadyAtMilliseconds;

    public FreeGemState(long amount, long readyAtMilliseconds)
    {
        Amount = amount;
        ReadyAtMilliseconds = readyAtMilliseconds;
    }

    public bool Equals(FreeGemState other) => Amount == other.Amount && ReadyAtMilliseconds == other.ReadyAtMilliseconds;
    public override bool Equals(object obj) => obj is FreeGemState other && Equals(other);
    public override int GetHashCode() => Amount.GetHashCode() ^ (ReadyAtMilliseconds.GetHashCode() * 31);
}

// 보유 효과의 합(장비 표의 statType별). 전투 능력치에 더한다: 최대 HP = 레벨 기본 + 업그레이드 + 이것(8-7).
// 0이면(+0.0) 더해도 능력치가 비트 단위로 같다.
public readonly struct EquipmentBonus : IEquatable<EquipmentBonus>
{
    public static readonly EquipmentBonus None = new EquipmentBonus(GameNumber.Zero, GameNumber.Zero);

    public readonly GameNumber MaxHp;
    public readonly GameNumber Attack;

    public EquipmentBonus(GameNumber maxHp, GameNumber attack)
    {
        MaxHp = maxHp;
        Attack = attack;
    }

    public bool Equals(EquipmentBonus other) => MaxHp.Equals(other.MaxHp) && Attack.Equals(other.Attack);
    public override bool Equals(object obj) => obj is EquipmentBonus other && Equals(other);
    public override int GetHashCode() => MaxHp.GetHashCode() ^ (Attack.GetHashCode() * 31);
    public override string ToString() => $"HP +{MaxHp} 공격력 +{Attack}";
}
