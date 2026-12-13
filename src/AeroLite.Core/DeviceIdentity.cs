using System.Management;

namespace AeroLite.Core;

public sealed record DeviceIdentity(
    string Manufacturer,
    string Model,
    string Sku,
    string BiosVersion,
    string EcVersion)
{
    public const string TargetManufacturer = "GIGABYTE";
    public const string TargetModel = "AERO 15 XD";
    public const string TargetSku = "P75XD";
    public const string VerifiedBiosVersion = "FE08";

    public bool IsTargetModel =>
        Manufacturer == TargetManufacturer && Model == TargetModel && Sku == TargetSku;

    public bool IsVerifiedFirmware => IsTargetModel && BiosVersion == VerifiedBiosVersion;

    public static DeviceIdentity Read()
    {
        using ManagementObject system = QuerySingle(
            "SELECT Manufacturer, Model, SystemSKUNumber FROM Win32_ComputerSystem");
        using ManagementObject bios = QuerySingle(
            "SELECT SMBIOSBIOSVersion, EmbeddedControllerMajorVersion, EmbeddedControllerMinorVersion FROM Win32_BIOS");

        return new DeviceIdentity(
            Text(system["Manufacturer"]),
            Text(system["Model"]),
            Text(system["SystemSKUNumber"]),
            Text(bios["SMBIOSBIOSVersion"]),
            $"{bios["EmbeddedControllerMajorVersion"]}.{bios["EmbeddedControllerMinorVersion"]}");
    }

    private static ManagementObject QuerySingle(string query)
    {
        using var searcher = new ManagementObjectSearcher(@"root\CIMV2", query);
        using ManagementObjectCollection results = searcher.Get();
        return results.Cast<ManagementObject>().First();
    }

    private static string Text(object? value) => value?.ToString()?.Trim() ?? string.Empty;
}
