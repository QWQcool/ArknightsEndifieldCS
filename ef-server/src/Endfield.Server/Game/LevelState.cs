using Endfield.Server.Assets;

namespace Endfield.Server.Game;

public sealed class SceneObject
{
    public ulong NetId { get; init; }
    public int TemplateId { get; init; }
    public Vec3 Position { get; set; } = new(0, 0, 0);
    public Vec3 Rotation { get; set; } = new(0, 0, 0);
    public double Hp { get; set; } = 100.0;
    public int Level { get; set; } = 1;
    public ulong CharObjId { get; init; }
}

/// <summary>
/// Runtime state of spawned team objects in the player's currently loaded level.
/// </summary>
public sealed class LevelState
{
    private readonly Dictionary<ulong, SceneObject> _objectsByNetId = [];
    private readonly List<SceneObject> _objects = [];
    private readonly List<ulong> _teamNetIds = [];
    private readonly object _killedLock = new();
    private readonly HashSet<ulong> _killedEnemyIds = [];

    public IReadOnlyList<SceneObject> Objects => _objects;

    public void Reset()
    {
        _objectsByNetId.Clear();
        _objects.Clear();
        _teamNetIds.Clear();
        lock (_killedLock)
            _killedEnemyIds.Clear();
    }

    public void MarkEnemyKilled(ulong id)
    {
        lock (_killedLock)
            _killedEnemyIds.Add(id);
    }

    public bool IsEnemyKilled(ulong id)
    {
        lock (_killedLock)
            return _killedEnemyIds.Contains(id);
    }

    public void ClearKilledEnemies()
    {
        lock (_killedLock)
            _killedEnemyIds.Clear();
    }

    public void DespawnTeam()
    {
        foreach (var netId in _teamNetIds)
        {
            if (_objectsByNetId.Remove(netId, out var obj))
                _objects.Remove(obj);
        }
        _teamNetIds.Clear();
    }

    public SceneObject SpawnCharacter(ulong charObjId, int templateId, int level, double hp, Vec3 position, Vec3 rotation)
    {
        var obj = new SceneObject
        {
            NetId = charObjId,
            CharObjId = charObjId,
            TemplateId = templateId,
            Level = level,
            Hp = hp,
            Position = position,
            Rotation = rotation
        };

        _objectsByNetId[charObjId] = obj;
        _objects.Add(obj);
        _teamNetIds.Add(charObjId);
        return obj;
    }

    public static bool IsFinite(Vec3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    public bool TryMoveObject(ulong netId, Vec3 position, Vec3 rotation)
    {
        if (!IsFinite(position) || !IsFinite(rotation))
            return false;
        if (!_objectsByNetId.TryGetValue(netId, out var obj))
            return false;

        obj.Position = position;
        obj.Rotation = rotation;
        return true;
    }

    public bool TryGetPosition(ulong netId, out Vec3 position, out Vec3 rotation)
    {
        if (_objectsByNetId.TryGetValue(netId, out var obj))
        {
            position = obj.Position;
            rotation = obj.Rotation;
            return true;
        }

        position = new Vec3(0, 0, 0);
        rotation = new Vec3(0, 0, 0);
        return false;
    }
}
