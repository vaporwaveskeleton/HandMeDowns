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

    private static float Convert(float value, short offset, float scale)
    {
        if (scale <= 0)
            return 0;
        return (41f / scale * (((value + offset) * scale + 1024f) / 2048f)) + 1f;
    }
}
