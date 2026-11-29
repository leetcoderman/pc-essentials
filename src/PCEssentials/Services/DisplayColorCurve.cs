namespace PCEssentials.Services;

/// The curve behind the brightness, contrast and gamma sliders on the NVIDIA Control Panel's "Adjust desktop
/// color settings" page, as the driver takes it: 1024 points per channel, each 0..1.
public static class DisplayColorCurve
{
    public const int Points = 1024;

    /// Brightness and contrast are the panel's percentages (50 = untouched), gamma its 0.30..2.80 (1 = untouched).
    /// The panel stores the two percentages as whole steps of 80..120, so 62% lands on 105 the way it does there.
    public static float[] Ramp(double brightnessPercent, double contrastPercent, double gamma)
    {
        var shift = (Step(brightnessPercent) - 100) / 100.0;
        var contrast = (Step(contrastPercent) - 100) / 100.0;
        var power = 1 / Math.Clamp(gamma, 0.3, 2.8);
        var ramp = new float[Points * 3];
        for (var i = 0; i < Points; i++)
        {
            var x = i / (double)(Points - 1) - 0.5;
            // Contrast stretches or squeezes around mid grey, brightness then shifts the whole line.
            var v = (contrast > 0 ? x / (1 - contrast) : x * (1 + contrast)) + shift + 0.5;
            var value = (float)Math.Pow(Math.Clamp(v, 0, 1), power);
            ramp[i * 3] = ramp[i * 3 + 1] = ramp[i * 3 + 2] = value;
        }
        return ramp;
    }

    private static double Step(double percent) => Math.Round(80 + Math.Clamp(percent, 0, 100) * 0.4);
}
