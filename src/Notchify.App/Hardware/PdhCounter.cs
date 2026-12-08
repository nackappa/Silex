using System.Runtime.InteropServices;

namespace Notchify.App.Hardware;

/// <summary>
/// Thin wrapper over the Performance Data Helper API for wildcard counters such as
/// "\GPU Engine(*)\Utilization Percentage". Uses English counter names so it works on
/// localized Windows (e.g. pt-BR) too.
/// </summary>
internal sealed class PdhCounter : IDisposable
{
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_FMT_NOCAP100 = 0x00008000;
    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);
    private const uint PDH_CSTATUS_VALID_DATA = 0;
    private const uint PDH_CSTATUS_NEW_DATA = 1;
    private const int ItemSize = 24; // PDH_FMT_COUNTERVALUE_ITEM_W on x86 and x64

    private IntPtr _query;
    private IntPtr _counter;

    private PdhCounter(IntPtr query, IntPtr counter)
    {
        _query = query;
        _counter = counter;
    }

    public static PdhCounter? TryCreate(string englishPath)
    {
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out var query) != 0) return null;
            if (PdhAddEnglishCounter(query, englishPath, IntPtr.Zero, out var counter) != 0)
            {
                PdhCloseQuery(query);
                return null;
            }
            PdhCollectQueryData(query); // prime rate counters
            return new PdhCounter(query, counter);
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    /// <summary>Collects a new sample and returns all instances with their values.</summary>
    public List<(string Instance, double Value)>? Sample()
    {
        if (_query == IntPtr.Zero) return null;
        if (PdhCollectQueryData(_query) != 0) return null;

        uint size = 0;
        var status = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out var count, IntPtr.Zero);
        if (status != PDH_MORE_DATA || size == 0) return status == 0 ? new List<(string, double)>() : null;

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            status = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, buffer);
            if (status != 0) return null;

            var result = new List<(string, double)>((int)count);
            for (var i = 0; i < count; i++)
            {
                var item = buffer + i * ItemSize;
                var namePtr = Marshal.ReadIntPtr(item);
                var cstatus = (uint)Marshal.ReadInt32(item, 8);
                if (cstatus != PDH_CSTATUS_VALID_DATA && cstatus != PDH_CSTATUS_NEW_DATA) continue;
                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                result.Add((Marshal.PtrToStringUni(namePtr) ?? string.Empty, value));
            }
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);
}
