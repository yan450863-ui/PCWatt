using PCWatt.Core.Models;

namespace PCWatt.App.Services;

public sealed record HardwareColors(string InkHex, string SoftHex, string BorderHex, string PressedHex);

public static class HardwarePalette
{
    public static HardwareColors Whole { get; } = new("#183D96", "#EAF0FF", "#2457D6", "#D1DFFF");
    public static HardwareColors Cpu { get; } = new("#285A91", "#EAF2FC", "#477AAE", "#D5E4F7");
    public static HardwareColors Gpu { get; } = new("#895017", "#FFF2E2", "#AA6B28", "#F7DFC2");
    public static HardwareColors Peripheral { get; } = new("#67458D", "#F3ECFA", "#8762AB", "#E5D6F3");
    public static HardwareColors Other { get; } = new("#216958", "#E6F4EF", "#3D8975", "#CEE8DE");
    public static HardwareColors Memory { get; } = new("#85456F", "#F9EDF5", "#A4648E", "#EFD8E8");

    public static HardwareColors Get(PowerComponentKind kind) => kind switch
    {
        PowerComponentKind.WholePc or PowerComponentKind.HostPc or PowerComponentKind.PowerSupply => Whole,
        PowerComponentKind.Cpu => Cpu,
        PowerComponentKind.Gpu => Gpu,
        PowerComponentKind.Peripheral => Peripheral,
        PowerComponentKind.Memory => Memory,
        _ => Other
    };
}
