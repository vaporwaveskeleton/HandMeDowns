using Lumina.Excel.Sheets;

namespace HandMeDowns.Data;

public static class MapCoords
{
    /// <summary>Converts world X/Z to the coordinates shown on the in-game map.</summary>
    public static (float X, float Y) WorldToMap(float worldX, float worldZ, Map map)
    {
        var scale = map.SizeFactor / 100f;
        return (Convert(worldX, map.OffsetX, scale), Convert(worldZ, map.OffsetY, scale));
    }

    /// <summary>Converts a map texture pixel (MapMarker X/Y) to in-game map coordinates.</summary>
    public static (float X, float Y) PixelToMap(short px, short py, Map map)
    {
        var scale = map.SizeFactor / 100f;
        if (scale <= 0)
            return (0, 0);
        return ((41f / scale * (px / 2048f)) + 1f, (41f / scale * (py / 2048f)) + 1f);
    }

    /// <summary>Converts a map texture pixel to world X/Z.</summary>
    public static (float X, float Z) PixelToWorld(short px, short py, Map map)
    {
        var scale = map.SizeFactor / 100f;
        if (scale <= 0)
            return (0, 0);
        return (((px - 1024f) / scale) - map.OffsetX, ((py - 1024f) / scale) - map.OffsetY);
    }

    /// <summary>Converts coordinates shown on the in-game map to world X/Z.</summary>
    public static (float X, float Z) MapToWorld(float mapX, float mapY, Map map)
    {
        var scale = map.SizeFactor / 100f;
        if (scale <= 0)
            return (0, 0);
        return (Unconvert(mapX, map.OffsetX, scale), Unconvert(mapY, map.OffsetY, scale));
    }

    private static float Unconvert(float value, short offset, float scale) =>
        ((((value - 1f) * scale / 41f * 2048f) - 1024f) / scale) - offset;

    private static float Convert(float value, short offset, float scale)
    {
        if (scale <= 0)
            return 0;
        return (41f / scale * (((value + offset) * scale + 1024f) / 2048f)) + 1f;
    }
}
