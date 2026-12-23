using OpenStreamMS.Services.Seats;
using System.Runtime.InteropServices;

namespace OpenStreamMS.Tests;

/// <summary>El presentador mide en píxeles reales sin cambiar el modo de PPP del resto del proceso (#154).</summary>
public class DpiAwarenessTests
{
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] private static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    private static int Awareness() => GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext());

    [Fact]
    public void UsePhysicalPixels_AffectsOnlyTheCallingThread()
    {
        int processDefault = OnNewThread(Awareness);

        var (ok, after) = OnNewThread(() => (DpiAwareness.UsePhysicalPixels("Tests"), Awareness()));

        Assert.True(ok);
        Assert.Equal(2, after);   // DPI_AWARENESS_PER_MONITOR_AWARE
        Assert.Equal(processDefault, OnNewThread(Awareness));
    }

    private static T OnNewThread<T>(Func<T> body)
    {
        T result = default!;
        var thread = new Thread(() => result = body());
        thread.Start();
        thread.Join();
        return result;
    }
}
