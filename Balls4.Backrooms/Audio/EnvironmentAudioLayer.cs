using Balls4.Backrooms.Rendering;

namespace Balls4.Backrooms.Audio;

/// <summary>
/// Окружающие звуки уровня: гул ламп, капание, потрескивание, шаги, далёкие двери.
/// События привязаны к позициям в уровне (лампы, пустые комнаты).
/// </summary>
internal sealed class EnvironmentAudioLayer
{
    private readonly AudioEngine _engine;

    // Буферы
    private int _lampHumBuffer;
    private readonly int[] _dripBuffers = new int[4];
    private readonly int[] _crackleBuffers = new int[3];
    private readonly int[] _distantDoorBuffers = new int[2];

    // Таймеры событий
    private float _dripTimer;
    private float _crackleTimer;
    private float _doorTimer;
    private bool _lampHumActive;

    private const float DripMinInterval = 3f;
    private const float DripMaxInterval = 12f;
    private const float CrackleMinInterval = 6f;
    private const float CrackleMaxInterval = 20f;
    private const float DoorMinInterval = 25f;
    private const float DoorMaxInterval = 80f;

    public EnvironmentAudioLayer(AudioEngine engine)
    {
        _engine = engine;
    }

    public void GenerateBuffers()
    {
        _lampHumBuffer = AudioGenerator.GenerateLampHumBuffer();
        for (int i = 0; i < _dripBuffers.Length; i++)
            _dripBuffers[i] = AudioGenerator.GenerateDripBuffer(i);
        for (int i = 0; i < _crackleBuffers.Length; i++)
            _crackleBuffers[i] = AudioGenerator.GenerateCrackleBuffer(i);
        for (int i = 0; i < _distantDoorBuffers.Length; i++)
            _distantDoorBuffers[i] = AudioGenerator.GenerateDistantDoorBuffer(i);
        ResetTimers();
    }

    /// <summary>Вызывать каждый кадр.</summary>
    public void Update(float dt, BackroomsLevel level, float camX, float camY, float camZ)
    {
        if (!_engine.Initialized) return;

        // ── Гул лампы: привязан к ближайшей лампе ──
        UpdateLampHum(level, camX, camY, camZ);

        // ── Капание ──
        _dripTimer -= dt;
        if (_dripTimer <= 0f)
        {
            PlayDrip(camX, camY, camZ);
            _dripTimer = DripMinInterval + (float)Random.Shared.NextDouble() * (DripMaxInterval - DripMinInterval);
        }

        // ── Потрескивание ──
        _crackleTimer -= dt;
        if (_crackleTimer <= 0f)
        {
            PlayCrackle(camX, camY, camZ);
            _crackleTimer = CrackleMinInterval + (float)Random.Shared.NextDouble() * (CrackleMaxInterval - CrackleMinInterval);
        }

        // ── Далёкая дверь ──
        _doorTimer -= dt;
        if (_doorTimer <= 0f)
        {
            PlayDistantDoor(camX, camY, camZ);
            _doorTimer = DoorMinInterval + (float)Random.Shared.NextDouble() * (DoorMaxInterval - DoorMinInterval);
        }
    }

    private void UpdateLampHum(BackroomsLevel level, float camX, float camY, float camZ)
    {
        // Найти ближайшую лампу
        var positions = level.GetLightPositions();
        float bestDist = float.MaxValue;
        float lx = camX, ly = camY + 2f, lz = camZ;
        int lightCount = positions.Length / 4;
        for (int i = 0; i < lightCount; i++)
        {
            float px = positions[i * 4];
            float py = positions[i * 4 + 1];
            float pz = positions[i * 4 + 2];
            float dx = px - camX, dz = pz - camZ;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist < bestDist)
            {
                bestDist = dist;
                lx = px; ly = py; lz = pz;
            }
        }

        // Лампа слишком далеко — не слышно
        if (bestDist > 20f)
        {
            if (_lampHumActive)
            {
                _engine.SetSourceGain(AudioEngine.SrcLampHum, 0f);
            }
            return;
        }

        float gain = Math.Clamp(0.25f * (1f - bestDist / 20f), 0f, 0.25f);

        if (!_lampHumActive)
        {
            _engine.PlayLoop(AudioEngine.SrcLampHum, _lampHumBuffer, lx, ly, lz, gain);
            _lampHumActive = true;
        }
        else
        {
            _engine.SetSourcePosition(AudioEngine.SrcLampHum, lx, ly, lz);
            _engine.SetSourceGain(AudioEngine.SrcLampHum, gain);
        }
    }

    private void PlayDrip(float camX, float camY, float camZ)
    {
        int variant = Random.Shared.Next(_dripBuffers.Length);
        // Капает где-то рядом, но не точно в камере
        float dx = (Random.Shared.NextSingle() - 0.5f) * 12f;
        float dz = (Random.Shared.NextSingle() - 0.5f) * 12f;
        _engine.PlayOneShot(_dripBuffers[variant], camX + dx, camY + 2f, camZ + dz, 0.35f, 1f);
    }

    private void PlayCrackle(float camX, float camY, float camZ)
    {
        int variant = Random.Shared.Next(_crackleBuffers.Length);
        float dx = (Random.Shared.NextSingle() - 0.5f) * 8f;
        float dz = (Random.Shared.NextSingle() - 0.5f) * 8f;
        _engine.PlayOneShot(_crackleBuffers[variant], camX + dx, camY + 2f, camZ + dz, 0.3f, 1f);
    }

    private void PlayDistantDoor(float camX, float camY, float camZ)
    {
        int variant = Random.Shared.Next(_distantDoorBuffers.Length);
        // Далёкая дверь — за 30-50м
        float dx = (Random.Shared.NextSingle() - 0.5f) * 40f;
        float dz = (Random.Shared.NextSingle() - 0.5f) * 40f;
        _engine.PlayOneShot(_distantDoorBuffers[variant], camX + dx, camY, camZ + dz, 0.5f, 1f);
    }

    private void ResetTimers()
    {
        _dripTimer = DripMinInterval + (float)Random.Shared.NextDouble() * 10f;
        _crackleTimer = CrackleMinInterval + (float)Random.Shared.NextDouble() * 15f;
        _doorTimer = DoorMinInterval + (float)Random.Shared.NextDouble() * 60f;
    }

    public void StopAll()
    {
        if (_lampHumActive)
        {
            _engine.StopSource(AudioEngine.SrcLampHum);
            _lampHumActive = false;
        }
    }
}
