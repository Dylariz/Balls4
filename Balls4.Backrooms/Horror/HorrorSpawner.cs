using Balls4.Backrooms.Physics;
using Balls4.Backrooms.Rendering;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Спавн хоррор-сущностей: близко к игроку, за углами, в коридорах этой же комнаты.
/// Если мяч стоит >30с — спавн за спиной. После смерти — гарантированный респавн.
/// </summary>
internal sealed class HorrorSpawner
{
    private HorrorEntity? _entity;
    private bool _needsGlInit;
    private readonly JumpscareOverlay _overlay = new();
    private readonly HorrorParticles _particles = new();
    private float _timer;
    private bool _jumpscareActive;
    private bool _flashFrame;
    private bool _fadingOut;
    private bool _guaranteedRespawn;

    private const float MaxSpawnDist = 15000f;
    private const float BaseSpawnChance = 0.1f;
    private const float MaxSpawnChance = 0.5f;

    // Минимальная высота помещения для спавна монстра (~4.1м рост + запас)
    private const float MinClearance = 4.5f;

    // Направление движения мяча (сглаженное)
    private float _prevBallX, _prevBallZ;
    private float _moveDirX, _moveDirZ;
    private bool _hasMoveDir;

    // Время неподвижности мяча
    private float _ballIdleTime;
    private float _lastBallX, _lastBallZ;

    // Кулдаун между репозициями
    private float _repositionTimer;

    public bool WantsJumpscare => _jumpscareActive;
    public bool WantsScreenTint => _entity is { State: HorrorEntity.HorrorState.Charging };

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

    private static HorrorEntity CreateEntity() => new WatcherEntity();

    private static float SpawnChance(float ballDist)
    {
        float t = Math.Clamp(ballDist / MaxSpawnDist, 0f, 1f);
        return BaseSpawnChance + (MaxSpawnChance - BaseSpawnChance) * t;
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
                if (len > 0.001f) { _moveDirX /= len; _moveDirZ /= len; }
            }
            else
            {
                _moveDirX = nx; _moveDirZ = nz; _hasMoveDir = true;
            }
        }
        _prevBallX = ball.X; _prevBallZ = ball.Z;

        // Трекинг неподвижности мяча
        float idleDx = ball.X - _lastBallX;
        float idleDz = ball.Z - _lastBallZ;
        if (idleDx * idleDx + idleDz * idleDz > 0.5f)
        {
            _ballIdleTime = 0f;
            _lastBallX = ball.X; _lastBallZ = ball.Z;
        }
        else
        {
            _ballIdleTime += dt;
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
                    bool ok;
                    if (_ballIdleTime > 30f)
                        ok = TrySpawnBehindCamera(camera, level, ball, out float rx, out float ry, out float rz)
                             && SetReposition(rx, ry, rz);
                    else
                        ok = TryRepositionClose(camera, level, ball, out float rx, out float ry, out float rz)
                             && SetReposition(rx, ry, rz);

                    if (!ok)
                    {
                        if (_entity.WasSeenByPlayer)
                        {
                            Console.WriteLine("[Horror] Reposition failed (was seen) — killing entity");
                            _entity.IsActive = false;
                        }
                        else
                        {
                            _entity.RepositionCooldown = 5f;
                            _entity.NeedsReposition = false;
                            Console.WriteLine("[Horror] Reposition failed (not seen) — retry in 5s");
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
            if (!_particles.IsFullyFadedOut && _particles.HasFadeTimerExpired)
                _fadingOut = false;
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

        Console.WriteLine($"[Horror] Spawn check: dist={dist:F0} chance={chance:P0}");

        if (Random.Shared.NextDouble() >= chance) return;

        var entity = CreateEntity();
        bool spawned;

        // Мяч стоит >30с — за спиной
        if (_ballIdleTime > 30f)
            spawned = TrySpawnBehindCamera(camera, level, ball, out float sx, out float sy, out float sz)
                      && SetSpawn(entity, sx, sy, sz);
        else
            spawned = TrySpawnClose(camera, level, ball, out float sx2, out float sy2, out float sz2)
                      && SetSpawn(entity, sx2, sy2, sz2);

        if (!spawned)
        {
            Console.WriteLine("[Horror] Spawn FAILED — no valid position found");
            return;
        }

        Console.WriteLine($"[Horror] SPAWNED at ({entity.PosX:F1}, {entity.PosY:F1}, {entity.PosZ:F1}) — dist from cam={entity.DistToCameraXZ(camera.EyeX, camera.EyeZ):F1}");

        _needsGlInit = true;
        _entity = entity;
        _repositionTimer = 15f;

        bool SetReposition(float rx, float ry, float rz)
        {
            _entity.Reposition(rx, ry, rz);
            _repositionTimer = 15f;
            Console.WriteLine($"[Horror] REPOSITIONED to ({rx:F1}, {ry:F1}, {rz:F1}) — dist from cam={_entity.DistToCameraXZ(camera.EyeX, camera.EyeZ):F1}");
            return true;
        }

        bool SetSpawn(HorrorEntity e, float sx, float sy, float sz)
        {
            e.PosX = sx; e.PosY = sy; e.PosZ = sz;
            e.State = HorrorEntity.HorrorState.Hidden;
            return true;
        }
    }

    // -- Спавн близко: в этой же комнате за углом или в соседних коридорах ----

    private bool TrySpawnClose(Camera camera, BackroomsLevel level, BallPhysics ball,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;

        // 1. Соседняя комната за углом (по движению)
        if (TrySpawnInNearbyRoom(camera, level, ball, out x, out y, out z))
            return true;

        // 2. Коридор в этой/соседней комнате, за стеной от камеры
        if (TrySpawnInNearbyCorridor(camera, level, ball, out x, out y, out z))
            return true;

        // 3. За углом спереди по движению (15-25м)
        var (moveX, moveZ) = GetMovementDir(camera);
        if (TrySpawnInFrontCone(camera, level, moveX, moveZ, 15f, 25f, out x, out y, out z))
            return true;

        // 4. За камерой
        return TrySpawnBehindCamera(camera, level, ball, out x, out y, out z);
    }

    /// <summary>Соседняя комната за углом, 10-40м, за стеной от камеры, в направлении движения.</summary>
    private bool TrySpawnInNearbyRoom(Camera camera, BackroomsLevel level, BallPhysics ball,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;
        var rooms = level.GetRoomCenters(ball.X, ball.Z, 50f);
        if (rooms.Count == 0) return false;

        var (moveX, moveZ) = GetMovementDir(camera);

        for (int attempt = 0; attempt < Math.Min(rooms.Count, 20); attempt++)
        {
            int idx = Random.Shared.Next(rooms.Count);
            var (cx, cy, cz, minY, maxY) = rooms[idx];

            if (maxY - minY < MinClearance) continue;

            // Стена между камерой и точкой (монстр не виден)
            if (!level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ, cx, cy + 2f, cz))
                continue;

            float cdx = cx - camera.EyeX;
            float cdz = cz - camera.EyeZ;
            float clen = MathF.Sqrt(cdx * cdx + cdz * cdz);
            if (clen < 8f || clen > 40f) continue;

            // В направлении движения
            float moveDot = clen > 0.001f ? (moveX * cdx / clen + moveZ * cdz / clen) : 0f;
            if (moveDot > 0.1f && Random.Shared.NextDouble() > 0.75f) continue;
            if (moveDot < -0.3f && Random.Shared.NextDouble() > 0.2f) continue;

            x = cx; y = cy; z = cz;
            return true;
        }

        return false;
    }

    /// <summary>Коридор в ближайших чанках, за стеной от камеры, 8-30м.</summary>
    private bool TrySpawnInNearbyCorridor(Camera camera, BackroomsLevel level, BallPhysics ball,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;
        var corridors = level.GetCorridorCenters(ball.X, ball.Z, 50f);
        if (corridors.Count == 0) return false;

        var (moveX, moveZ) = GetMovementDir(camera);

        for (int attempt = 0; attempt < Math.Min(corridors.Count, 20); attempt++)
        {
            int idx = Random.Shared.Next(corridors.Count);
            var (cx, cy, cz, corrMinY, corrMaxY) = corridors[idx];

            if (corrMaxY - corrMinY < MinClearance) continue;

            // Стена между камерой и точкой (на высоте головы монстра)
            if (!level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ, cx, cy + 2f, cz))
                continue;

            float cdx = cx - camera.EyeX;
            float cdz = cz - camera.EyeZ;
            float clen = MathF.Sqrt(cdx * cdx + cdz * cdz);
            if (clen < 6f || clen > 30f) continue;

            // Предпочтение — в направлении движения
            float moveDot = clen > 0.001f ? (moveX * cdx / clen + moveZ * cdz / clen) : 0f;
            if (moveDot > 0.1f && Random.Shared.NextDouble() > 0.8f) continue;
            if (moveDot < -0.3f && Random.Shared.NextDouble() > 0.3f) continue;

            x = cx; y = cy; z = cz;
            return true;
        }

        return false;
    }

    /// <summary>Конус спереди по направлению, за стеной от камеры.</summary>
    private bool TrySpawnInFrontCone(Camera camera, BackroomsLevel level,
        float dirX, float dirZ, float minR, float maxR,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;

        for (int i = 0; i < 12; i++)
        {
            float r = minR + (float)Random.Shared.NextDouble() * (maxR - minR);
            float spread = ((float)Random.Shared.NextDouble() - 0.5f) * (MathF.PI * 0.67f);
            float cosS = MathF.Cos(spread), sinS = MathF.Sin(spread);
            float dX = dirX * cosS - dirZ * sinS;
            float dZ = dirX * sinS + dirZ * cosS;

            float sx = camera.EyeX + dX * r;
            float sz = camera.EyeZ + dZ * r;
            float sy = level.GetFloorY(sx, -3f, sz);

            if (!level.IsInsideLevel(sx, sy, sz)) continue;
            if (!HasEnoughClearance(level, sx, sy, sz)) continue;
            if (!level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ, sx, sy + 2f, sz))
                continue;

            x = sx; y = sy; z = sz;
            return true;
        }

        return false;
    }

    /// <summary>За камерой, 8-20м. Если мяч стоит — прямо за спиной.</summary>
    private bool TrySpawnBehindCamera(Camera camera, BackroomsLevel level, BallPhysics ball,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;
        var (fwdX, fwdZ) = camera.ForwardXZ();

        for (int i = 0; i < 12; i++)
        {
            float dist = 8f + (float)Random.Shared.NextDouble() * 12f;
            float spread = (float)(Random.Shared.NextDouble() - 0.5f) * MathF.PI * 0.8f;
            float backX = -fwdX, backZ = -fwdZ;
            float cosS = MathF.Cos(spread), sinS = MathF.Sin(spread);
            float dX = backX * cosS - backZ * sinS;
            float dZ = backX * sinS + backZ * cosS;

            float sx = camera.EyeX + dX * dist;
            float sz = camera.EyeZ + dZ * dist;
            float sy = level.GetFloorY(sx, -3f, sz);

            if (!level.IsInsideLevel(sx, sy, sz)) continue;
            if (!HasEnoughClearance(level, sx, sy, sz)) continue;

            // Убедимся что не впереди камеры
            float ddx = sx - camera.EyeX;
            float ddz = sz - camera.EyeZ;
            float len = MathF.Sqrt(ddx * ddx + ddz * ddz);
            if (len < 0.001f) continue;
            float dot = fwdX * ddx / len + fwdZ * ddz / len;
            if (dot > 0.1f) continue;

            // Стена между камерой и спавном — обязательно
            if (!level.RayHitsWall(camera.EyeX, camera.EyeY, camera.EyeZ, sx, sy + 2f, sz))
                continue;

            x = sx; y = sy; z = sz;
            return true;
        }

        return false;
    }

    // -- Репозиция ближе (15-35м) -----------------------------------------

    private bool TryRepositionClose(Camera camera, BackroomsLevel level, BallPhysics ball,
        out float x, out float y, out float z)
    {
        x = y = z = 0f;

        // 1. Ближайший коридор за стеной (8-25м)
        if (TrySpawnInNearbyCorridor(camera, level, ball, out x, out y, out z))
            return true;

        // 2. Конус спереди по движению (15-35м)
        var (moveX, moveZ) = GetMovementDir(camera);
        if (TrySpawnInFrontCone(camera, level, moveX, moveZ, 15f, 35f, out x, out y, out z))
            return true;

        // 3. За камерой
        return TrySpawnBehindCamera(camera, level, ball, out x, out y, out z);
    }

    // -- Рендеринг ---------------------------------------------------------

    public void Draw(float time, float camEyeX, float camEyeZ)
    {
        if (_needsGlInit && _entity != null)
        {
            _entity.OnInitialize();
            _needsGlInit = false;
        }

        if (_entity != null)
            _entity.Draw(time, camEyeX, camEyeZ);

        _particles.Draw(time);
    }

    public void DrawJumpscareOverlay(float time)
    {
        if (!_jumpscareActive) return;

        bool flash = _flashFrame;
        _flashFrame = false;
        _overlay.Draw(time, flash);
    }
}
