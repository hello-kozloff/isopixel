namespace Isopixel.Render;

/// <summary>Identity of the selected GPU and driver, for diagnostics and milestone reports.</summary>
public sealed record GpuInfo(
    string DeviceName,
    string DeviceType,
    string ApiVersion,
    string DriverName,
    string DriverInfo,
    int VendorId,
    int DeviceId
);
