using Balls4.Backrooms.Rendering;

namespace Balls4.Backrooms.Audio;

/// <summary>
/// Амбиентный слой: фоновый дрон Backrooms + редкие стуки в стену.
/// Дрон — non-spatial ("в голове"), стуки — spatial (от ближайшей стены).
/// </summary>
internal sealed class AmbientAudioLayer
{
    private readonly AudioEngine _engine;

    private readonly int[] _droneBuffers = new int[3];
    private readonly int[] _wallKnockBuffers = new int[3];

    private bool _droneActive;
    private float _wallKnockTimer;
    private float _droneVolume;
    private float _targetDroneVolume = 0.12f;

    private const float WallKnockMinInterval = 60f;
    private const float WallKnockMaxInterval = 90f;

    public AmbientAudioLayer(AudioEngine engine)
    {
        _engine = engine;
    }

    public void GenerateBuffers()
    {
        for (int i = 0; i < _droneBuffers.Length; i++)
            _droneBuffers[i] = AudioGenerator.GenerateAmbientDroneBuffer(i);
        for (int i = 0; i < _wallKnockBuffers.Length; i++)
            _wallKnockBuffers[i] = AudioGenerator.GenerateWallKnockBuffer(i);
        ScheduleNextWallKnock();
    }

    /// <summary>Запустить фоновый дрон (non-spatial).</summary>
    public void StartDrone()
    {
        if (!_engine.Initialized || _droneActive) return;
        int variant = Random.Shared.Next(_droneBuffers.Length);
        _engine.PlayLoop(AudioEngine.SrcAmbientDrone, _droneBuffers[variant],
            0, 0, 0, _targetDroneVolume, spatial: false);
        _droneActive = true;
        _droneVolume = _targetDroneVolume;
    }

    public void Update(float dt, float horrorProximity, BackroomsLevel level, float camX, float camY, float camZ)
    {
        if (!_engine.Initialized) return;

        // Громкость дрона: тише когда хоррор близко
        _targetDroneVolume = Math.Clamp(0.12f - horrorProximity * 0.08f, 0.02f, 0.12f);
        _droneVolume += (_targetDroneVolume - _droneVolume) * dt * 0.5f;
        if (_droneActive)
            _engine.SetSourceGain(AudioEngine.SrcAmbientDrone, _droneVolume);

        // Редкие стуки из-за стены — spatial от ближайшей стены
        _wallKnockTimer -= dt;
        if (_wallKnockTimer <= 0f)
        {
            PlayWallKnock(level, camX, camY, camZ);
            ScheduleNextWallKnock();
        }
    }

    private void PlayWallKnock(BackroomsLevel level, float camX, float camY, float camZ)
    {
        int variant = Random.Shared.Next(_wallKnockBuffers.Length);
        var (wx, wy, wz) = level.Api.FindNearestWallPoint(camX, camY, camZ);
        _engine.PlayOneShot(_wallKnockBuffers[variant], wx, wy, wz, 0.5f, 1f, spatial: true);
    }

    private void ScheduleNextWallKnock()
    {
        _wallKnockTimer = WallKnockMinInterval + (float)Random.Shared.NextDouble() * (WallKnockMaxInterval - WallKnockMinInterval);
    }

    public void StopDrone()
    {
        if (_droneActive)
        {
            _engine.StopSource(AudioEngine.SrcAmbientDrone);
            _droneActive = false;
        }
    }
}
