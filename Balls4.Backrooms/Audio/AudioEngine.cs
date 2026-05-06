using OpenTK.Audio.OpenAL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Audio;

/// <summary>
/// Ядро аудиосистемы: OpenAL контекст, пул источников, синхронизация listener с камерой.
/// 14 источников: 6 зарезервированных (лупы) + 8 oneshot-пул.
/// </summary>
internal sealed class AudioEngine : IDisposable
{
    private ALDevice _device;
    private ALContext _context;
    private bool _initialized;

    private readonly int[] _sources = new int[MaxSources];
    private readonly bool[] _sourcePlaying = new bool[MaxSources];

    private const int MaxSources = 14;
    private const int ReservedCount = 6;
    private const float MasterGain = 1.5f;

    public const int SrcAmbientDrone = 0;
    public const int SrcHorrorHum = 1;
    public const int SrcHorrorHeartbeat = 2;
    public const int SrcBallRolling = 3;
    public const int SrcLampHum = 4;
    public const int SrcHorrorCharge = 5;

    public bool Initialized => _initialized;

    public void Initialize()
    {
        _device = ALC.OpenDevice(null);
        if (_device == IntPtr.Zero)
        {
            Console.WriteLine("[Audio] Failed to open OpenAL device");
            return;
        }

        _context = ALC.CreateContext(_device, new ALContextAttributes());
        if (_context == IntPtr.Zero)
        {
            Console.WriteLine("[Audio] Failed to create OpenAL context");
            ALC.CloseDevice(_device);
            return;
        }

        ALC.MakeContextCurrent(_context);

        for (int i = 0; i < MaxSources; i++)
        {
            _sources[i] = AL.GenSource();
            _sourcePlaying[i] = false;
        }

        AL.DistanceModel(ALDistanceModel.InverseDistanceClamped);
        Console.WriteLine("[Audio] OpenAL initialized, sources: " + MaxSources);
        _initialized = true;
    }

    public void UpdateListener(float eyeX, float eyeY, float eyeZ, float fwdX, float fwdY, float fwdZ)
    {
        if (!_initialized) return;
        var pos = new Vector3(eyeX, eyeY, eyeZ);
        AL.Listener(ALListener3f.Position, ref pos);
        var at = new Vector3(fwdX, fwdY, fwdZ);
        var up = Vector3.UnitY;
        AL.Listener(ALListenerfv.Orientation, ref at, ref up);
    }

    public void UpdateListener(float eyeX, float eyeY, float eyeZ)
    {
        if (!_initialized) return;
        var pos = new Vector3(eyeX, eyeY, eyeZ);
        AL.Listener(ALListener3f.Position, ref pos);
    }

    public int GetReservedSource(int slot)
    {
        if (!_initialized || slot < 0 || slot >= ReservedCount) return 0;
        return _sources[slot];
    }

    public int AcquireOneShot()
    {
        if (!_initialized) return 0;
        for (int i = ReservedCount; i < MaxSources; i++)
        {
            if (!_sourcePlaying[i])
            {
                _sourcePlaying[i] = true;
                return _sources[i];
            }
        }

        // Steal finished oneshot
        for (int i = ReservedCount; i < MaxSources; i++)
        {
            int state = AL.GetSource(_sources[i], ALGetSourcei.SourceState);
            if ((ALSourceState)state != ALSourceState.Playing)
            {
                _sourcePlaying[i] = true;
                return _sources[i];
            }
        }

        return 0;
    }

    public void ReleaseOneShot(int source)
    {
        if (!_initialized || source == 0) return;
        for (int i = ReservedCount; i < MaxSources; i++)
        {
            if (_sources[i] == source)
            {
                _sourcePlaying[i] = false;
                return;
            }
        }
    }

    public void ReclaimFinishedOneShots()
    {
        if (!_initialized) return;
        for (int i = ReservedCount; i < MaxSources; i++)
        {
            if (_sourcePlaying[i])
            {
                int state = AL.GetSource(_sources[i], ALGetSourcei.SourceState);
                if ((ALSourceState)state != ALSourceState.Playing)
                    _sourcePlaying[i] = false;
            }
        }
    }

    /// <summary>
    /// Играть one-shot звук. spatial=false = "в голове" (SourceRelative, no rolloff).
    /// spatial=true = 3D позиционирование от listener'а.
    /// </summary>
    public void PlayOneShot(int buffer, float x, float y, float z, float gain = 1f, float pitch = 1f, bool spatial = true)
    {
        if (!_initialized || buffer == 0) return;
        int src = AcquireOneShot();
        if (src == 0) return;
        AL.SourceStop(src);
        AL.Source(src, ALSourcei.Buffer, buffer);
        if (spatial)
        {
            AL.Source(src, ALSourceb.SourceRelative, false);
            var pos = new Vector3(x, y, z);
            AL.Source(src, ALSource3f.Position, ref pos);
            AL.Source(src, ALSourcef.ReferenceDistance, 2f);
            AL.Source(src, ALSourcef.MaxDistance, 50f);
            AL.Source(src, ALSourcef.RolloffFactor, 1f);
        }
        else
        {
            AL.Source(src, ALSourceb.SourceRelative, true);
            var zero = Vector3.Zero;
            AL.Source(src, ALSource3f.Position, ref zero);
            AL.Source(src, ALSourcef.ReferenceDistance, 1f);
            AL.Source(src, ALSourcef.MaxDistance, 1f);
            AL.Source(src, ALSourcef.RolloffFactor, 0f);
        }

        AL.Source(src, ALSourcef.Gain, gain * MasterGain);
        AL.Source(src, ALSourcef.Pitch, pitch);
        AL.SourcePlay(src);
    }

    /// <summary>
    /// Играть loop на reserved source. spatial=false = "в голове".
    /// </summary>
    public void PlayLoop(int reservedSlot, int buffer, float x, float y, float z, float gain = 1f, bool spatial = true)
    {
        if (!_initialized || buffer == 0) return;
        int src = GetReservedSource(reservedSlot);
        if (src == 0) return;
        AL.SourceStop(src);
        AL.Source(src, ALSourcei.Buffer, buffer);
        if (spatial)
        {
            AL.Source(src, ALSourceb.SourceRelative, false);
            var pos = new Vector3(x, y, z);
            AL.Source(src, ALSource3f.Position, ref pos);
            AL.Source(src, ALSourcef.ReferenceDistance, 2f);
            AL.Source(src, ALSourcef.MaxDistance, 50f);
            AL.Source(src, ALSourcef.RolloffFactor, 1f);
        }
        else
        {
            AL.Source(src, ALSourceb.SourceRelative, true);
            var zero = Vector3.Zero;
            AL.Source(src, ALSource3f.Position, ref zero);
            AL.Source(src, ALSourcef.ReferenceDistance, 1f);
            AL.Source(src, ALSourcef.MaxDistance, 1f);
            AL.Source(src, ALSourcef.RolloffFactor, 0f);
        }

        AL.Source(src, ALSourcef.Gain, gain * MasterGain);
        AL.Source(src, ALSourceb.Looping, true);
        AL.SourcePlay(src);
    }

    public void StopSource(int reservedSlot)
    {
        if (!_initialized) return;
        int src = GetReservedSource(reservedSlot);
        if (src == 0) return;
        AL.SourceStop(src);
        AL.Source(src, ALSourcei.Buffer, 0);
    }

    public void SetSourcePosition(int reservedSlot, float x, float y, float z)
    {
        if (!_initialized) return;
        int src = GetReservedSource(reservedSlot);
        if (src == 0) return;
        var pos = new Vector3(x, y, z);
        AL.Source(src, ALSource3f.Position, ref pos);
    }

    public void SetSourceGain(int reservedSlot, float gain)
    {
        if (!_initialized) return;
        int src = GetReservedSource(reservedSlot);
        if (src == 0) return;
        AL.Source(src, ALSourcef.Gain, gain * MasterGain);
    }

    public void SetSourcePitch(int reservedSlot, float pitch)
    {
        if (!_initialized) return;
        int src = GetReservedSource(reservedSlot);
        if (src == 0) return;
        AL.Source(src, ALSourcef.Pitch, pitch);
    }

    public bool IsSourcePlaying(int reservedSlot)
    {
        if (!_initialized) return false;
        int src = GetReservedSource(reservedSlot);
        if (src == 0) return false;
        int state = AL.GetSource(src, ALGetSourcei.SourceState);
        return (ALSourceState)state == ALSourceState.Playing;
    }

    public void Dispose()
    {
        if (!_initialized) return;
        for (int i = 0; i < MaxSources; i++)
        {
            AL.SourceStop(_sources[i]);
            AL.DeleteSource(_sources[i]);
        }

        ALC.MakeContextCurrent(ALContext.Null);
        ALC.DestroyContext(_context);
        ALC.CloseDevice(_device);
        _initialized = false;
    }
}