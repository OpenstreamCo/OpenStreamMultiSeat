using System.Runtime.InteropServices;

namespace OpenStreamMS.Services.Seats;

/// <summary>
/// Conciencia de PPP por hilo. <see cref="DisplayTopology"/> (CCD) da los monitores en píxeles reales,
/// pero en un hilo sin conciencia de PPP Windows toma esas medidas por píxeles virtuales y las
/// multiplica por la escala del monitor: en una tele 4K al 200 % la ventana del puesto salía de
/// 7680x4320, ampliada y recortada (#154). Va por hilo y no por proceso porque el presentador vive
/// dentro del icono de bandeja, cuyos menús WinForms no están preparados para cambiar de modo.
/// </summary>
internal static class DpiAwareness
{
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);   // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2

    /// <summary>
    /// El hilo actual pasa a medir en píxeles reales. Hay que llamarlo antes de crear ventanas: cada
    /// una se queda con el modo que tenía el hilo al crearla.
    /// </summary>
    public static bool UsePhysicalPixels(string who)
    {
        if (SetThreadDpiAwarenessContext(PerMonitorAwareV2) != IntPtr.Zero) return true;
        Logger.Warning($"[{who}] No se pudo declarar la conciencia de PPP: con el monitor escalado las medidas saldrán mal.");
        return false;
    }

    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
}
