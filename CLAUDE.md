# Backrooms — Interactive 3D Scene

Проект ДЗ по компьютерной геометрии (вариант 9). Интерактивная 3D-сцена «Backrooms» — бесконечное процедурно генерируемое лиминальное пространство с физическим мячиком и хоррор-сущностью.

**Продуктовое описание фич** — в [FEATURES.md](FEATURES.md). При добавлении фичи — описать её там.

---

## Быстрый старт

```bash
dotnet run --project DZ
```

- **Fullscreen** по умолчанию, F11 — переключить
- Клик захватывает курсор, деактивация окна — отпускает
- После jumpscare приложение закрывается (`Environment.Exit`)

## Зависимости

- .NET 10.0-windows + WinForms
- OpenTK 4.9.4 + GLControl 4.0.2
- OpenGL 3.2 Compatibility profile

## Управление

| Клавиша | Действие |
|---------|----------|
| Мышь | Вращение камеры (capture-режим) |
| Колесо | Зум |
| WASD | Толчок мяча по направлению камеры |
| Space | Пинок мяча (55° от нормали поверхности) |
| R | Респаун мяча + сброс камеры |
| F11 | Полноэкранный режим |

---

## Архитектура

```
HorrorScene — координатор сцены (MainForm знает только его)
├── Camera          — орбитальная камера 3-го лица с collision-clamp
├── BallPhysics     — гравитация, отскок, трение, rotation matrix
├── BackroomsLevel  — уровень (делегирует подсистемам)
│   ├── LevelGenerator   — процедурная генерация комнат/коридоров (hash-based)
│   ├── LevelVboBuilder  — компиляция VBO на чанк (floor/ceil/walls/lights)
│   ├── LevelCollision   — AABB коллизии, bounce, ground normal
│   └── LevelApi         — позиции ламп, spawn, ray-cast, corridor centers
├── LightingManager — 8 аппаратных слотов, ближайшие к камере лампы
├── BallRenderer    — OBJ→VBO мяч + динамический VBO теней
├── ShadowShader    — GLSL per-pixel lighting + analytical ball shadows + normal map
├── HorrorSpawner   — таймер спавна, позиционирование, lifecycle
│   ├── HorrorEntity     — абстрактный FSM (Hidden→Idle→Watched→Charging→Jumpscare→Dissolving)
│   ├── WatcherEntity    — тёмная фигура с красными глазами (экструдированные квады)
│   ├── HorrorParticles  — туман + искры (billboarded quads + GL_POINTS)
│   └── JumpscareOverlay — фуллскрин анимация (атлас + глитч + зум + exit)
└── TextureManager / GlTexture / ProceduralTextures — текстуры
```

## Структура файлов

```
DZ/
  Program.cs              — Entry point
  MainForm.cs             — Тонкая оболочка: GL-events, input, fullscreen
  MainForm.Designer.cs    — GLControl (OpenGL 3.2 Compatibility)
  World.cs                — Глобальные константы (физика, геометрия мяча)
  Camera.cs               — Камера: орбита, wall-clamp, ForceLookAt
  ObjModel.cs             — OBJ loader + vertex-clustering decimation + smooth normals

  Physics/BallPhysics.cs  — Физика мяча (gravity, bounce, friction, rot accum)

  Rendering/
    BackroomsLevel.cs     — Координатор уровня (chunks, update, draw, collision delegates)
    LevelGenerator.cs     — Процедурная генерация (hash-seeded: размер комнат, коридоры, лампы)
    LevelData.cs          — CellData, Box, LightFixture, BoxType, WallSide
    LevelApi.cs           — Публичный API уровня (лампы, spawn, raycast, коридоры)
    LevelVboBuilder.cs    — VBO-компиляция чанков (tess 3m, window cutouts, light fixtures)
    LevelCollision.cs     — AABB: IsInside, GetCeilingY, GetBounds, GetGroundNormal, ApplyBounce
    LightingManager.cs    — Fixed-pipeline: 7 ближайших ламп → LIGHT0..6, LIGHT7 = bounce
    BallRenderer.cs       — Мяч VBO + projected shadow VBO (floor + walls, washout)
    ShadowShader.cs       — GLSL: 15 uniform lights, analytical shadows, normal mapping

  Horror/
    HorrorEntity.cs       — Абстрактный FSM + gaze detection (dot product + raycast)
    WatcherEntity.cs      — 3D фигура: body display list + emissive eye quads
    HorrorSpawner.cs      — Спавн за углом/за камерой, reposition, jumpscare trigger
    HorrorParticles.cs    — Fog (billboard quads) + sparks (GL_POINTS, additive blend)
    JumpscareOverlay.cs   — Белая вспышка → атлас-анимация → глитч → collapse → exit

  Textures/
    TextureManager.cs     — Фабрика (mipmap для repeat-текстур, linear для model)
    GlTexture.cs          — Обёртка: GenTextures → TexImage2D → Dispose
    ProceduralTextures.cs — GenerateWallpaper/Floor/Ceiling/FloorNormalMap

  Model/ball.obj          — Модель мяча
  Model/ball_tex.jpg      — Текстура мяча
  Textures/jumpscare_atlas.png — Спрайт-атлас для jumpscare (10×10 = 100 кадров)
```

---

## Ключевые технические решения

### VBO-рендеринг
Весь горячий путь — через VBO. Immediate mode (`gl.Begin/gl.End`) **только** для:
- Display lists тела WatcherEntity
- Партиклов (billboard quads + points)
- Оверлеев (jumpscare, screen tint)

Лимит: **не более 2 компиляций VBO за кадр** — избегаем фризов.

### Адаптивное освещение (dual-path)
- **Fixed pipeline** (LightingManager): 7 ближайших ламп → LIGHT0..6, LIGHT7 = bounce снизу. Для мяч, светильники, хоррор-сущность.
- **GLSL shader** (ShadowShader): 15 uniform lights, per-pixel diffuse, analytical ball shadows (sphere-line test), floor normal map. Для стены/пол/потолок.

### Коллизии
`LevelCollision` работает с активными боксами (CollR=1 чанк вокруг мяча). `MergeContaining` — объединяет пересекающиеся интервалы по каждой оси, учитывает мульти-комнатные пересечения. Угловые коллизии — двойной проход.

### Хоррор-система
FSM с gaze detection: `dot(lookDir, toEntity)` + `RayHitsWall` (step-march). Grace period 1.5с после отвода взгляда. Поддерживается `_preservedGaze` — частичное сохранение прогресса.

### Процедурная генерация
`LevelGenerator.Hash` — детерминированная хеш-функция (LCG + bit-mix). Размеры комнат, коридоры, поднятие пола коридоров, позиции ламп — всё seed-based.

---

## Константы (World.cs)

| Параметр | Значение |
|----------|----------|
| BallRadius | 1/3 |
| Gravity | 9.8 |
| Bounciness | 0.6 |
| MoveForce | 10.0 |
| MaxHSpeed | 7.5 |
| KickPower | 8.0 |

---

## Рендер-порядок (HorrorScene.Render)

1. `GL.Clear` + `LoadIdentity`
2. `BackroomsLevel.Update` (chunk loading, collision boxes)
3. `Camera.Apply` (orbital + wall clamp)
4. `LightingManager.Update` (8-slot assignment)
5. `ShadowShader.Begin` → `BackroomsLevel.Draw(shader)` → `ShadowShader.End`
6. `BackroomsLevel.DrawLights` (emissive fixtures, fixed pipeline)
7. `BallRenderer.Draw` (cull back ON)
8. `HorrorSpawner.Draw` (entity + particles)
9. Screen tint overlay (if charging)
10. JumpscareOverlay (if active — last, over everything)

---

## Правила работы с проектом

- **GPU pipeline**: новый рендеринг — через VBO, не через immediate mode
- **Текстуры уровня**: процедурные, не внешние. Модель мяча — единственный внешний ассет
- **При добавлении фичи**: описать её в [FEATURES.md](FEATURES.md) на продуктовом уровне
- **HorrorEntity**: расширяем через наследование (создать новый класс, зарегистрировать фабрику в HorrorSpawner.CreateEntity)
- **Уровень**: бесконечный поток чанков. Не добавлять глобальные структуры — всё per-cell
- **SharpGL упоминания в старом коде**: игнорировать — проект полностью на OpenTK
