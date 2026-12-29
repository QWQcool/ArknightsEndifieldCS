using System.Numerics;
using System.Text;
using Endfield.Overlay.Bridge;
using Endfield.Overlay.Server;
using ImGuiNET;

namespace Endfield.Overlay.Esp;

public sealed class EspSettings
{
    public bool Enabled { get; set; }
    public bool ShowChest { get; set; } = true;
    public bool ShowMine { get; set; } = true;
    public bool ShowPlant { get; set; } = true;
    public bool ShowCollectible { get; set; } = true;
    public bool ShowTeleport { get; set; } = true;
    public bool ShowEnemy { get; set; } = true;
    public bool ShowPoi { get; set; }
    public float MaxDistance { get; set; } = 200f;
    public bool ShowName { get; set; } = true;
    public bool ShowDistance { get; set; } = true;
    public bool ShowSnaplines { get; set; }
    public string DetailMode { get; set; } = "marks"; // "marks" or "nodes"
    public int MaxVisibleMarkers { get; set; } = 80;
    public bool EnableDistanceLod { get; set; } = true;

    private int _cachedCategoryMask = -1;
    private string _cachedCategoriesQuery = "";

    private int ComputeCategoryMask() =>
        (ShowChest ? 1 << 0 : 0) |
        (ShowMine ? 1 << 1 : 0) |
        (ShowPlant ? 1 << 2 : 0) |
        (ShowCollectible ? 1 << 3 : 0) |
        (ShowTeleport ? 1 << 4 : 0) |
        (ShowEnemy ? 1 << 5 : 0) |
        (ShowPoi ? 1 << 6 : 0);

    public string BuildCategoriesQuery()
    {
        var mask = ComputeCategoryMask();
        if (mask == _cachedCategoryMask)
            return _cachedCategoriesQuery;

        _cachedCategoryMask = mask;
        if (mask == 0)
        {
            _cachedCategoriesQuery = "none";
            return _cachedCategoriesQuery;
        }

        var sb = new StringBuilder(64);
        if (ShowChest) AppendCategory(sb, "chest");
        if (ShowMine) AppendCategory(sb, "mine");
        if (ShowPlant) AppendCategory(sb, "plant");
        if (ShowCollectible) AppendCategory(sb, "collectible");
        if (ShowTeleport) AppendCategory(sb, "teleport");
        if (ShowEnemy) AppendCategory(sb, "enemy");
        if (ShowPoi) AppendCategory(sb, "poi");

        _cachedCategoriesQuery = sb.ToString();
        return _cachedCategoriesQuery;
    }

    private static void AppendCategory(StringBuilder sb, string category)
    {
        if (sb.Length > 0)
            sb.Append(',');
        sb.Append(category);
    }

    public bool IsCategoryEnabled(string? category) => category switch
    {
        "chest" => ShowChest,
        "mine" => ShowMine,
        "plant" => ShowPlant,
        "collectible" => ShowCollectible,
        "teleport" => ShowTeleport,
        "enemy" => ShowEnemy,
        "poi" => ShowPoi,
        _ => false
    };
}

public readonly record struct EspLodStyle(float DiamondRadius, bool ShowName, bool ShowDistance);

public readonly struct EspRenderCandidate
{
    public readonly int EntityIndex;
    public readonly Vector2 ScreenPos;
    public readonly float DistSq;
    public readonly bool HasDist;

    public EspRenderCandidate(int entityIndex, Vector2 screenPos, float distSq, bool hasDist)
    {
        EntityIndex = entityIndex;
        ScreenPos = screenPos;
        DistSq = distSq;
        HasDist = hasDist;
    }
}

public static class EspRenderer
{
    public const float LodNearDistance = 60f;
    public const float LodMidDistance = 140f;
    public const float DefaultDiamondRadius = 5.5f;
    public const float FarDiamondRadius = 4.0f;
    public const int MaxLabelCacheEntries = 2048;

    private static readonly uint OutlineColor = Rgba(0, 0, 0, 210);
    private static readonly uint TextOutlineColor = Rgba(0, 0, 0, 220);
    private static readonly uint WatermarkBgColor = Rgba(12, 14, 18, 175);
    private static readonly uint WatermarkBorderColor = Rgba(255, 213, 79, 170);
    private static readonly uint WatermarkTextColor = Rgba(255, 224, 130, 245);

    private readonly record struct LabelCacheKey(
        ulong EntityNumId,
        string EntityId,
        int IntMeters,
        bool ShowName,
        bool ShowDistance);

    private sealed class CandidateDistanceComparer : IComparer<EspRenderCandidate>
    {
        public static readonly CandidateDistanceComparer Instance = new();

        public int Compare(EspRenderCandidate a, EspRenderCandidate b)
        {
            if (a.HasDist != b.HasDist)
                return a.HasDist ? -1 : 1;
            return a.DistSq.CompareTo(b.DistSq);
        }
    }

    private static EspRenderCandidate[] _candidateBuffer = new EspRenderCandidate[256];
    private static readonly Dictionary<LabelCacheKey, string> LabelCache = new(256);
    private static object? _labelCacheSnapshot;

    public static int LastRenderedCount { get; private set; }
    public static int LastTotalCount { get; private set; }
    public static int LabelCacheCount => LabelCache.Count;

    public static void ResetFrameStats(int totalCount = 0)
    {
        LastRenderedCount = 0;
        LastTotalCount = totalCount;
    }

    public static uint Rgba(byte r, byte g, byte b, byte a = 255) =>
        ((uint)a << 24) | ((uint)b << 16) | ((uint)g << 8) | r;

    public static uint GetCategoryColor(string? category) => category switch
    {
        "chest" => Rgba(0xFF, 0xD5, 0x4F),       // 金色 #FFD54F
        "mine" => Rgba(0x4D, 0xD0, 0xE1),        // 青色 #4DD0E1
        "plant" => Rgba(0x81, 0xC7, 0x84),       // 嫩绿 #81C784
        "collectible" => Rgba(0xCE, 0x93, 0xD8), // 紫粉 #CE93D8
        "teleport" => Rgba(0x4F, 0xC3, 0xF7),    // 天蓝 #4FC3F7
        "enemy" => Rgba(0xFF, 0x6E, 0x6E),       // 珊瑚红 #FF6E6E
        "poi" => Rgba(0xCF, 0xD8, 0xDC),         // 浅白 #CFD8DC
        _ => Rgba(0xE0, 0xE0, 0xE0)
    };

    public static string GetCategoryLabel(string? category) => category switch
    {
        "chest" => "宝箱",
        "mine" => "矿区",
        "plant" => "采集",
        "collectible" => "收集",
        "teleport" => "传送",
        "enemy" => "怪物",
        "poi" => "POI",
        _ => category ?? ""
    };

    /// <summary>
    /// Pre-multiplies column-major Unity matrices into VP = P * V stored as Matrix4x4 (row-vector transpose).
    /// </summary>
    public static unsafe Matrix4x4 BuildViewProjectionMatrix(in BridgeSnapshot snap)
    {
        fixed (float* v = snap.ViewMatrix)
        fixed (float* p = snap.ProjMatrix)
        {
            var mV = new Matrix4x4(
                v[0], v[1], v[2], v[3],
                v[4], v[5], v[6], v[7],
                v[8], v[9], v[10], v[11],
                v[12], v[13], v[14], v[15]);
            var mP = new Matrix4x4(
                p[0], p[1], p[2], p[3],
                p[4], p[5], p[6], p[7],
                p[8], p[9], p[10], p[11],
                p[12], p[13], p[14], p[15]);
            // Since mV == V^T and mP == P^T in row-major Matrix4x4, mV * mP == (P * V)^T.
            return mV * mP;
        }
    }

    public static bool ProjectWorldToScreenVp(
        in Matrix4x4 vp,
        float worldX,
        float worldY,
        float worldZ,
        float overlayWidth,
        float overlayHeight,
        out Vector2 screenPos)
    {
        screenPos = default;
        if (overlayWidth <= 0f || overlayHeight <= 0f)
            return false;

        var cx = vp.M11 * worldX + vp.M21 * worldY + vp.M31 * worldZ + vp.M41;
        var cy = vp.M12 * worldX + vp.M22 * worldY + vp.M32 * worldZ + vp.M42;
        var cz = vp.M13 * worldX + vp.M23 * worldY + vp.M33 * worldZ + vp.M43;
        var cw = vp.M14 * worldX + vp.M24 * worldY + vp.M34 * worldZ + vp.M44;

        if (!float.IsFinite(cw) || cw <= 0.001f)
            return false;

        var invW = 1f / cw;
        var ndcX = cx * invW;
        var ndcY = cy * invW;
        var ndcZ = cz * invW;

        if (!float.IsFinite(ndcX) || !float.IsFinite(ndcY) || !float.IsFinite(ndcZ))
            return false;

        if (ndcZ < -1.0f || ndcZ > 1.0f || ndcX < -1.2f || ndcX > 1.2f || ndcY < -1.2f || ndcY > 1.2f)
            return false;

        var sx = (ndcX * 0.5f + 0.5f) * overlayWidth;
        var sy = (1.0f - (ndcY * 0.5f + 0.5f)) * overlayHeight;
        screenPos = new Vector2(sx, sy);
        return true;
    }

    public static unsafe bool ProjectWorldToScreen(
        in BridgeSnapshot snap,
        float worldX,
        float worldY,
        float worldZ,
        float overlayWidth,
        float overlayHeight,
        out Vector2 screenPos)
    {
        screenPos = default;
        if (overlayWidth <= 0f || overlayHeight <= 0f)
            return false;

        fixed (float* v = snap.ViewMatrix)
        fixed (float* p = snap.ProjMatrix)
        {
            // Unity worldToCameraMatrix (V) and projectionMatrix (P) are column-major (col * 4 + row).
            var vx = v[0] * worldX + v[4] * worldY + v[8] * worldZ + v[12];
            var vy = v[1] * worldX + v[5] * worldY + v[9] * worldZ + v[13];
            var vz = v[2] * worldX + v[6] * worldY + v[10] * worldZ + v[14];
            var vw = v[3] * worldX + v[7] * worldY + v[11] * worldZ + v[15];

            var cx = p[0] * vx + p[4] * vy + p[8] * vz + p[12] * vw;
            var cy = p[1] * vx + p[5] * vy + p[9] * vz + p[13] * vw;
            var cz = p[2] * vx + p[6] * vy + p[10] * vz + p[14] * vw;
            var cw = p[3] * vx + p[7] * vy + p[11] * vz + p[15] * vw;

            if (!float.IsFinite(cw) || cw <= 0.001f)
                return false;

            var ndcX = cx / cw;
            var ndcY = cy / cw;
            var ndcZ = cz / cw;

            if (!float.IsFinite(ndcX) || !float.IsFinite(ndcY) || !float.IsFinite(ndcZ))
                return false;

            if (ndcZ < -1.0f || ndcZ > 1.0f || ndcX < -1.2f || ndcX > 1.2f || ndcY < -1.2f || ndcY > 1.2f)
                return false;

            var sx = (ndcX * 0.5f + 0.5f) * overlayWidth;
            var sy = (1.0f - (ndcY * 0.5f + 0.5f)) * overlayHeight;
            screenPos = new Vector2(sx, sy);
            return true;
        }
    }

    public static EspLodStyle ResolveLodStyle(
        float? dist,
        bool showName,
        bool showDistance,
        bool enableDistanceLod)
    {
        if (!enableDistanceLod || !dist.HasValue)
            return new EspLodStyle(DefaultDiamondRadius, showName, showDistance);

        var d = dist.Value;
        if (d <= LodNearDistance)
            return new EspLodStyle(DefaultDiamondRadius, showName, showDistance);

        if (d <= LodMidDistance)
            return new EspLodStyle(DefaultDiamondRadius, false, showDistance);

        return new EspLodStyle(FarDiamondRadius, false, false);
    }

    public static int SelectVisibleCandidates(
        in Matrix4x4 vp,
        bool hasPlayerPos,
        float px,
        float py,
        float pz,
        List<EspEntityDto>? entities,
        EspSettings settings,
        float overlayWidth,
        float overlayHeight,
        ref EspRenderCandidate[] buffer,
        out int visibleCount)
    {
        buffer ??= new EspRenderCandidate[256];
        visibleCount = 0;
        if (entities is null || entities.Count == 0 || overlayWidth <= 0f || overlayHeight <= 0f)
            return 0;

        var maxDist = MathF.Max(0f, settings.MaxDistance);
        var maxDistSq = maxDist * maxDist;
        var count = 0;

        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            if (entity is null || string.IsNullOrEmpty(entity.Category))
                continue;
            if (!settings.IsCategoryEnabled(entity.Category))
                continue;
            if (!float.IsFinite(entity.X) || !float.IsFinite(entity.Y) || !float.IsFinite(entity.Z))
                continue;

            float distSq;
            bool hasDist;
            if (hasPlayerPos)
            {
                var dx = entity.X - px;
                var dy = entity.Y - py;
                var dz = entity.Z - pz;
                distSq = dx * dx + dy * dy + dz * dz;
                if (!float.IsFinite(distSq) || distSq > maxDistSq)
                    continue;
                hasDist = true;
            }
            else if (entity.Dist.HasValue && float.IsFinite(entity.Dist.Value))
            {
                var d = entity.Dist.Value;
                if (d < 0f || d > maxDist)
                    continue;
                distSq = d * d;
                hasDist = true;
            }
            else
            {
                distSq = float.MaxValue;
                hasDist = false;
            }

            if (!ProjectWorldToScreenVp(in vp, entity.X, entity.Y, entity.Z, overlayWidth, overlayHeight, out var pos))
                continue;

            if (count == buffer.Length)
                Array.Resize(ref buffer, Math.Max(256, buffer.Length * 2));

            buffer[count++] = new EspRenderCandidate(i, pos, distSq, hasDist);
        }

        visibleCount = count;
        var budget = Math.Clamp(settings.MaxVisibleMarkers, 1, 1000);
        if (count > budget)
        {
            Array.Sort(buffer, 0, count, CandidateDistanceComparer.Instance);
            return budget;
        }

        return count;
    }

    public static string GetCachedEntityLabel(
        object? snapshotToken,
        int entityIndex,
        EspEntityDto entity,
        float? dist,
        bool showName,
        bool showDistance)
    {
        if (!showName && !showDistance)
            return "";

        if (!ReferenceEquals(_labelCacheSnapshot, snapshotToken) || LabelCache.Count > MaxLabelCacheEntries)
        {
            LabelCache.Clear();
            _labelCacheSnapshot = snapshotToken;
        }

        var intMeters = dist.HasValue && float.IsFinite(dist.Value) ? Math.Max(0, (int)MathF.Round(dist.Value)) : -1;
        var safeId = entity.Id ?? "";
        var entityNumId = entity.EntityId ?? (safeId.Length == 0 ? ((ulong)(uint)entityIndex | (1UL << 63)) : 0UL);
        var key = new LabelCacheKey(entityNumId, safeId, intMeters, showName, showDistance);

        if (LabelCache.TryGetValue(key, out var cached))
            return cached;

        var label = BuildEntityLabel(entity, intMeters, showName, showDistance);
        if (LabelCache.Count >= MaxLabelCacheEntries)
            LabelCache.Clear();
        LabelCache[key] = label;
        return label;
    }

    public static void RenderWatermark(float x = 14f, float y = 14f)
    {
        var drawList = ImGui.GetBackgroundDrawList();
        const string text = "Endfield Trainer [Insert/F1]";
        var textSize = ImGui.CalcTextSize(text);
        var min = new Vector2(x, y);
        var max = new Vector2(x + textSize.X + 18f, y + textSize.Y + 10f);

        drawList.AddRectFilled(min, max, WatermarkBgColor, 5f);
        drawList.AddRect(min, max, WatermarkBorderColor, 5f, ImDrawFlags.None, 1f);
        drawList.AddRectFilled(new Vector2(min.X, min.Y + 3f), new Vector2(min.X + 3f, max.Y - 3f), WatermarkBorderColor, 1f);
        drawList.AddText(new Vector2(min.X + 10f, min.Y + 5f), WatermarkTextColor, text);
    }

    public static unsafe void RenderEsp(
        in BridgeSnapshot snap,
        bool hasSnap,
        EspEntitiesResponse? entities,
        EspSettings settings,
        float overlayWidth,
        float overlayHeight)
    {
        var list = entities?.Entities;
        var totalCount = list?.Count ?? 0;
        if (!settings.Enabled || !hasSnap || !snap.HasFlag(BridgeFlags.CameraValid) || entities is null || list is null || totalCount == 0 || overlayWidth <= 0f || overlayHeight <= 0f)
        {
            LastRenderedCount = 0;
            LastTotalCount = totalCount;
            return;
        }

        var drawList = ImGui.GetBackgroundDrawList();
        var screenCenter = new Vector2(overlayWidth * 0.5f, overlayHeight * 0.5f);
        var hasPlayerPos = snap.HasFlag(BridgeFlags.PlayerValid);
        var px = 0f;
        var py = 0f;
        var pz = 0f;
        if (hasPlayerPos)
        {
            fixed (float* pp = snap.PlayerPos)
            {
                px = pp[0];
                py = pp[1];
                pz = pp[2];
            }
            if (!float.IsFinite(px) || !float.IsFinite(py) || !float.IsFinite(pz))
                hasPlayerPos = false;
        }

        var vp = BuildViewProjectionMatrix(in snap);
        var renderCount = SelectVisibleCandidates(
            in vp,
            hasPlayerPos,
            px,
            py,
            pz,
            list,
            settings,
            overlayWidth,
            overlayHeight,
            ref _candidateBuffer,
            out _);

        LastTotalCount = totalCount;
        LastRenderedCount = renderCount;

        for (var i = 0; i < renderCount; i++)
        {
            ref readonly var cand = ref _candidateBuffer[i];
            var entity = list[cand.EntityIndex];
            if (entity is null)
                continue;
            var pos = cand.ScreenPos;
            float? dist = cand.HasDist ? MathF.Sqrt(cand.DistSq) : null;

            var color = GetCategoryColor(entity.Category);

            if (settings.ShowSnaplines)
            {
                var lineColor = (color & 0x00FFFFFFu) | 0x80000000u;
                drawList.AddLine(screenCenter, pos, lineColor, 1f);
            }

            var lod = ResolveLodStyle(dist, settings.ShowName, settings.ShowDistance, settings.EnableDistanceLod);
            var radius = lod.DiamondRadius;
            var top = new Vector2(pos.X, pos.Y - radius);
            var right = new Vector2(pos.X + radius, pos.Y);
            var bottom = new Vector2(pos.X, pos.Y + radius);
            var left = new Vector2(pos.X - radius, pos.Y);

            drawList.AddQuadFilled(top, right, bottom, left, color);
            drawList.AddQuad(top, right, bottom, left, OutlineColor, radius <= FarDiamondRadius ? 1.0f : 1.5f);

            if (!lod.ShowName && !lod.ShowDistance)
                continue;

            var label = GetCachedEntityLabel(entities, cand.EntityIndex, entity, dist, lod.ShowName, lod.ShowDistance);
            if (label.Length == 0)
                continue;

            var textSize = ImGui.CalcTextSize(label);
            var textPos = new Vector2(pos.X - textSize.X * 0.5f, pos.Y - radius - textSize.Y - 3f);

            // Crisp 2-call drop-shadow (60% fewer ImGui text vertices than 5-call outline)
            drawList.AddText(new Vector2(textPos.X + 1f, textPos.Y + 1f), TextOutlineColor, label);
            drawList.AddText(textPos, color, label);
        }
    }

    private static string BuildEntityLabel(EspEntityDto entity, int intMeters, bool showName, bool showDistance)
    {
        var baseName = string.IsNullOrWhiteSpace(entity.Name)
            ? GetCategoryLabel(entity.Category)
            : entity.Name;

        if (showName && showDistance && intMeters >= 0)
            return $"{baseName} [{intMeters}m]";
        if (showName)
            return baseName;
        if (showDistance && intMeters >= 0)
            return $"{intMeters}m";
        return "";
    }
}
