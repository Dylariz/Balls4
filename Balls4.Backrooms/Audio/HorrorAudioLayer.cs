using Balls4.Backrooms.Horror;
using Balls4.Backrooms.Physics;

namespace Balls4.Backrooms.Audio;

/// <summary>
/// Звуки хоррор-сущности: proximity hum, heartbeat, whisper stinger,
/// charging drone, jumpscare sting.
/// Головные звуки (hum, heartbeat, whisper, charge, jumpscare) — non-spatial.
/// Шаги — spatial (от позиции сущности).
/// </summary>
internal sealed class HorrorAudioLayer
{
    private readonly AudioEngine _engine;

    private int _proximityHumBuffer;
    private int _heartbeatBuffer;
    private readonly int[] _whisperBuffers = new int[3];
    private int _chargingDroneBuffer;
    private int _jumpscareStingBuffer;
    private readonly int[] _footstepBuffers = new int[3];

    private HorrorEntity.HorrorState _lastState = HorrorEntity.HorrorState.Hidden;
    private float _whisperCooldown;
    private float _heartbeatGain;
    private bool _jumpscarePlayed;
    private float _footstepTimer;
    private float _humGain;

    private const float WhisperCooldown = 5f;
    private const float HeartbeatMinProximity = 0.15f;

    public HorrorAudioLayer(AudioEngine engine)
    {
        _engine = engine;
    }

    public void GenerateBuffers()
    {
        _proximityHumBuffer = AudioGenerator.GenerateProximityHumBuffer();
        _heartbeatBuffer = AudioGenerator.GenerateHeartbeatBuffer();
        for (int i = 0; i < _whisperBuffers.Length; i++)
            _whisperBuffers[i] = AudioGenerator.GenerateWhisperStingerBuffer(i);
        _chargingDroneBuffer = AudioGenerator.GenerateChargingDroneBuffer();
        _jumpscareStingBuffer = AudioGenerator.GenerateJumpscareStingBuffer();
        for (int i = 0; i < _footstepBuffers.Length; i++)
            _footstepBuffers[i] = AudioGenerator.GenerateFootstepBuffer(i);
    }

    public void Update(float dt, HorrorSpawner spawner, Camera camera, BallPhysics ball)
    {
        if (!_engine.Initialized) return;

        float proximity = spawner.EntityProximity;
        var entity = spawner.ActiveEntity;
        var currentState = entity?.State ?? HorrorEntity.HorrorState.Hidden;

        // ── Proximity hum — non-spatial ("в голове") ──
        bool humActive = _engine.IsSourcePlaying(AudioEngine.SrcHorrorHum);
        float targetHumGain = proximity > 0.05f ? Math.Clamp(proximity * 0.9f, 0f, 0.9f) : 0f;
        _humGain += (targetHumGain - _humGain) * dt * 2f;

        if (_humGain > 0.01f)
        {
            if (!humActive)
                _engine.PlayLoop(AudioEngine.SrcHorrorHum, _proximityHumBuffer, 0, 0, 0, _humGain, spatial: false);
            else
                _engine.SetSourceGain(AudioEngine.SrcHorrorHum, _humGain);
        }
        else if (humActive)
        {
            _engine.SetSourceGain(AudioEngine.SrcHorrorHum, 0f);
        }

        // ── Heartbeat — non-spatial ──
        bool hbActive = _engine.IsSourcePlaying(AudioEngine.SrcHorrorHeartbeat);
        if (proximity > HeartbeatMinProximity)
        {
            float targetGain = Math.Clamp((proximity - HeartbeatMinProximity) / 0.85f * 0.8f, 0f, 0.8f);
            _heartbeatGain += (targetGain - _heartbeatGain) * dt * 3f;
            if (!hbActive)
                _engine.PlayLoop(AudioEngine.SrcHorrorHeartbeat, _heartbeatBuffer, 0, 0, 0, _heartbeatGain, spatial: false);
            else
                _engine.SetSourceGain(AudioEngine.SrcHorrorHeartbeat, _heartbeatGain);
            float pitch = 1f + proximity * 0.5f;
            _engine.SetSourcePitch(AudioEngine.SrcHorrorHeartbeat, pitch);
        }
        else
        {
            _heartbeatGain *= MathF.Exp(-3f * dt);
            if (hbActive)
                _engine.SetSourceGain(AudioEngine.SrcHorrorHeartbeat, _heartbeatGain);
        }

        // ── Charging drone — non-spatial ──
        bool chargeActive = _engine.IsSourcePlaying(AudioEngine.SrcHorrorCharge);
        if (currentState == HorrorEntity.HorrorState.Charging)
        {
            if (!chargeActive)
                _engine.PlayLoop(AudioEngine.SrcHorrorCharge, _chargingDroneBuffer, 0, 0, 0, 0.6f, spatial: false);
            float chargeProgress = entity != null
                ? Math.Clamp(entity.ChargeTimer / entity.ChargeDuration, 0f, 1f)
                : 0f;
            _engine.SetSourceGain(AudioEngine.SrcHorrorCharge, 0.3f + chargeProgress * 0.7f);
            _engine.SetSourcePitch(AudioEngine.SrcHorrorCharge, 1f + chargeProgress * 1.5f);

            // Шаги сущности — spatial от позиции сущности
            _footstepTimer -= dt;
            if (_footstepTimer <= 0f && entity != null)
            {
                _footstepTimer = 0.4f - chargeProgress * 0.2f;
                PlayFootstep(entity.PosX, entity.PosY, entity.PosZ);
            }
        }
        else if (chargeActive)
        {
            _engine.StopSource(AudioEngine.SrcHorrorCharge);
        }

        // ── Whisper stinger — non-spatial ──
        _whisperCooldown -= dt;
        if (currentState == HorrorEntity.HorrorState.Watched
            && _lastState != HorrorEntity.HorrorState.Watched
            && _whisperCooldown <= 0f)
        {
            PlayWhisperStinger();
            _whisperCooldown = WhisperCooldown;
        }

        // ── Jumpscare sting — non-spatial, максимальная громкость ──
        if (currentState == HorrorEntity.HorrorState.Jumpscare && !_jumpscarePlayed)
        {
            PlayJumpscareSting();
            _jumpscarePlayed = true;
        }

        if (entity == null || !entity.IsActive)
            _jumpscarePlayed = false;

        _lastState = currentState;
    }

    private void PlayWhisperStinger()
    {
        int variant = Random.Shared.Next(_whisperBuffers.Length);
        _engine.PlayOneShot(_whisperBuffers[variant], 0, 0, 0, 0.7f, 1f, spatial: false);
    }

    private void PlayJumpscareSting()
    {
        _engine.PlayOneShot(_jumpscareStingBuffer, 0, 0, 0, 1.5f, 1f, spatial: false);
    }

    private void PlayFootstep(float x, float y, float z)
    {
        int variant = Random.Shared.Next(_footstepBuffers.Length);
        _engine.PlayOneShot(_footstepBuffers[variant], x, y, z, 0.4f, 1f, spatial: true);
    }

    public void StopAll()
    {
        _engine.StopSource(AudioEngine.SrcHorrorHum);
        _engine.StopSource(AudioEngine.SrcHorrorHeartbeat);
        _engine.StopSource(AudioEngine.SrcHorrorCharge);
        _heartbeatGain = 0f;
    }
}