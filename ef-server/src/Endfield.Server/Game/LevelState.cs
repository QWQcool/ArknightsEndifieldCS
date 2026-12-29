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
    private readonly object _syncLock = new();
    private readonly Dictionary<ulong, SceneObject> _objectsByNetId = [];
    private readonly List<SceneObject> _objects = [];
    private readonly List<ulong> _teamNetIds = [];
    private readonly HashSet<ulong> _killedEnemyIds = [];

    /// <summary>
    /// Returns a thread-safe snapshot of spawned scene objects so concurrent readers
    /// (such as TrainerEndpoints / Overlay polling) never race with TCP scene mutations.
    /// </summary>
    public IReadOnlyList<SceneObject> Objects => GetObjectsSnapshot();

    public IReadOnlyList<SceneObject> GetObjectsSnapshot()
    {
        lock (_syncLock)
        {
            if (_objects.Count == 0)
                return [];

            var snapshot = new SceneObject[_objects.Count];
            for (var i = 0; i < _objects.Count; i++)
            {
                var src = _objects[i];
                snapshot[i] = new SceneObject
                {
                    NetId = src.NetId,
                    TemplateId = src.TemplateId,
                    Position = src.Position,
                    Rotation = src.Rotation,
                    Hp = src.Hp,
                    Level = src.Level,
                    CharObjId = src.CharObjId
                };
            }
            return snapshot;
        }
    }

    public HashSet<ulong> GetKilledEnemiesSnapshot()
    {
        lock (_syncLock)
            return new HashSet<ulong>(_killedEnemyIds);
    }

    public void Reset()
    {
        lock (_syncLock)
        {
            _objectsByNetId.Clear();
            _objects.Clear();
            _teamNetIds.Clear();
            _killedEnemyIds.Clear();
        }
    }

    public void MarkEnemyKilled(ulong id)
    {
        lock (_syncLock)
            _killedEnemyIds.Add(id);
    }

    public bool IsEnemyKilled(ulong id)
    {
        lock (_syncLock)
            return _killedEnemyIds.Contains(id);
    }

    public void ClearKilledEnemies()
    {
        lock (_syncLock)
            _killedEnemyIds.Clear();
    }

    public void DespawnTeam()
    {
        lock (_syncLock)
        {
            foreach (var netId in _teamNetIds)
            {
                if (_objectsByNetId.Remove(netId, out var obj))
                    _objects.Remove(obj);
            }
            _teamNetIds.Clear();
        }
    }

    public SceneObject SpawnCharacter(ulong charObjId, int templateId, int level, double hp, Vec3 position, Vec3 rotation)
    {
        var safeHp = double.IsFinite(hp) ? hp : 100.0;
        var safePos = IsFinite(position) ? position : new Vec3(0, 0, 0);
        var safeRot = IsFinite(rotation) ? rotation : new Vec3(0, 0, 0);

        var obj = new SceneObject
        {
            NetId = charObjId,
            CharObjId = charObjId,
            TemplateId = templateId,
            Level = level,
            Hp = safeHp,
            Position = safePos,
            Rotation = safeRot
        };

        lock (_syncLock)
        {
            if (_objectsByNetId.TryGetValue(charObjId, out var previous))
                _objects.Remove(previous);
            _objectsByNetId[charObjId] = obj;
            _objects.Add(obj);
            if (!_teamNetIds.Contains(charObjId))
                _teamNetIds.Add(charObjId);
        }

        return obj;
    }

    public bool TryUpdateHp(ulong charObjId, double hp)
    {
        if (!double.IsFinite(hp))
            return false;

        lock (_syncLock)
        {
            if (_objectsByNetId.TryGetValue(charObjId, out var byNet))
            {
                byNet.Hp = hp;
                return true;
            }

            foreach (var obj in _objects)
            {
                if (obj.CharObjId == charObjId || obj.NetId == charObjId)
                {
                    obj.Hp = hp;
                    return true;
                }
            }

            return false;
        }
    }

    public static bool IsFinite(Vec3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    public bool TryMoveObject(ulong netId, Vec3 position, Vec3 rotation)
    {
        if (!IsFinite(position) || !IsFinite(rotation))
            return false;

        lock (_syncLock)
        {
            if (!_objectsByNetId.TryGetValue(netId, out var obj))
                return false;

            obj.Position = position;
            obj.Rotation = rotation;
            return true;
        }
    }

    public bool TryGetPosition(ulong netId, out Vec3 position, out Vec3 rotation)
    {
        lock (_syncLock)
        {
            if (_objectsByNetId.TryGetValue(netId, out var obj))
            {
                position = obj.Position;
                rotation = obj.Rotation;
                return true;
            }
        }

        position = new Vec3(0, 0, 0);
        rotation = new Vec3(0, 0, 0);
        return false;
    }
}
