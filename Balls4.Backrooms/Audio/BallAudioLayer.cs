using Balls4.Backrooms.Physics;

namespace Balls4.Backrooms.Audio;

/// <summary>
/// Звуки мяча (моток тряпок): приземление, пинок, катание.
/// Все звуки — non-spatial ("в голове"), приглушённые.
/// </summary>
internal sealed class BallAudioLayer
{
    private readonly AudioEngine _engine;

    private readonly int[] _landingBuffers = new int[5];
    private readonly int[] _kickBuffers = new int[3];
    private readonly int[] _rollingBuffers = new int[2];

    private bool _rollingActive;
    private bool _wasGrounded;
    private float _prevVY;
    private float _rollingSmooth;
    private bool _rollingFading;
    private float _rollingGrace; // защита от дёргания при кратком отскоке

    private const float LandingThreshold = 0.3f;
    private const float MaxLandingVelocity = 15f;

    public BallAudioLayer(AudioEngine engine)
    {
        _engine = engine;
    }

    public void GenerateBuffers()
    {
        for (int i = 0; i < _landingBuffers.Length; i++)
            _landingBuffers[i] = AudioGenerator.GenerateLandingBuffer(i);
        for (int i = 0; i < _kickBuffers.Length; i++)
            _kickBuffers[i] = AudioGenerator.GenerateKickBuffer(i);
        for (int i = 0; i < _rollingBuffers.Length; i++)
            _rollingBuffers[i] = AudioGenerator.GenerateRollingBuffer(i);
    }

    public void Update(float dt, BallPhysics ball)
    {
        if (!_engine.Initialized) return;

        if (ball.IsGrounded && !_wasGrounded && _prevVY < -LandingThreshold)
        {
            float impactForce = Math.Clamp(MathF.Abs(_prevVY) / MaxLandingVelocity, 0f, 1f);
            PlayLanding(impactForce);
        }

        float hspeed = MathF.Sqrt(ball.Vx * ball.Vx + ball.Vz * ball.Vz);
        bool shouldRoll = ball.IsGrounded && hspeed > 0.5f;

        if (shouldRoll && !_rollingActive && !_rollingFading)
            StartRolling();

        if (!shouldRoll && _rollingActive && !_rollingFading)
        {
            _rollingGrace += dt;
            if (_rollingGrace > 0.2f) // 200ms grace перед fade-out
                _rollingFading = true;
        }
        else if (shouldRoll)
        {
            _rollingGrace = 0f;
            if (_rollingFading)
                _rollingFading = false; // мяч вернулся на землю — отменяем затухание
        }

        if (_rollingActive && !_rollingFading)
        {
            float t = Math.Clamp(hspeed / World.MaxHSpeed, 0f, 1f);
            float targetVol = 0.014f + t * t * (0.175f - 0.014f);
            _rollingSmooth += (targetVol - _rollingSmooth) * 0.1f;
            _engine.SetSourceGain(AudioEngine.SrcBallRolling, _rollingSmooth);
        }

        if (_rollingFading)
        {
            _rollingSmooth -= dt * 0.5f;
            if (_rollingSmooth <= 0f)
            {
                StopRolling();
                _rollingFading = false;
            }
            else
            {
                _engine.SetSourceGain(AudioEngine.SrcBallRolling, _rollingSmooth);
            }
        }

        _wasGrounded = ball.IsGrounded;
        _prevVY = ball.Vy;
    }

    private void PlayLanding(float impactForce)
    {
        float gain = 0.14f + impactForce * 0.35f;
        int variant = Random.Shared.Next(_landingBuffers.Length);
        _engine.PlayOneShot(_landingBuffers[variant], 0, 0, 0, gain, 1f, spatial: false);
    }

    public void PlayKick()
    {
        int variant = Random.Shared.Next(_kickBuffers.Length);
        _engine.PlayOneShot(_kickBuffers[variant], 0, 0, 0, 0.42f, 1f, spatial: false);
    }

    private void StartRolling()
    {
        int variant = Random.Shared.Next(_rollingBuffers.Length);
        _engine.PlayLoop(AudioEngine.SrcBallRolling, _rollingBuffers[variant],
            0, 0, 0, 0.014f, spatial: false);
        _rollingActive = true;
        _rollingSmooth = 0.014f;
    }

    private void StopRolling()
    {
        _engine.StopSource(AudioEngine.SrcBallRolling);
        _rollingActive = false;
        _rollingSmooth = 0f;
    }
}
