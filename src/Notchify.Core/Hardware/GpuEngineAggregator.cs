namespace Notchify.Core.Hardware;

/// <summary>
/// Aggregates Windows "GPU Engine" performance-counter instances into a single GPU
/// utilisation figure the same way Task Manager does: sum each engine across all
/// processes, then take the busiest engine.
/// Instance names look like "pid_1234_luid_0x00000000_0x0000C5E2_phys_0_eng_0_engtype_3D".
/// </summary>
public static class GpuEngineAggregator
{
    public static double? Compute(IEnumerable<(string Instance, double Value)> samples)
    {
        var perEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var any = false;
        foreach (var (instance, value) in samples)
        {
            if (string.IsNullOrEmpty(instance) || double.IsNaN(value) || value < 0) continue;
            var key = EngineKey(instance);
            if (key is null) continue;
            perEngine[key] = perEngine.GetValueOrDefault(key) + value;
            any = true;
        }
        if (!any) return null;
        return Math.Clamp(perEngine.Values.Max(), 0, 100);
    }

    internal static string? EngineKey(string instance)
    {
        var idx = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        return idx < 0 ? null : instance[idx..];
    }
}
