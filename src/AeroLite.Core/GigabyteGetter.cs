namespace AeroLite.Core;

/// <summary>
/// The only GB_WMIACPI_Get methods AeroLite may call. Each is a zero-argument getter
/// that was read successfully on the target laptop (AERO 15 XD, BIOS FE08).
/// </summary>
public enum GigabyteGetter
{
    CpuTemperature,
    GpuTemperature,
    Fan1Rpm,
    Fan2Rpm,
    FanPwm,
    AutoFanStatus,
    StepFanStatus,
    FixedFanStatus,
    NvThermalTarget,
    ChargePolicy,
    ChargeStop,
    BatteryCycles,
    DynamicBoostStatus,
}

public static class GigabyteGetterExtensions
{
    public static string MethodName(this GigabyteGetter getter) => getter switch
    {
        GigabyteGetter.CpuTemperature => "getCpuTemp",
        GigabyteGetter.GpuTemperature => "getGpuTemp1",
        GigabyteGetter.Fan1Rpm => "getRpm1",
        GigabyteGetter.Fan2Rpm => "getRpm2",
        GigabyteGetter.FanPwm => "GetFanPWMStatus",
        GigabyteGetter.AutoFanStatus => "GetAutoFanStatus",
        GigabyteGetter.StepFanStatus => "GetStepFanStatus",
        GigabyteGetter.FixedFanStatus => "GetFixedFanStatus",
        GigabyteGetter.NvThermalTarget => "GetNvThermalTarget",
        GigabyteGetter.ChargePolicy => "GetChargePolicy",
        GigabyteGetter.ChargeStop => "GetChargeStop",
        GigabyteGetter.BatteryCycles => "getBattCyc1",
        GigabyteGetter.DynamicBoostStatus => "GetDynamicBoostStatus",
        _ => throw new ArgumentOutOfRangeException(nameof(getter), getter, null),
    };
}
