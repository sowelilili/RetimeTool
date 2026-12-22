namespace RetimeTool.App;

/// <summary>
/// How large the interface is drawn. Everything in the panels is laid out in points, which are pixels
/// at 100% display scaling; at 150% a point is one and a half pixels. Plain arithmetic.
/// </summary>
public static class UiScale
{
    /// <summary>
    /// The display's scale, or less when the window would then have too few points for the layout:
    /// small letters are better than buttons that are out of reach.
    /// </summary>
    public static float For(float display, int width, int height)
    {
        float scale = float.IsFinite(display) ? Math.Clamp(display, 1, 4) : 1;
        while (scale > 1 && (Points(width, scale) < WindowGeometry.MinimumWidth || Points(height, scale) < WindowGeometry.MinimumHeight))
        {
            scale = Math.Max(1, scale - 0.25f);
        }

        return scale;
    }

    public static int Pixels(int points, float scale) => (int)MathF.Round(points * scale);

    public static float Points(int pixels, float scale) => pixels / scale;
}
