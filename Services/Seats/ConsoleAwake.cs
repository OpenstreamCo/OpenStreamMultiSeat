using OpenStreamMS.Core.Helpers;
using System.Runtime.InteropServices;

namespace OpenStreamMS.Services.Seats;

/// <summary>
/// Para Windows, los monitores de los puestos son de la consola, y la consola no ve la entrada de
/// un puesto (va por WinUSB): si nadie toca la consola, los apaga todos con el puesto en uso. Aquí
/// el presentador le cuenta que hay actividad. No se pide pantalla encendida de forma permanente:
/// un puesto olvidado sí se apaga con el tiempo del plan de energía.
/// La idea viene de second-seat (https://github.com/cziberpv/second-seat, MIT).
/// </summary>
internal static class ConsoleAwake
{
    private const long RefreshMs = 15_000;
    private const uint ES_SYSTEM_REQUIRED = 1, ES_DISPLAY_REQUIRED = 2, DEVICE_NOTIFY_CALLBACK = 2;

    private static readonly object _lock = new();
    // Estático: Windows guarda el puntero mientras dure el proceso.
    private static readonly NotifyCallback s_callback = OnDisplayState;
    private static bool _registered;
    private static volatile bool _dark;
    private static long _last = -RefreshMs;

    /// <summary>
    /// Hay alguien en un puesto. Con <paramref name="wake"/> (teclado o ratón), si las pantallas ya
    /// estaban apagadas se encienden; el sonido solo evita que se apaguen.
    /// </summary>
    public static void Activity(bool wake)
    {
        lock (_lock)
        {
            Register();
            bool nudge = _dark && wake;
            long now = Environment.TickCount64;
            if (!nudge && now - _last < RefreshMs) return;
            _last = now;
            SetThreadExecutionState(ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
            // Lo anterior no enciende una pantalla apagada; un movimiento de cero píxeles, sí.
            if (nudge)
            {
                var input = new MouseInput { Flags = 0x0001 /*MOUSEEVENTF_MOVE*/ };
                if (SendInput(1, ref input, Marshal.SizeOf<MouseInput>()) == 0)
                    Logger.Warning($"[SeatHost] No se pudieron encender las pantallas: {Marshal.GetLastWin32Error()}");
            }
        }
    }

    private static void Register()
    {
        if (_registered) return;
        _registered = true;
        var state = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");   // GUID_CONSOLE_DISPLAY_STATE
        var parameters = new SubscribeParameters { Callback = Marshal.GetFunctionPointerForDelegate(s_callback) };
        uint error = PowerSettingRegisterNotification(ref state, DEVICE_NOTIFY_CALLBACK, ref parameters, out _);
        if (error != 0) Logger.Warning($"[SeatHost] Sin avisos de pantalla apagada (error {error}).");
    }

    private static uint OnDisplayState(IntPtr context, uint type, IntPtr setting)
    {
        // POWERBROADCAST_SETTING: GUID (16 bytes), longitud (4), dato: 0 apagada, 1 encendida, 2 atenuada.
        if (setting != IntPtr.Zero) _dark = Marshal.ReadInt32(setting, 20) != 1;
        return 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint NotifyCallback(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct SubscribeParameters { public IntPtr Callback, Context; }

    /// <summary>INPUT con la parte de ratón (la mayor de la unión): Type = 0.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public uint Type; public MouseData Data; public uint Flags { set => Data.Flags = value; } }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData { public int X, Y; public uint Wheel, Flags, Time; public IntPtr Extra; }

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint state);
    [DllImport("powrprof.dll")] private static extern uint PowerSettingRegisterNotification(ref Guid setting, uint flags, ref SubscribeParameters recipient, out IntPtr handle);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, ref MouseInput input, int size);
}
