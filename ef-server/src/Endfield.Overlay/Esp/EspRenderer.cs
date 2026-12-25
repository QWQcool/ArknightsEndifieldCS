using System.Numerics;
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

    public string BuildCategoriesQuery()
    {
        var list = new List<string>(7);
        if (ShowChest) list.Add("chest");
        if (ShowMine) list.Add("mine");
        if (ShowPlant) list.Add("plant");
        if (ShowCollectible) list.Add("collectible");
        if (ShowTeleport) list.Add("teleport");
        if (ShowEnemy) list.Add("enemy");
        if (ShowPoi) list.Add("poi");
        return list.Count == 0 ? "none" : string.Join(',', list);
    }

    public bool IsCategoryEnabled(string category) => category switch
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

public static class EspRenderer
{
    private static readonly uint OutlineColor = Rgba(0, 0, 0, 210);
    private static readonly uint TextOutlineColor = Rgba(0, 0, 0, 220);
    private static readonly uint WatermarkBgColor = Rgba(12, 14, 18, 175);
    private static readonly uint WatermarkBorderColor = Rgba(255, 213, 79, 170);
    private static readonly uint WatermarkTextColor = Rgba(255, 224, 130, 245);

    public static uint Rgba(byte r, byte g, byte b, byte a = 255) =>
        ((uint)a << 24) | ((uint)b << 16) | ((uint)g << 8) | r;

    public static uint GetCategoryColor(string category) => category switch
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

    public static string GetCategoryLabel(string category) => category switch
    {
        "chest" => "宝箱",
        "mine" => "矿区",
        "plant" => "采集",
        "collectible" => "收集",
        "teleport" => "传送",
        "enemy" => "怪物",
        "poi" => "POI",
        _ => category
    };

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
        if (!settings.Enabled || !hasSnap || !snap.HasFlag(BridgeFlags.CameraValid) || entities is null || entities.Entities.Count == 0)
            return;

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
        }

        foreach (var entity in entities.Entities)
        {
            if (!settings.IsCategoryEnabled(entity.Category))
                continue;

            float? dist = null;
            if (hasPlayerPos)
            {
                var dx = entity.X - px;
                var dy = entity.Y - py;
                var dz = entity.Z - pz;
                dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            else if (entity.Dist.HasValue)
            {
                dist = entity.Dist.Value;
            }

            if (dist.HasValue && dist.Value > settings.MaxDistance)
                continue;

            if (!ProjectWorldToScreen(in snap, entity.X, entity.Y, entity.Z, overlayWidth, overlayHeight, out var pos))
                continue;

            var color = GetCategoryColor(entity.Category);

            if (settings.ShowSnaplines)
            {
                var lineColor = (color & 0x00FFFFFFu) | 0x80000000u;
                drawList.AddLine(screenCenter, pos, lineColor, 1f);
            }

            // Crisp diamond marker + dark outline
            const float radius = 5.5f;
            var top = new Vector2(pos.X, pos.Y - radius);
            var right = new Vector2(pos.X + radius, pos.Y);
            var bottom = new Vector2(pos.X, pos.Y + radius);
            var left = new Vector2(pos.X - radius, pos.Y);

            drawList.AddQuadFilled(top, right, bottom, left, color);
            drawList.AddQuad(top, right, bottom, left, OutlineColor, 1.5f);

            if (!settings.ShowName && !settings.ShowDistance)
                continue;

            var label = BuildEntityLabel(entity, dist, settings.ShowName, settings.ShowDistance);
            if (label.Length == 0)
                continue;

            var textSize = ImGui.CalcTextSize(label);
            var textPos = new Vector2(pos.X - textSize.X * 0.5f, pos.Y - radius - textSize.Y - 3f);

            // Subtle dark outline behind text for bright terrain readability
            drawList.AddText(new Vector2(textPos.X - 1f, textPos.Y), TextOutlineColor, label);
            drawList.AddText(new Vector2(textPos.X + 1f, textPos.Y), TextOutlineColor, label);
            drawList.AddText(new Vector2(textPos.X, textPos.Y - 1f), TextOutlineColor, label);
            drawList.AddText(new Vector2(textPos.X, textPos.Y + 1f), TextOutlineColor, label);
            drawList.AddText(textPos, color, label);
        }
    }

    private static string BuildEntityLabel(EspEntityDto entity, float? dist, bool showName, bool showDistance)
    {
        var baseName = string.IsNullOrWhiteSpace(entity.Name)
            ? GetCategoryLabel(entity.Category)
            : entity.Name;

        if (showName && showDistance && dist.HasValue)
            return $"{baseName} [{dist.Value:0}m]";
        if (showName)
            return baseName;
        if (showDistance && dist.HasValue)
            return $"{dist.Value:0}m";
        return "";
    }
}
