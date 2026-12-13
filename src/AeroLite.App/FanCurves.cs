using AeroLite.Core;

namespace AeroLite.App;

/// <summary>
/// The fan curve of each firmware profile as Control Center draws it, copied from screenshots of it.
/// They are not read from the firmware and are only used for the chart on the
/// Overview tab.
/// </summary>
public sealed record FanCurve(FanProfile Profile, string Name, IReadOnlyList<(int Temperature, int Percent)> Points)
{
    public static IReadOnlyList<FanCurve> All { get; } =
    [
        new(FanProfile.Quiet, "Quiet", [(50, 25), (55, 25), (60, 28), (65, 31), (70, 36), (75, 41)]),
        new(
            FanProfile.Normal,
            "Normal",
            [(47, 25), (50, 27), (55, 29), (59, 31), (63, 33), (67, 35), (71, 37), (75, 40), (80, 44), (85, 48), (88, 56)]),
        new(
            FanProfile.Gaming,
            "Gaming",
            [
                (47, 25), (50, 29), (53, 33), (56, 37), (59, 41), (62, 45), (65, 50), (68, 55), (71, 60), (74, 65),
                (77, 70), (80, 75), (83, 80), (89, 85),
            ]),
    ];

    public static FanCurve? For(FanProfile? profile) => All.FirstOrDefault(curve => curve.Profile == profile);

    /// <summary>Fan speed the curve gives at a temperature; flat before its first and after its last point.</summary>
    public double PercentAt(double temperature)
    {
        if (temperature <= Points[0].Temperature)
            return Points[0].Percent;

        for (int i = 1; i < Points.Count; i++)
        {
            (int lowTemperature, int lowPercent) = Points[i - 1];
            (int highTemperature, int highPercent) = Points[i];
            if (temperature <= highTemperature)
            {
                double share = (temperature - lowTemperature) / (highTemperature - lowTemperature);
                return lowPercent + (highPercent - lowPercent) * share;
            }
        }

        return Points[^1].Percent;
    }
}
