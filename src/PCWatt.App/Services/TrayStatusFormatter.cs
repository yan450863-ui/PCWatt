using PCWatt.Core.Models;
using PCWatt.Core.Services;

namespace PCWatt.App.Services;

public static class TrayStatusFormatter
{
    public static string Format(PowerFrame frame, bool paused, bool suspended, bool failed, DateTimeOffset now, TimeSpan maximumAge)
    {
        var active = !paused && !suspended && !failed;
        bool Fresh(DateTimeOffset time) => active && time <= now && now - time <= maximumAge;
        var whole = frame.Channels.FirstOrDefault(c => c.Kind == PowerComponentKind.WholePc && c.Availability == PowerAvailability.Available);
        var sample = frame.Samples.FirstOrDefault(s => s.Source == whole?.Id);
        var valid = sample is { HasUsablePower: true, Watts: <= 100000 } &&
            !sample.QualityFlags.HasFlag(PowerQualityFlags.Simulated) && Fresh(sample.Timestamp);
        var power = valid ? $"整机{(sample!.IsEstimated || whole!.IsEstimated ? "估算" : "功耗")}：{sample.Watts:0.0} W" : "整机功耗：暂不可读";
        var cpuTemperature = frame.Temperatures.Where(t => t.Kind == PowerComponentKind.Cpu && t.Celsius is >= -20 and <= 150 && Fresh(t.Timestamp))
            .MaxBy(t => t.Celsius)?.Celsius;
        // Pick one GPU before looking up its readings so utilization and temperature cannot come from different adapters.
        var gpu = frame.Utilization.Where(u => u.Kind == PowerComponentKind.Gpu).Select(u => (u.HardwareKey, u.HardwareName))
            .Concat(frame.Temperatures.Where(t => t.Kind == PowerComponentKind.Gpu).Select(t => (t.HardwareKey, t.HardwareName)))
            .DistinctBy(g => g.HardwareKey).OrderBy(g => AutomaticWholePcProfile.IsKnownIntegratedGpu(g.HardwareName))
            .ThenBy(g => g.HardwareKey, StringComparer.Ordinal).FirstOrDefault();
        var gpuTemperature = frame.Temperatures.FirstOrDefault(t => t.Kind == PowerComponentKind.Gpu && t.HardwareKey == gpu.HardwareKey &&
            t.Celsius is >= -20 and <= 150 && Fresh(t.Timestamp))?.Celsius;
        var memoryTemperature = frame.Sensors.Where(s => s.Kind == PowerComponentKind.Memory && s.Metric == HardwareSensorMetric.Temperature &&
            s.Availability == PowerAvailability.Available && s.Value is >= -40 and <= 150 && Fresh(s.Timestamp)).MaxBy(s => s.Value)?.Value;
        decimal? Usage(PowerComponentKind kind, string? hardwareKey = null) => frame.Utilization.FirstOrDefault(u => u.Kind == kind &&
            (hardwareKey is null || u.HardwareKey == hardwareKey) && u.Percent is >= 0 and <= 100 && Fresh(u.Timestamp))?.Percent;
        static string Reading(decimal? usage, decimal? temperature, bool temperatureOptional = false)
        {
            if (usage is null && temperature is null) return "暂不可读";
            var percent = usage is { } value ? $"{value:0.#}%" : "暂不可读";
            if (temperatureOptional && temperature is null) return percent;
            return percent + " · " + (temperature is { } celsius ? $"{celsius:0}°C" : "暂不可读");
        }
        var state = paused ? " · 已暂停" : suspended ? " · 休眠暂停" : failed ? " · 读取异常" : "";
        // Keep the plain-text version for keyboard access to the tray icon.
        return $"{power}{state}\nCPU：{Reading(Usage(PowerComponentKind.Cpu), cpuTemperature)}" +
            $"\n显卡：{Reading(Usage(PowerComponentKind.Gpu, gpu.HardwareKey), gpuTemperature)}" +
            $"\n内存：{Reading(Usage(PowerComponentKind.Memory), memoryTemperature, temperatureOptional: true)}";
    }
}
