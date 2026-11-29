using System;
using System.Collections.Generic;

// 서버 명령의 결과(docs/SERVER_DESIGN.md 3장, 8-6). 예외로 흐름을 끊지 않고 결과로 돌려준다. UI가 이유별로 안내한다.
public enum CommandStatus
{
    Success,      // 서버가 받았다. 값이 있다
    Rejected,     // 서버가 거절했다(이유 Reason). 상태는 서버 값으로 맞춰졌다
    NetworkError, // 마지막 시도가 연결 실패로 끝났다 ┐ 둘 다 "결과를 모른다": 요청이 처리됐을 수 있다.
    Timeout,      // 마지막 시도가 시간 초과로 끝났다 ┘ 같은 처리(다시 시도 = 같은 요청 ID, 포기 = 상태 조회)를 받고 문장만 다르다
    Busy,         // 다른 명령이 진행 중이라 보내지 않았다
}

public readonly struct CommandResult<T>
{
    public readonly CommandStatus Status;
    public readonly T Value;                    // Success일 때, 또는 값을 싣는 거절(세이브 올리기의 ProgressRejected: 되돌릴 세이브)
    public readonly ServerRejectReason Reason;  // Rejected일 때만

    private CommandResult(CommandStatus status, T value, ServerRejectReason reason)
    {
        Status = status;
        Value = value;
        Reason = reason;
    }

    public bool IsSuccess => Status == CommandStatus.Success;
    // 결과를 모른다(요청이 처리됐을 수 있다).
    public bool IsUnknown => Status == CommandStatus.NetworkError || Status == CommandStatus.Timeout;

    public static CommandResult<T> Success(T value) => new CommandResult<T>(CommandStatus.Success, value, ServerRejectReason.None);
    public static CommandResult<T> Rejected(ServerRejectReason reason) => new CommandResult<T>(CommandStatus.Rejected, default, reason);
    public static CommandResult<T> Rejected(ServerRejectReason reason, T value) => new CommandResult<T>(CommandStatus.Rejected, value, reason);
    public static CommandResult<T> Failed(CommandStatus status) => new CommandResult<T>(status, default, ServerRejectReason.None);

    public override string ToString() => Status == CommandStatus.Rejected ? $"Rejected({Reason})" : Status.ToString();
}

// 뽑기 하나의 결과(뽑은 순서).
public readonly struct GachaPull : IEquatable<GachaPull>
{
    public readonly int EquipmentId;
    public readonly bool IsNew; // 이 뽑기 전에는 없던 장비

    public GachaPull(int equipmentId, bool isNew)
    {
        EquipmentId = equipmentId;
        IsNew = isNew;
    }

    public bool Equals(GachaPull other) => EquipmentId == other.EquipmentId && IsNew == other.IsNew;
    public override bool Equals(object obj) => obj is GachaPull other && Equals(other);
    public override int GetHashCode() => (EquipmentId * 2) ^ (IsNew ? 1 : 0);
}

// 뽑기 명령의 값: 뽑은 장비들. 바뀐 보석·장비는 서버 소유 상태에 이미 들어가 있다.
public sealed class GachaReward
{
    public GachaReward(int productId, IReadOnlyList<GachaPull> pulls)
    {
        ProductId = productId;
        Pulls = pulls ?? Array.Empty<GachaPull>();
    }

    public int ProductId { get; }
    public IReadOnlyList<GachaPull> Pulls { get; }
}
