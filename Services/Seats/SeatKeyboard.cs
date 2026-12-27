using OpenStreamMS.Core.Helpers;
using System.Runtime.InteropServices;

namespace OpenStreamMS.Services.Seats;

/// <summary>
/// Autorrepetición de la última tecla pulsada. Un teclado USB solo avisa al pulsar y al soltar: la
/// repetición la pone el driver de teclado de Windows, que con WinUSB no está. Sin reloj propio
/// (la hora entra por parámetro) para poder probarlo.
/// La idea de reponerla aquí viene de second-seat (https://github.com/cziberpv/second-seat, MIT).
/// </summary>
internal sealed class KeyRepeat
{
    private const ushort Break = 0x01, Prefixes = 0x02 | 0x04;

    private SeatInputEvent _held;
    private bool _active;
    private long _next;
    private int _interval;

    /// <summary>Anota una pulsación o un soltado. <paramref name="delayMs"/> y <paramref name="intervalMs"/>, de la sesión.</summary>
    public void OnKey(in SeatInputEvent ev, long now, int delayMs, int intervalMs)
    {
        if ((ev.Flags & Break) != 0)
        {
            if (_active && ev.Code == _held.Code && (ev.Flags & Prefixes) == (_held.Flags & Prefixes)) _active = false;
            return;
        }
        // Un modificador no corta la repetición de la tecla que ya estaba pulsada.
        if (ev.Repeats == 0) return;
        _held = ev;
        _held.Qpc = 0;   // las repeticiones no cuentan como latencia
        _active = true;
        _interval = Math.Max(1, intervalMs);
        _next = now + delayMs;
    }

    /// <summary>Si toca repetir, devuelve la pulsación y programa la siguiente.</summary>
    public bool TryRepeat(long now, out SeatInputEvent ev)
    {
        ev = _held;
        if (!_active || now < _next) return false;
        _next += _interval;
        if (_next <= now) _next = now + _interval;   // tras un parón no se sueltan todas de golpe
        return true;
    }

    /// <summary>Milisegundos hasta la siguiente repetición, como mucho <paramref name="max"/>.</summary>
    public int WaitMs(long now, int max) => _active ? (int)Math.Clamp(_next - now, 0, max) : max;

    /// <summary>Retardo de Windows (0..3) en milisegundos.</summary>
    public static int DelayMs(int setting) => (Math.Clamp(setting, 0, 3) + 1) * 250;

    /// <summary>Velocidad de Windows (0..31: de unas 2,5 a unas 30 repeticiones por segundo) en milisegundos.</summary>
    public static int IntervalMs(int setting) => (int)Math.Round(1000 / (2.5 + Math.Clamp(setting, 0, 31) * 27.5 / 31));
}

/// <summary>
/// Teclado del puesto dentro de su sesión: inyecta las teclas, repite la que siga pulsada con el
/// retardo y la velocidad de la sesión, y avisa de los indicadores (Bloq Num, Bloq Mayús, Bloq
/// Despl) para encenderlos en el teclado físico.
/// </summary>
internal sealed class SeatKeyboard
{
    private const int IndicatorPollMs = 250;

    private readonly object _lock = new();
    private readonly KeyRepeat _repeat = new();
    private readonly AutoResetEvent _kick = new(false);
    private readonly Func<bool> _stopping;
    private readonly Action<int> _indicators;

    public SeatKeyboard(Func<bool> stopping, Action<int> indicators)
    {
        _stopping = stopping;
        _indicators = indicators;
        new Thread(Run) { IsBackground = true, Name = "SeatAgent_Keyboard", Priority = ThreadPriority.Highest }.Start();
    }

    /// <summary>Tecla recién llegada. <paramref name="injector"/> es el del hilo que llama.</summary>
    public void Handle(in SeatInputEvent ev, Injector injector)
    {
        // Con el mismo cerrojo que la repetición: una repetición colada tras el soltado dejaría la
        // tecla pulsada para siempre.
        lock (_lock)
        {
            injector.Inject(ev);
            var (delay, interval) = ev.Repeats != 0 ? Settings() : default;
            _repeat.OnKey(ev, Environment.TickCount64, delay, interval);
        }
        _kick.Set();
    }

    private void Run()
    {
        // Inyector propio: el escritorio de entrada se fija por hilo.
        var injector = new Injector();
        int sent = -1;
        long nextPoll = 0;
        while (!_stopping())
        {
            try
            {
                injector.EnsureInputDesktop();
                int wait;
                lock (_lock)
                {
                    long now = Environment.TickCount64;
                    if (_repeat.TryRepeat(now, out var ev)) injector.Inject(ev);
                    wait = _repeat.WaitMs(now, IndicatorPollMs);
                }

                if (Environment.TickCount64 >= nextPoll)
                {
                    nextPoll = Environment.TickCount64 + IndicatorPollMs;
                    int now = Indicators();
                    if (now != sent) { _indicators(now); sent = now; }
                }
                // Tras una tecla se vuelve a mirar enseguida: puede ser la que cambia el indicador.
                if (_kick.WaitOne(wait)) nextPoll = Math.Min(nextPoll, Environment.TickCount64 + 20);
            }
            catch (Exception ex)
            {
                if (_stopping()) return;
                Logger.Warning($"[SeatAgent] Teclado del puesto: {ex.Message}");
                Thread.Sleep(1000);
            }
        }
    }

    /// <summary>Indicadores encendidos: bit 0 Bloq Num, 1 Bloq Mayús, 2 Bloq Despl (el orden de los usos HID).</summary>
    private static int Indicators() =>
        (GetKeyState(0x90) & 1) | (GetKeyState(0x14) & 1) << 1 | (GetKeyState(0x91) & 1) << 2;

    private static (int Delay, int Interval) Settings()
    {
        // Lo que tenga puesto el usuario del puesto; si no se puede leer, lo de Windows por defecto.
        if (!SystemParametersInfo(0x16 /*SPI_GETKEYBOARDDELAY*/, 0, out int delay, 0)) delay = 1;
        if (!SystemParametersInfo(0x0A /*SPI_GETKEYBOARDSPEED*/, 0, out int speed, 0)) speed = 31;
        return (KeyRepeat.DelayMs(delay), KeyRepeat.IntervalMs(speed));
    }

    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint winIni);
}
