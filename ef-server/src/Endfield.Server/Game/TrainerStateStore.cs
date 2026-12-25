using System.Collections.Concurrent;

namespace Endfield.Server.Game;

public sealed class PlayerTrainerState
{
    public bool GodMode { get; set; }
    public bool OneHitKill { get; set; }
    public double DamageMultiplier { get; set; } = 1.0;
    public bool InfiniteUltimateSp { get; set; }
    public bool InfiniteStamina { get; set; }
    public bool CritRate100 { get; set; }
    public bool AutoLootDrops { get; set; }
    public int DropMultiplier { get; set; } = 1;
    public bool NoItemConsume { get; set; }

    public PlayerTrainerState Clone() => (PlayerTrainerState)MemberwiseClone();

    public void Clamp()
    {
        if (double.IsNaN(DamageMultiplier) || double.IsInfinity(DamageMultiplier) || DamageMultiplier <= 0.0)
            DamageMultiplier = 1.0;
        DamageMultiplier = Math.Clamp(DamageMultiplier, 0.1, 1000.0);
        DropMultiplier = Math.Clamp(DropMultiplier, 1, 50);
    }
}

public sealed class TrainerStateStore
{
    private readonly ConcurrentDictionary<string, PlayerTrainerState> _states = new(StringComparer.Ordinal);

    public PlayerTrainerState GetOrDefault(string uid)
    {
        if (!_states.TryGetValue(uid, out var st))
            return new PlayerTrainerState();
        lock (st)
            return st.Clone();
    }

    public PlayerTrainerState GetOrCreate(string uid) =>
        _states.GetOrAdd(uid, _ => new PlayerTrainerState());

    public PlayerTrainerState Update(string uid, Action<PlayerTrainerState> mutate)
    {
        var st = _states.GetOrAdd(uid, _ => new PlayerTrainerState());
        lock (st)
        {
            mutate(st);
            st.Clamp();
            return st.Clone();
        }
    }

    public void Reset(string uid) => _states.TryRemove(uid, out _);
}
