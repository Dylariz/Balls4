using Balls4.Backrooms.Physics;
using Balls4.Backrooms.Rendering;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Абстрактная база для хоррор-сущностей. Конечный автомат,
/// обнаружение взгляда (с проверкой стены), billboard-поворот к камере.
///
/// Правила взгляда:
///   GazeTimer < DissolveThreshold (~1.5с) + отвод → Idle (монстр жив, продолжает преследовать)
///   DissolveThreshold ≤ GazeTimer < GazeThreshold (~3.5с) + отвод → Dissolving (умирает, ролл нового)
///   GazeTimer ≥ GazeThreshold (~3.5с) → Charging → Jumpscare (агр, убивает игрока)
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

    private float _graceTimer;
    private const float GraceDuration = 1.5f;

    private float _preservedGaze;

    public float IdleTimer;

    public bool NeedsReposition;

    public float RepositionCooldown;

    public bool WasSeenByPlayer;

    // -- Абстрактные методы ------------------------------------------------

    public abstract void OnInitialize();
    public abstract void DrawIdle(float time, ref Matrix4 baseModel);
    public abstract void DrawWatched(float time, float gazeProgress, ref Matrix4 baseModel);
    public abstract void DrawCharging(float time, float chargeProgress, ref Matrix4 baseModel);

    /// <summary>Порог взгляда для растворения: смотрели дольше → отвод = смерть монстра.</summary>
    public abstract float GetDissolveThreshold();

    /// <summary>Порог взгляда для агра: смотрели дольше → Charging → Jumpscare.</summary>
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
        dz /= len;

        return fwdX * dx + fwdZ * dz;
    }

    private static bool IsVisibleFromCamera(Camera camera, BackroomsLevel level,
        float entityX, float entityY, float entityZ)
    {
        return !level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ,
            entityX, entityY, entityZ);
    }

    public float DistToCameraXZ(float camEyeX, float camEyeZ)
    {
        float dx = PosX - camEyeX;
        float dz = PosZ - camEyeZ;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    public void Reposition(float x, float y, float z)
    {
        PosX = x;
        PosY = y;
        PosZ = z;
        State = HorrorState.Hidden;
        IdleTimer = 0f;
        Alpha = 1f;
        NeedsReposition = false;
        GazeTimer = 0f;
        _preservedGaze = 0f;
    }

    private void Transition(HorrorState newState)
    {
        if (State == newState) return;
        if (World.DebugLog) Console.WriteLine($"[Horror] {State} -> {newState} (pos=({PosX:F1},{PosY:F1},{PosZ:F1}))");
        State = newState;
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
                    Transition(HorrorState.Idle);
                if (distToCam > 40f)
                    NeedsReposition = true;
                break;

            case HorrorState.Idle:
                if (dot > 0.7f && visible)
                {
                    Transition(HorrorState.Watched);
                    WasSeenByPlayer = true;
                    GazeTimer = _preservedGaze;
                    _graceTimer = 0f;
                    IdleTimer = 0f;
                }
                else
                {
                    IdleTimer += dt;
                    if (IdleTimer > 25f) NeedsReposition = true;
                    if (distToCam > 40f) NeedsReposition = true;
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
                        Transition(HorrorState.Charging);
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

                    if (_graceTimer >= GraceDuration)
                    {
                        // Decay только после grace — preservedGaze заморожен пока действует grace period
                        float decayRate = dot < 0.3f ? 0.5f : 0.2f;
                        _preservedGaze = Math.Max(0f, _preservedGaze - dt * decayRate * GetGazeThreshold());

                        float gazeAtBreak = _preservedGaze;

                        if (gazeAtBreak >= GetDissolveThreshold())
                        {
                            // Смотрели достаточно долго → монстр растворяется, ролл нового
                            Transition(HorrorState.Dissolving);
                        }
                        else
                        {
                            // Короткий взгляд → монстр жив, возвращается в Idle
                            Transition(HorrorState.Idle);
                            IdleTimer = 0f;
                        }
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
                    Transition(HorrorState.Jumpscare);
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
                    if (World.DebugLog) Console.WriteLine("[Horror] Entity dissolved — IsActive=false");
                }

                break;

            case HorrorState.Jumpscare:
                break;
        }
    }

    // -- Draw --------------------------------------------------------------

    public void Draw(float time, float camEyeX, float camEyeZ,
        EntityShader? shader, ref Matrix4 baseModelMatrix)
    {
        if (!IsActive) return;
        if (State == HorrorState.Jumpscare) return;

        if (shader != null && shader.Ready)
        {
            shader.SetModelMatrix(ref baseModelMatrix);
        }

        switch (State)
        {
            case HorrorState.Hidden: break;
            case HorrorState.Idle: DrawIdle(time, ref baseModelMatrix); break;
            case HorrorState.Watched: DrawWatched(time, GazeTimer / GetGazeThreshold(), ref baseModelMatrix); break;
            case HorrorState.Charging: DrawCharging(time, Math.Clamp(ChargeTimer / ChargeDuration, 0f, 1f), ref baseModelMatrix); break;
            case HorrorState.Dissolving: DrawIdle(time, ref baseModelMatrix); break;
        }
    }

    /// <summary>Вычислить матрицу модели (billboard к камере).</summary>
    public Matrix4 GetModelMatrix(float camEyeX, float camEyeZ)
    {
        float dx = camEyeX - PosX;
        float dz = camEyeZ - PosZ;
        float yawDeg = MathF.Atan2(dx, dz) * 180f / MathF.PI;
        return Matrix4.CreateRotationY(yawDeg * MathF.PI / 180f)
               * Matrix4.CreateTranslation(PosX, PosY, PosZ);
    }
}