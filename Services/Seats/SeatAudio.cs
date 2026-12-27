using NAudio.CoreAudioApi;

namespace OpenStreamMS.Services.Seats;

/// <summary>Enumeración de dispositivos de audio (salidas y micrófonos) para asignarlos a un puesto.</summary>
public static class SeatAudio
{
    /// <summary>Micrófonos activos: (id MMDevice, nombre amigable).</summary>
    public static IReadOnlyList<(string Id, string Name)> Inputs()
    {
        try
        {
            using var mm = new MMDeviceEnumerator();
            return mm.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                     .Select(d => (d.ID, d.FriendlyName))
                     .ToList();
        }
        catch (Exception ex)
        {
            Logger.Warning($"[Seats] No se pudieron enumerar los micrófonos: {ex.Message}");
            return [];
        }
    }

    /// <summary>Dispositivos de salida activos: (id MMDevice, nombre amigable).</summary>
    public static IReadOnlyList<(string Id, string Name)> Outputs()
    {
        try
        {
            using var mm = new MMDeviceEnumerator();
            return mm.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                     .Select(d => (d.ID, d.FriendlyName))
                     .ToList();
        }
        catch (Exception ex)
        {
            Logger.Warning($"[Seats] No se pudieron enumerar las salidas de audio: {ex.Message}");
            return [];
        }
    }
}

/// <summary>
/// Medidor de nivel de un micrófono para el editor de puestos. Abre el micrófono en el servicio
/// (sesión 0, SYSTEM), que es donde también lo abre el cliente FreeRDP del puesto: si aquí no se
/// puede, el puesto tampoco tendrá micrófono. Cada consulta devuelve el pico desde la anterior;
/// sin consultas durante unos segundos, el micrófono se cierra.
/// </summary>
public static class MicMeter
{
    private sealed class Probe
    {
        public required WasapiCapture Capture;
        public float Peak;
        public long LastPoll = Environment.TickCount64;
    }

    private static readonly Dictionary<string, Probe> _probes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object _lock = new();
    private static readonly System.Threading.Timer _reaper = new(_ => Reap(), null, 2000, 2000);
    private const int IdleMs = 4000;

    /// <summary>Pico 0..1 desde la consulta anterior. Lanza si el micrófono no se puede abrir.</summary>
    public static float Level(string endpointId)
    {
        lock (_lock)
        {
            if (!_probes.TryGetValue(endpointId, out var probe))
            {
                using var mm = new MMDeviceEnumerator();
                var dev = mm.GetDevice(endpointId);
                var cap = new WasapiCapture(dev, false, 50);
                probe = new Probe { Capture = cap };
                var p = probe;
                cap.DataAvailable += (_, e) =>
                {
                    float peak = PeakOf(cap.WaveFormat, e.Buffer, e.BytesRecorded);
                    lock (_lock) if (peak > p.Peak) p.Peak = peak;
                };
                cap.StartRecording();
                _probes[endpointId] = probe;
            }
            probe.LastPoll = Environment.TickCount64;
            float level = probe.Peak;
            probe.Peak = 0;
            return level;
        }
    }

    private static float PeakOf(NAudio.Wave.WaveFormat wf, byte[] buf, int bytes)
    {
        float peak = 0;
        if (wf.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat ||
            (wf.Encoding == NAudio.Wave.WaveFormatEncoding.Extensible && wf.BitsPerSample == 32))
        {
            for (int i = 0; i + 4 <= bytes; i += 4)
                peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(buf, i)));
        }
        else if (wf.BitsPerSample == 16)
        {
            for (int i = 0; i + 2 <= bytes; i += 2)
                peak = Math.Max(peak, Math.Abs(BitConverter.ToInt16(buf, i) / 32768f));
        }
        return Math.Min(1f, peak);
    }

    private static void Reap()
    {
        List<WasapiCapture> stale = [];
        lock (_lock)
        {
            foreach (var (id, p) in _probes.ToList())
                if (Environment.TickCount64 - p.LastPoll > IdleMs) { stale.Add(p.Capture); _probes.Remove(id); }
        }
        foreach (var c in stale)
        {
            try { c.StopRecording(); } catch { }
            c.Dispose();
        }
    }
}

/// <summary>
/// Volumen de la sesión del puesto. En "Remote Audio" el control de volumen puede ir por
/// "hardware" (lo aplicaría el cliente RDP), y entonces el loopback captura el sonido antes de
/// aplicarlo: mover el volumen dentro del puesto no haría nada. En ese caso se aplica aquí; si el
/// volumen ya viene en el sonido, no se toca.
/// Hallazgo de second-seat (https://github.com/cziberpv/second-seat, MIT).
/// </summary>
internal sealed class SessionVolume(NAudio.CoreAudioApi.MMDevice device, int channels)
{
    private const int RefreshMs = 100;
    private NAudio.CoreAudioApi.AudioEndpointVolume? _volume;
    private bool _checked;
    private long _next;
    private float _current = 1f, _target = 1f;

    /// <summary>Aplica el volumen a un bloque de muestras float. Siempre desde el hilo de captura.</summary>
    public void Apply(Span<byte> block)
    {
        if (Environment.TickCount64 >= _next)
        {
            _next = Environment.TickCount64 + RefreshMs;
            Refresh();
        }
        if (_volume is null) return;
        Ramp(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(block), channels, _current, _target);
        _current = _target;
    }

    private void Refresh()
    {
        try
        {
            if (!_checked)
            {
                _checked = true;
                var v = device.AudioEndpointVolume;
                bool outside = v.HardwareSupport.HasFlag(NAudio.CoreAudioApi.EEndpointHardwareSupport.Volume);
                Logger.Log($"[SeatAgent] Volumen de la sesión: {(outside ? "se aplica al capturar" : "ya viene en el sonido")}.");
                if (!outside) return;
                _volume = v;
                _current = _target = Gain(v.Mute, v.MasterVolumeLevel);
            }
            else if (_volume is not null) _target = Gain(_volume.Mute, _volume.MasterVolumeLevel);
        }
        catch (Exception ex)
        {
            // Sin volumen se queda el último conocido: mejor sonido a destiempo que silencio.
            if (_volume is null) Logger.Warning($"[SeatAgent] No se pudo leer el volumen de la sesión: {ex.Message}");
        }
    }

    internal static float Gain(bool mute, float decibels) => mute ? 0f : Math.Min(1f, MathF.Pow(10f, decibels / 20f));

    /// <summary>Pasa de una ganancia a otra a lo largo del bloque (un salto se oye como un chasquido).</summary>
    internal static void Ramp(Span<float> samples, int channels, float from, float to)
    {
        if (from == 1f && to == 1f) return;
        int frames = samples.Length / channels;
        for (int f = 0; f < frames; f++)
        {
            float gain = from + (to - from) * (f + 1) / frames;
            for (int c = 0; c < channels; c++) samples[f * channels + c] *= gain;
        }
    }
}

/// <summary>
/// Búfer anti-cortes para el audio que llega de la sesión por la tubería. Los paquetes llegan
/// cada ~10 ms con algo de variación; reproducirlos en cuanto llegan deja el búfer vacío a
/// menudo y cada hueco suena como un "pop". Se guarda una reserva pequeña que solo crece si hay
/// cortes de verdad (que la sesión se calle no lo es). Los relojes de la sesión y de la tarjeta no
/// van exactamente igual: la reserva se corrige de fotograma en fotograma (un 0,2 % de velocidad,
/// inaudible) y solo se descarta de golpe si se acumula mucho.
/// La reserva adaptable y la corrección gradual son ideas de second-seat
/// (https://github.com/cziberpv/second-seat, MIT).
/// </summary>
internal sealed class SeatJitterBuffer : NAudio.Wave.IWaveProvider
{
    internal const int FirstReserveMs = 12, MaxReserveMs = 40;
    private const int GrowMs = 4, SilenceMs = 40, ExcessMs = 60, WindowReads = 100;

    private readonly object _lock = new();
    private readonly NAudio.Wave.BufferedWaveProvider _buf;
    private readonly Func<long> _clock;
    private readonly int _block;
    private readonly bool _float;
    private bool _playing, _fadeIn, _starved;
    private long _lastAdd;
    private int _reserveMs = FirstReserveMs;
    // Corrección de reloj: nivel mínimo de la ventana y fotogramas de más (o de menos) por lectura.
    private int _lowest = int.MaxValue, _reads, _step;
    private byte[] _stretch = [];

    public int Underruns, Drops;

    public SeatJitterBuffer(NAudio.Wave.WaveFormat format, Func<long>? clock = null)
    {
        _buf = new NAudio.Wave.BufferedWaveProvider(format)
        {
            BufferDuration = TimeSpan.FromSeconds(1),
            DiscardOnBufferOverflow = true,
            ReadFully = false,
        };
        _clock = clock ?? (() => Environment.TickCount64);
        _block = format.BlockAlign;
        _float = format.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32;
    }

    public NAudio.Wave.WaveFormat WaveFormat => _buf.WaveFormat;

    /// <summary>Reserva actual en milisegundos (además de lo que se reproduce en cada lectura).</summary>
    public int ReserveMs => Volatile.Read(ref _reserveMs);

    private int Bytes(int ms) => (int)((long)WaveFormat.SampleRate * ms / 1000) * _block;

    public void Add(byte[] data)
    {
        lock (_lock)
        {
            long now = _clock();
            if (_starved)
            {
                _starved = false;
                // Llegó tarde, pero llegó enseguida: fue un corte y hace falta más reserva. Si el
                // hueco es largo, es que la sesión estaba callada (el loopback no manda silencio).
                if (now - _lastAdd < SilenceMs)
                {
                    Underruns++;
                    _reserveMs = Math.Min(MaxReserveMs, _reserveMs + GrowMs);
                }
            }
            _lastAdd = now;
            _buf.AddSamples(data, 0, data.Length);
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        lock (_lock)
        {
            int reserve = Bytes(_reserveMs);
            if (!_playing)
            {
                if (_buf.BufferedBytes < count + reserve) { Array.Clear(buffer, offset, count); return count; }
                _playing = _fadeIn = true;
                _lowest = int.MaxValue;
                _reads = _step = 0;
            }
            // Mucho retraso de golpe (el equipo se quedó parado): un solo salto hasta la reserva.
            if (_buf.BufferedBytes - count > reserve + Bytes(ExcessMs))
            {
                Skip(_buf.BufferedBytes - count - reserve);
                Drops++;
            }

            int n = _step != 0 && _buf.BufferedBytes >= count + _step * _block
                ? ReadStretched(buffer, offset, count)
                : _buf.Read(buffer, offset, count);
            if (_fadeIn) { Fade(buffer, offset, n, rising: true); _fadeIn = false; }
            if (n < count)
            {
                // Vacío: fundido de salida de lo que quedaba (sin chasquido) y a rellenar otra vez.
                Fade(buffer, offset, n, rising: false);
                Array.Clear(buffer, offset + n, count - n);
                _playing = false;
                _starved = true;
                return count;
            }

            _lowest = Math.Min(_lowest, _buf.BufferedBytes);
            if (++_reads == WindowReads)
            {
                _step = !_float ? 0 : _lowest > reserve + Bytes(2) ? 1 : _lowest < reserve / 2 ? -1 : 0;
                _lowest = int.MaxValue;
                _reads = 0;
            }
            return count;
        }
    }

    private void Skip(int bytes)
    {
        var trash = new byte[bytes / _block * _block];
        _buf.Read(trash, 0, trash.Length);
    }

    /// <summary>Lee un fotograma de más o de menos y lo reparte por todo el bloque interpolando.</summary>
    private int ReadStretched(byte[] buffer, int offset, int count)
    {
        int size = count + _step * _block;
        if (size < 2 * _block) return _buf.Read(buffer, offset, count);
        if (_stretch.Length < size) _stretch = new byte[size];
        _buf.Read(_stretch, 0, size);
        Resample(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(_stretch.AsSpan(0, size)),
                 System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count)), WaveFormat.Channels);
        return count;
    }

    /// <summary>Interpolación lineal; el primer y el último fotograma salen exactos, sin costura entre bloques.</summary>
    internal static void Resample(ReadOnlySpan<float> source, Span<float> target, int channels)
    {
        int from = source.Length / channels, to = target.Length / channels;
        for (int f = 0; f < to; f++)
        {
            double at = to > 1 ? (double)f * (from - 1) / (to - 1) : 0;
            int i = Math.Min((int)at, from - 1), next = Math.Min(i + 1, from - 1);
            float part = (float)(at - i);
            for (int c = 0; c < channels; c++)
                target[f * channels + c] = source[i * channels + c] * (1 - part) + source[next * channels + c] * part;
        }
    }

    /// <summary>Rampa lineal sobre (como mucho) los primeros/últimos 5 ms del bloque.</summary>
    private void Fade(byte[] buffer, int offset, int bytes, bool rising)
    {
        if (!_float || bytes <= 0) return;
        int channels = WaveFormat.Channels;
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, bytes / 4 * 4));
        int frames = samples.Length / channels;
        int ramp = Math.Min(frames, WaveFormat.SampleRate / 200);
        if (ramp == 0) return;
        for (int f = 0; f < ramp; f++)
        {
            int frame = rising ? f : frames - ramp + f;
            float gain = rising ? (float)f / ramp : 1f - (float)(f + 1) / ramp;
            for (int c = 0; c < channels; c++) samples[frame * channels + c] *= gain;
        }
    }
}
