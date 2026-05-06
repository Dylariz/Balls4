using Balls4.Backrooms.Physics;
using Balls4.Backrooms.Rendering;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Спавн хоррор-сущностей: близко к игроку, за углами, в коридорах этой же комнаты.
/// Если мяч стоит >30с — спавн за спиной. После смерти — гарантированный респавн.
/// Шанс спавна эскалирует +5% за каждый фейл, пока не выпадет.
/// </summary>
internal sealed class HorrorSpawner
{
    private HorrorEntity? _entity;
    private bool _needsGlInit;
    private readonly JumpscareOverlay _overlay = new();
    private readonly HorrorParticles _particles = new();
    private EntityShader? _entityShader;
    private float _timer;
    private bool _jumpscareActive;
    private bool _flashFrame;
    private bool _fadingOut;
    private bool _guaranteedRespawn;

    private const float MaxSpawnDist = 15000f;
    private const float BaseSpawnChance = 0.05f;
    private const float MaxSpawnChance = 0.5f;
    private const float SpawnChanceBonusPerFail = 0.02f;

    // Минимальная высота помещения для спавна монстра (~4.1м рост + запас)
    private const float MinClearance = 4.5f;

    // Направление движения мяча (сглаженное)
    private float _prevBallX, _prevBallZ;
    private float _moveDirX, _moveDirZ;
    private bool _hasMoveDir;

    // Время неподвижности мяча
    private float _lastBallX, _lastBallZ;

    // Кулдаун между репозициями
    private float _repositionTimer;

    // Эскалация шанса спавна: каждый фейл +5%
    private int _consecutiveSpawnFailures;

    // Счётчик фейлов репозиции (прежде чем убить сущность)
    private int _repositionFailCount;
    private const int MaxRepositionFails = 3;

    public bool WantsJumpscare => _jumpscareActive;
    public bool WantsScreenTint => _entity is { State: HorrorEntity.HorrorState.Charging };
    public HorrorEntity? ActiveEntity => _entity;

    public float ScreenTintAlpha
    {
        get
        {
            if (_entity is { State: HorrorEntity.HorrorState.Charging })
                return Math.Clamp(_entity.ChargeTimer / _entity.ChargeDuration, 0f, 1f) * 0.3f;
            return 0f;
        }
    }

    public float EntityProximity
    {
        get
        {
            if (_entity == null || !_entity.IsActive) return 0f;
            return _entity.State switch
            {
                HorrorEntity.HorrorState.Idle => 0.15f,
                HorrorEntity.HorrorState.Watched => 0.4f,
                HorrorEntity.HorrorState.Charging => Math.Clamp(_entity.ChargeTimer / _entity.ChargeDuration, 0f, 1f),
                _ => 0f
            };
        }
    }

    public void Initialize()
    {
        _overlay.OnInitialize();
    }

    public void SetParticleShader(ParticleShader shader)
    {
        _particles.SetShader(shader);
    }

    public void SetEntityShader(EntityShader shader)
    {
        _entityShader = shader;
    }

    private static HorrorEntity CreateEntity() => new WatcherEntity();

    private float SpawnChance(float ballDist)
    {
        float t = Math.Clamp(ballDist / MaxSpawnDist, 0f, 1f);
        float baseChance = BaseSpawnChance + (0.5f - BaseSpawnChance) * t;
        float bonus = _consecutiveSpawnFailures * SpawnChanceBonusPerFail;
        return Math.Clamp(baseChance + bonus, 0f, MaxSpawnChance);
    }

    private static bool HasEnoughClearance(BackroomsLevel level, float x, float floorY, float z)
    {
        float ceilY = level.GetCeilingY(x, floorY, z);
        return ceilY - floorY >= MinClearance;
    }

    /// <summary>Направление движения (XZ). Fallthrough на камеру.</summary>
    private (float x, float z) GetMovementDir(Camera camera)
    {
        if (_hasMoveDir)
            return (_moveDirX, _moveDirZ);
        return camera.ForwardXZ();
    }

    // -- Update ------------------------------------------------------------

    public void Update(float dt, BallPhysics ball, Camera camera, BackroomsLevel level)
    {
        // Трекинг направления движения
        float dx = ball.X - _prevBallX;
        float dz = ball.Z - _prevBallZ;
        float moveLen = MathF.Sqrt(dx * dx + dz * dz);
        if (moveLen > 0.05f)
        {
            float nx = dx / moveLen, nz = dz / moveLen;
            if (_hasMoveDir)
            {
                _moveDirX = _moveDirX * 0.85f + nx * 0.15f;
                _moveDirZ = _moveDirZ * 0.85f + nz * 0.15f;
                float len = MathF.Sqrt(_moveDirX * _moveDirX + _moveDirZ * _moveDirZ);
                if (len > 0.001f)
                {
                    _moveDirX /= len;
                    _moveDirZ /= len;
                }
            }
            else
            {
                _moveDirX = nx;
                _moveDirZ = nz;
                _hasMoveDir = true;
            }
        }

        _prevBallX = ball.X;
        _prevBallZ = ball.Z;

        // Трекинг неподвижности мяча
        float idleDx = ball.X - _lastBallX;
        float idleDz = ball.Z - _lastBallZ;
        if (idleDx * idleDx + idleDz * idleDz > 0.5f)
        {
            _lastBallX = ball.X;
            _lastBallZ = ball.Z;
        }
        else
        {
        }

        if (_jumpscareActive)
            return;

        if (_entity is { State: HorrorEntity.HorrorState.Jumpscare } && !_jumpscareActive)
        {
            _jumpscareActive = true;
            _flashFrame = true;
            camera.ForceLookAt(_entity.PosX, _entity.PosY + 2f, _entity.PosZ);
            return;
        }

        // Обновление активной сущности
        if (_entity != null)
        {
            _entity.Update(dt, camera, level, ball);

            float intensity = _entity.State == HorrorEntity.HorrorState.Watched
                ? _entity.GazeTimer / _entity.GetGazeThreshold()
                : _entity.State == HorrorEntity.HorrorState.Charging
                    ? Math.Clamp(_entity.ChargeTimer / _entity.ChargeDuration, 0f, 1f)
                    : 0f;
            _particles.Update(dt, _entity.PosX, _entity.PosY, _entity.PosZ,
                _entity.State, intensity, camera.EyeX, camera.EyeZ);

            _repositionTimer -= dt;

            if (_entity.NeedsReposition && _entity.IsActive)
            {
                if (_repositionTimer > 0f)
                {
                    // Ждём кулдаун
                }
                else if (_entity.RepositionCooldown > 0f)
                {
                    _entity.RepositionCooldown -= dt;
                }
                else
                {
                    bool ok = TryFindSpawnPosition(camera, level, ball,
                        out float rx, out float ry, out float rz);

                    if (ok)
                    {
                        _entity.Reposition(rx, ry, rz);
                        _repositionTimer = 15f;
                        _repositionFailCount = 0;
                        if (World.DebugLog)
                            Console.WriteLine(
                                $"[Horror] REPOSITIONED to ({rx:F1}, {ry:F1}, {rz:F1}) — dist={_entity.DistToCameraXZ(camera.EyeX, camera.EyeZ):F1}");
                    }
                    else
                    {
                        _repositionFailCount++;
                        if (_entity.WasSeenByPlayer && _repositionFailCount >= MaxRepositionFails)
                        {
                            if (World.DebugLog) Console.WriteLine($"[Horror] Reposition failed {_repositionFailCount}x — killing entity");
                            _entity.IsActive = false;
                        }
                        else
                        {
                            _entity.RepositionCooldown = 3f;
                            _entity.NeedsReposition = false;
                            if (World.DebugLog) Console.WriteLine($"[Horror] Reposition failed ({_repositionFailCount}/{MaxRepositionFails}) — retry 3s");
                        }
                    }
                }
            }

            if (!_entity.IsActive)
            {
                if (!_fadingOut)
                {
                    _particles.StartFadeOut();
                    _fadingOut = true;
                    _guaranteedRespawn = true;
                }

                _entity = null;
            }
            else
            {
                return;
            }
        }

        // Fadeout партиклов после смерти монстра
        if (_fadingOut)
        {
            _particles.Update(dt, 0f, 0f, 0f, HorrorEntity.HorrorState.Hidden, 0f, camera.EyeX, camera.EyeZ);
            if (_particles.IsFadeDone)
            {
                if (World.DebugLog) Console.WriteLine("[Horror] Fadeout done — spawn cycle resumes");
                _fadingOut = false;
            }

            if (_fadingOut)
                return;
        }

        // Таймер спавна
        float spawnInterval = _guaranteedRespawn ? 8f : 20f;
        _timer += dt;
        if (_timer < spawnInterval) return;
        _timer = 0f;

        float dist = MathF.Sqrt(ball.X * ball.X + ball.Z * ball.Z);
        float chance = SpawnChance(dist);

        if (_guaranteedRespawn)
        {
            chance = 1f;
            _guaranteedRespawn = false;
        }

        if (World.DebugLog) Console.WriteLine($"[Horror] Spawn check: dist={dist:F0} chance={chance:P0} streak={_consecutiveSpawnFailures}");

        if (Random.Shared.NextDouble() >= chance)
        {
            _consecutiveSpawnFailures++;
            return;
        }

        if (!TryFindSpawnPosition(camera, level, ball, out float sx, out float sy, out float sz))
        {
            _consecutiveSpawnFailures++;
            if (World.DebugLog) Console.WriteLine($"[Horror] Spawn position FAILED — streak={_consecutiveSpawnFailures}");
            return;
        }

        _consecutiveSpawnFailures = 0;

        var entity = CreateEntity();
        entity.PosX = sx;
        entity.PosY = sy;
        entity.PosZ = sz;
        entity.State = HorrorEntity.HorrorState.Hidden;

        if (World.DebugLog)
        {
            float spawnDist = entity.DistToCameraXZ(camera.EyeX, camera.EyeZ);
            Console.WriteLine($"[Horror] SPAWNED at ({sx:F1}, {sy:F1}, {sz:F1}) — dist={spawnDist:F1}");
        }

        _needsGlInit = true;
        _entity = entity;
        _repositionTimer = 15f;
        _repositionFailCount = 0;
    }

    // -- Единый поиск позиции (спавн + репозиция) -------------------------

    private bool TryFindSpawnPosition(Camera camera, BackroomsLevel level, BallPhysics ball,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;

        // 1. Комната/коридор из Level API (надёжные позиции внутри уровня)
        if (TrySpawnFromLevelData(camera, level, ball, out x, out y, out z))
            return true;

        // 2. За камерой (8-20м)
        if (TrySpawnBehindCamera(camera, level, out x, out y, out z))
            return true;

        // 3. Конус по движению (15-30м)
        var (moveX, moveZ) = GetMovementDir(camera);
        if (TrySpawnInFrontCone(camera, level, moveX, moveZ, 15f, 30f, out x, out y, out z))
            return true;

        // 4. Фоллбэк: любая точка рядом вне узкого FOV
        if (TrySpawnAnywhereNearby(camera, level, out x, out y, out z))
            return true;

        // 5. Ядерный фоллбэк: даже в FOV, но за стеной
        if (TrySpawnBehindWallOnly(camera, level, out x, out y, out z))
            return true;

        return false;
    }

    /// <summary>Позиция из комнат/коридоров Level API. Ослабленный FOV-фильтр.</summary>
    private bool TrySpawnFromLevelData(Camera camera, BackroomsLevel level, BallPhysics ball,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;

        var (fwdX, fwdZ) = camera.ForwardXZ();
        var (moveX, moveZ) = GetMovementDir(camera);

        // Попробуем комнаты
        var rooms = level.GetRoomCenters(ball.X, ball.Z, 60f);
        for (int attempt = 0; attempt < Math.Min(rooms.Count, 30); attempt++)
        {
            int idx = Random.Shared.Next(rooms.Count);
            var (cx, cy, cz, minY, maxY) = rooms[idx];

            if (maxY - minY < MinClearance) continue;

            float cdx = cx - camera.EyeX;
            float cdz = cz - camera.EyeZ;
            float clen = MathF.Sqrt(cdx * cdx + cdz * cdz);
            if (clen < 5f || clen > 45f) continue;

            // Проверяем видимость: стена ИЛИ вне центрального FOV
            if (IsPositionVisiblyClose(camera, fwdX, fwdZ, cx, cz, level, cy))
                continue;

            // Предпочтение — по движению игрока
            float moveDot = clen > 0.001f ? (moveX * cdx / clen + moveZ * cdz / clen) : 0f;
            if (moveDot > 0.1f && Random.Shared.NextDouble() > 0.8f) continue;
            if (moveDot < -0.3f && Random.Shared.NextDouble() > 0.25f) continue;

            x = cx;
            y = cy;
            z = cz;
            return true;
        }

        // Попробуем коридоры
        var corridors = level.GetCorridorCenters(ball.X, ball.Z, 60f);
        for (int attempt = 0; attempt < Math.Min(corridors.Count, 30); attempt++)
        {
            int idx = Random.Shared.Next(corridors.Count);
            var (cx, cy, cz, corrMinY, corrMaxY) = corridors[idx];

            if (corrMaxY - corrMinY < MinClearance) continue;

            float cdx = cx - camera.EyeX;
            float cdz = cz - camera.EyeZ;
            float clen = MathF.Sqrt(cdx * cdx + cdz * cdz);
            if (clen < 5f || clen > 35f) continue;

            if (IsPositionVisiblyClose(camera, fwdX, fwdZ, cx, cz, level, cy))
                continue;

            float moveDot = clen > 0.001f ? (moveX * cdx / clen + moveZ * cdz / clen) : 0f;
            if (moveDot > 0.1f && Random.Shared.NextDouble() > 0.85f) continue;

            x = cx;
            y = cy;
            z = cz;
            return true;
        }

        return false;
    }

    /// <summary>Видна ли точка из камеры прямо (без стены и в центре FOV)?</summary>
    private static bool IsPositionVisiblyClose(Camera camera, float fwdX, float fwdZ,
        float px, float pz, BackroomsLevel level, float floorY)
    {
        // В центральном конусе зрения (~±25°)? dot > 0.9
        float dx = px - camera.EyeX;
        float dz = pz - camera.EyeZ;
        float len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 0.001f) return true;
        float dot = fwdX * dx / len + fwdZ * dz / len;

        if (dot > 0.9f)
        {
            // Прямо по центру — стена обязательна
            return !level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ, px, floorY + 2f, pz);
        }

        // Не по центру — стена опциональна (периферия)
        return false;
    }

    /// <summary>За камерой, 8-20м. Без фильтра стены.</summary>
    private bool TrySpawnBehindCamera(Camera camera, BackroomsLevel level,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;
        var (fwdX, fwdZ) = camera.ForwardXZ();

        for (int i = 0; i < 24; i++)
        {
            float dist = 8f + (float)Random.Shared.NextDouble() * 14f;
            float spread = (float)(Random.Shared.NextDouble() - 0.5f) * MathF.PI * 0.85f;
            float backX = -fwdX, backZ = -fwdZ;
            float cosS = MathF.Cos(spread), sinS = MathF.Sin(spread);
            float dX = backX * cosS - backZ * sinS;
            float dZ = backX * sinS + backZ * cosS;

            float sx = camera.EyeX + dX * dist;
            float sz = camera.EyeZ + dZ * dist;
            float sy = level.GetFloorY(sx, -4f, sz);

            if (!level.IsInsideLevel(sx, sy, sz)) continue;
            if (!HasEnoughClearance(level, sx, sy, sz)) continue;

            float ddx = sx - camera.EyeX;
            float ddz = sz - camera.EyeZ;
            float len = MathF.Sqrt(ddx * ddx + ddz * ddz);
            if (len < 0.001f) continue;
            float dot = fwdX * ddx / len + fwdZ * ddz / len;
            if (dot > 0.0f) continue;

            x = sx;
            y = sy;
            z = sz;
            return true;
        }

        return false;
    }

    /// <summary>Конус по направлению движения, за стеной от камеры.</summary>
    private bool TrySpawnInFrontCone(Camera camera, BackroomsLevel level,
        float dirX, float dirZ, float minR, float maxR,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;

        for (int i = 0; i < 20; i++)
        {
            float r = minR + (float)Random.Shared.NextDouble() * (maxR - minR);
            float spread = ((float)Random.Shared.NextDouble() - 0.5f) * (MathF.PI * 0.75f);
            float cosS = MathF.Cos(spread), sinS = MathF.Sin(spread);
            float dX = dirX * cosS - dirZ * sinS;
            float dZ = dirX * sinS + dirZ * cosS;

            float sx = camera.EyeX + dX * r;
            float sz = camera.EyeZ + dZ * r;
            float sy = level.GetFloorY(sx, -4f, sz);

            if (!level.IsInsideLevel(sx, sy, sz)) continue;
            if (!HasEnoughClearance(level, sx, sy, sz)) continue;
            if (!level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ, sx, sy + 2f, sz))
                continue;

            x = sx;
            y = sy;
            z = sz;
            return true;
        }

        return false;
    }

    /// <summary>Фоллбэк: любая точка 5-35м от камеры, вне центрального FOV (±25°).</summary>
    private bool TrySpawnAnywhereNearby(Camera camera, BackroomsLevel level,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;
        var (fwdX, fwdZ) = camera.ForwardXZ();

        for (int i = 0; i < 40; i++)
        {
            float angle = (float)Random.Shared.NextDouble() * MathF.PI * 2f;
            float r = 5f + (float)Random.Shared.NextDouble() * 30f;
            float sx = camera.EyeX + MathF.Cos(angle) * r;
            float sz = camera.EyeZ + MathF.Sin(angle) * r;
            float sy = level.GetFloorY(sx, -4f, sz);

            if (!level.IsInsideLevel(sx, sy, sz)) continue;
            if (!HasEnoughClearance(level, sx, sy, sz)) continue;

            // Не в центре FOV (dot < 0.9 = ±25°)
            float ddx = sx - camera.EyeX;
            float ddz = sz - camera.EyeZ;
            float len = MathF.Sqrt(ddx * ddx + ddz * ddz);
            if (len < 0.001f) continue;
            float dot = fwdX * ddx / len + fwdZ * ddz / len;
            if (dot > 0.9f) continue;

            x = sx;
            y = sy;
            z = sz;
            return true;
        }

        return false;
    }

    /// <summary>Ядерный фоллбэк: любая точка за стеной, даже в FOV.</summary>
    private bool TrySpawnBehindWallOnly(Camera camera, BackroomsLevel level,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;

        for (int i = 0; i < 40; i++)
        {
            float angle = (float)Random.Shared.NextDouble() * MathF.PI * 2f;
            float r = 5f + (float)Random.Shared.NextDouble() * 30f;
            float sx = camera.EyeX + MathF.Cos(angle) * r;
            float sz = camera.EyeZ + MathF.Sin(angle) * r;
            float sy = level.GetFloorY(sx, -4f, sz);

            if (!level.IsInsideLevel(sx, sy, sz)) continue;
            if (!HasEnoughClearance(level, sx, sy, sz)) continue;
            if (!level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ, sx, sy + 2f, sz))
                continue;

            x = sx;
            y = sy;
            z = sz;
            return true;
        }

        return false;
    }

    // -- Рендеринг ---------------------------------------------------------

    public void Draw(float time, float camEyeX, float camEyeZ,
        ref Matrix4 projMatrix, ref Matrix4 viewMatrix, float[] lightPositions)
    {
        if (_needsGlInit && _entity != null)
        {
            _entity.OnInitialize();
            _needsGlInit = false;
            if (_entity is WatcherEntity w && _entityShader != null)
                w.SetShader(_entityShader);
        }

        bool useShader = _entityShader != null && _entityShader.Ready;
        if (useShader)
            _entityShader!.Begin(ref projMatrix, ref viewMatrix, lightPositions, lightPositions.Length / 4, camEyeX, 0f, camEyeZ);

        if (_entity != null)
        {
            Matrix4 modelMatrix = _entity.GetModelMatrix(camEyeX, camEyeZ);
            _entity.Draw(time, camEyeX, camEyeZ, _entityShader, ref modelMatrix);
        }

        if (useShader)
            _entityShader!.End();

        _particles.Draw(time, ref projMatrix, ref viewMatrix);
    }

    public void SetFlatColorShader(FlatColorShader shader)
    {
        _overlay.SetFlatColorShader(shader);
    }

    public void SetOverlayShader(OverlayShader shader)
    {
        _overlay.SetShader(shader);
    }

    public void DrawJumpscareOverlay(float time, bool flashFrame, ref Matrix4 projMatrix, ref Matrix4 viewMatrix)
    {
        if (!_jumpscareActive) return;

        _flashFrame = flashFrame;
        bool flash = _flashFrame;
        _flashFrame = false;
        _overlay.Draw(time, flash, ref projMatrix, ref viewMatrix);
    }
}