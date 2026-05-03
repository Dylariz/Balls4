using Balls4.Backrooms.Physics;
using Balls4.Backrooms.Rendering;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Абстрактная база для хоррор-сущностей. Конечный автомат,
/// обнаружение взгляда (с проверкой стены), billboard-поворот к камере,
/// grace period, автреспавн поблизости если игрок не замечает.
/// </summary>
internal abstract class HorrorEntity
{
    public enum HorrorState
    {
        Hidden,
        Idle,
        Watched,
        Charging,
        Jumpscare,
        Dissolving
    }

    // -- Общее состояние ---------------------------------------------------

    public float PosX, PosY, PosZ;
    public float Alpha = 1f;
    public HorrorState State = HorrorState.Hidden;
    public bool IsActive = true;

    public float GazeTimer;
    public float ChargeDuration;
    public float ChargeTimer;
    public float StartPosX, StartPosY, StartPosZ;
    public float TargetPosX, TargetPosY, TargetPosZ;

    // Grace period после отвода взгляда
    private float _graceTimer;
    private const float GraceDuration = 1.5f;

    // Сколько gaze-прогресса "помним"
    private float _preservedGaze;

    // Время в Idle без перехода в Watched — для автреспавна
    public float IdleTimer;

    // Ждёт респавн (Spawner подхватит)
    public bool NeedsReposition;

    // Кулдаун перед следующей попыткой репозиции (ставится спавнером при фейле)
    public float RepositionCooldown;

    // Игрок хоть раз посмотрел на монстра (Idle→Watched)
    public bool WasSeenByPlayer;

    // -- Абстрактные методы ------------------------------------------------

    public abstract void OnInitialize();
    public abstract void DrawIdle(float time);
    public abstract void DrawWatched(float time, float gazeProgress);
    public abstract void DrawCharging(float time, float chargeProgress);
    public abstract float GetGazeThreshold();
    public abstract float GetChargeSpeed();
    public abstract void OnTriggerJumpscare();

    // -- Обнаружение взгляда -----------------------------------------------

    private static float DotLook(float camRotY, float camEyeX, float camEyeY, float camEyeZ,
        float entityX, float entityY, float entityZ)
    {
        float yRad = camRotY * MathF.PI / 180f;
        float fwdX = MathF.Sin(yRad);
        float fwdZ = -MathF.Cos(yRad);

        float dx = entityX - camEyeX;
        float dy = entityY - camEyeY;
        float dz = entityZ - camEyeZ;
        float len = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        if (len < 0.001f) return 1f;
        dx /= len;
        dy /= len;
        dz /= len;

        return fwdX * dx + fwdZ * dz;
    }

    private static bool IsVisibleFromCamera(Camera camera, BackroomsLevel level,
        float entityX, float entityY, float entityZ)
    {
        return !level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ,
            entityX, entityY, entityZ);
    }

    // -- Расстояние от камеры в XZ -----------------------------------------

    public float DistToCameraXZ(float camEyeX, float camEyeZ)
    {
        float dx = PosX - camEyeX;
        float dz = PosZ - camEyeZ;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    // -- Респавн в новую позицию (вызывает Spawner) ------------------------

    public void Reposition(float x, float y, float z)
    {
        PosX = x;
        PosY = y;
        PosZ = z;
        State = HorrorState.Hidden;
        IdleTimer = 0f;
        Alpha = 1f;
        NeedsReposition = false;
    }

    // -- Update ------------------------------------------------------------

    public void Update(float dt, Camera camera, BackroomsLevel level, BallPhysics ball)
    {
        if (!IsActive) return;

        float dot = DotLook(camera.RotY, camera.EyeX, camera.EyeY, camera.EyeZ,
            PosX, PosY, PosZ);
        bool visible = IsVisibleFromCamera(camera, level, PosX, PosY + 2f, PosZ);
        float distToCam = DistToCameraXZ(camera.EyeX, camera.EyeZ);

        switch (State)
        {
            case HorrorState.Hidden:
                if (dot < 0.3f)
                    State = HorrorState.Idle;

                // Слишком далеко — нужен респавн ближе
                if (distToCam > 40f)
                    NeedsReposition = true;
                break;

            case HorrorState.Idle:
                if (dot > 0.7f && visible)
                {
                    State = HorrorState.Watched;
                    WasSeenByPlayer = true;
                    GazeTimer = _preservedGaze;
                    _graceTimer = 0f;
                    IdleTimer = 0f;
                }
                else
                {
                    IdleTimer += dt;
                    // 15с в Idle и никто не посмотрел — пододвинуть ближе
                    if (IdleTimer > 25f)
                        NeedsReposition = true;
                    // Уехал далеко
                    if (distToCam > 40f)
                        NeedsReposition = true;
                }

                break;

            case HorrorState.Watched:
                if (dot > 0.5f && visible)
                {
                    GazeTimer += dt;
                    _preservedGaze = GazeTimer;
                    _graceTimer = 0f;

                    if (GazeTimer >= GetGazeThreshold())
                    {
                        State = HorrorState.Charging;
                        StartPosX = PosX;
                        StartPosY = PosY;
                        StartPosZ = PosZ;
                        TargetPosX = ball.X;
                        TargetPosY = ball.Y;
                        TargetPosZ = ball.Z;
                        float dist = MathF.Sqrt(
                            (TargetPosX - StartPosX) * (TargetPosX - StartPosX) +
                            (TargetPosY - StartPosY) * (TargetPosY - StartPosY) +
                            (TargetPosZ - StartPosZ) * (TargetPosZ - StartPosZ));
                        ChargeDuration = Math.Clamp(dist / GetChargeSpeed(), 0.5f, 1.0f);
                        ChargeTimer = 0f;
                    }
                }
                else
                {
                    _graceTimer += dt;
                    float decayRate = dot < 0.3f ? 0.5f : 0.2f;
                    _preservedGaze = Math.Max(0f, _preservedGaze - dt * decayRate * GetGazeThreshold());

                    if (_graceTimer >= GraceDuration)
                    {
                        State = HorrorState.Dissolving;
                    }
                }

                break;

            case HorrorState.Charging:
                ChargeTimer += dt;
                float progress = Math.Clamp(ChargeTimer / ChargeDuration, 0f, 1f);
                float easeIn = progress * progress;
                PosX = StartPosX + (TargetPosX - StartPosX) * easeIn;
                PosY = StartPosY + (TargetPosY - StartPosY) * easeIn;
                PosZ = StartPosZ + (TargetPosZ - StartPosZ) * easeIn;

                if (progress >= 1f)
                {
                    State = HorrorState.Jumpscare;
                    OnTriggerJumpscare();
                }

                break;

            case HorrorState.Dissolving:
                Alpha -= dt / 1.0f;
                if (Alpha <= 0f)
                {
                    Alpha = 0f;
                    IsActive = false;
                    _preservedGaze = 0f;
                }

                break;

            case HorrorState.Jumpscare:
                break;
        }
    }

    // -- Draw --------------------------------------------------------------

    public void Draw(float time, float camEyeX, float camEyeZ)
    {
        if (!IsActive) return;
        if (State == HorrorState.Jumpscare) return;

        GL.PushMatrix();
        GL.Translate(PosX, PosY, PosZ);

        float dx = camEyeX - PosX;
        float dz = camEyeZ - PosZ;
        float yawDeg = MathF.Atan2(dx, dz) * 180f / MathF.PI;
        GL.Rotate(yawDeg, 0f, 1f, 0f);

        switch (State)
        {
            case HorrorState.Hidden:
                break;
            case HorrorState.Idle:
                DrawIdle(time);
                break;
            case HorrorState.Watched:
                DrawWatched(time, GazeTimer / GetGazeThreshold());
                break;
            case HorrorState.Charging:
                DrawCharging(time, Math.Clamp(ChargeTimer / ChargeDuration, 0f, 1f));
                break;
            case HorrorState.Dissolving:
                DrawIdle(time);
                break;
        }

        GL.PopMatrix();
    }
}