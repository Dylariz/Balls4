# План: Vertex AO + Detessellation + Тёмная атмосфера

Объединяет: тёмные углы/коридоры + универсальный AO + detessellation.

---

## Проблема

1. **Слишком светло** — далёкие углы бледно-серые, нет контраста яркий/тёмный. Global ambient `0.02,0.018,0.012` + per-light ambient `0.03,0.028,0.02` × 15 ламп заливают сцену равномерным светом. Bounce LIGHT7 добавляет ещё. Результат: даже вдали от ламп — серая каша, не backrooms.
2. **Нет тени от стен** — углы, коридоры, ниши освещены так же как центр комнаты. Шейдер считает `dot(N, L)` но не знает о стене между фрагментом и лампой — свет проникает сквозь стены. Нет ощущения «backrooms тональности».
3. **Тесселяция 3×3м** — существует только для per-vertex освещения в fixed pipeline. Шейдер уже per-pixel, все поверхности плоские (нормаль константна), интерполяция по кваду не даёт артефактов. Subdivision можно убрать → −80% вершин. **Проверено**: UV пола `tf * c/cols`, стен `xa/WallUvScale` — оба масштабируются корректно при любом размере квада, detessellation не ломает текстуры.

---

## Ожидаемый результат

- Тёмные коридоры с почти чёрными углами
- Яркие «острова» света под лампами
- Мягкое затемнение у стен, ниш, стыков (AO)
- −80% вершин → быстрее рендеринг
- Любая форма комнат — AO универсален

---

## Шаг 0: Detessellation (простой, большой выигрыш)

**Файл**: `LevelVboBuilder.cs`

Заменить `TessSize = 3f` на `TessSize = 1000f` (или equivalently: убрать внутренние циклы `cols`/`rows`, emitting по одному кваду на поверхность).

Фактически: для каждой поверхности (пол/потолок/стена) — один квад вместо сетки 3×3м.

**Что менять**:
- `EmitTessFloorCeil`: убрать двойной цикл `rows×cols`, emit 2 треугольника напрямую
- `EmitTessWallX`, `EmitTessWallZ`: то же самое — один квад на сегмент стены
- Удалить параметр `TessSize` и все вычисления `cols`/`rows`

**Безопасность**: все поверхности плоские, нормаль константна → per-pixel шейдер интерполирует `vWorldPos` и `vNormal` линейно → результат идентичный. UV вычисляется на основе абсолютных координат, не зависит от subdivision.

**Выигрыш**: Room ~60×60м = 20×20 = 400 квадов пола → 1 квад. ×3 поверхности × все клетки → тысячи вершин экономятся.

---

## Шаг 1: Усилить тёмную атмосферу (тюнинг констант)

**Файлы**: `ShadowShader.cs`, `LightingManager.cs`, `HorrorScene.cs`

### 1a. Снизить global ambient
- Сейчас: `uAmbient = (0.02, 0.018, 0.012)` — слишком яркий для unlit зон
- Цель: `uAmbient = (0.008, 0.007, 0.005)` — почти чёрный, но не ноль (чтобы текстура читалась)

### 1b. Снизить per-light ambient
- Сейчас: `PerLightAmbR/G/B = 0.03/0.028/0.02` × до 15 ламп = massive leaked ambient
- Цель: `0.008/0.007/0.005` — ambient от лампы почти нулевой, всё освещение через diffuse

### 1c. Уменьшить bounce LIGHT7
- Сейчас: diffuse `(0.12, 0.14, 0.09)`, ambient `(0.02, 0.025, 0.018)` — слишком яркий
- Цель: diffuse `(0.04, 0.05, 0.03)`, ambient `(0.006, 0.008, 0.005)` — едва заметное отражение

### 1d. LightingManager синхронизировать
- `_globalAmbient` из `(0.035, 0.032, 0.024)` → `(0.012, 0.011, 0.008)`
- `_l7Diffuse` из `(0.12, 0.14, 0.09)` → `(0.04, 0.05, 0.03)`
- `_l7Ambient` из `(0.02, 0.025, 0.018)` → `(0.006, 0.008, 0.005)`
- Per-light ambient: `_ambient[0]/[1]/[2]` из `0.025/0.022/0.016` → `0.008/0.007/0.005`

### 1e. Ослабить attenuation на дальних дистанциях
- Лампы сейчас: `1/(1 + 0.035d + 0.005d²)` — на 20м: ~0.33, на 40м: ~0.11
- Цель: `1/(1 + 0.045d + 0.008d²)` — на 20м: ~0.24, на 40м: ~0.065 — заметно падает

---

## Шаг 2: Screen-Space Ambient Occlusion (SSAO)

**Подход**: fast SSAO в фрагментном шейдере ShadowShader — без отдельного pass, без framebuffer.

### Идея: Analytical SSAO в existing fragment shader

Вместо screen-space (нужен depth buffer → FBO, stencil → отдельный pass) — **volume-based AO**:

Для каждого фрагмента считаем «сколько стен/препятствий окружает эту точку»:
- Просэмплировать 8 направлений в плоскости пола (XZ), проверить расстояние до ближайшей стены через **wall distance field** baked в VBO как_vertex attribute_.

### 2a. Vertex AO — bake distance-to-wall в vertex attribute

**Концепция**: при компиляции VBO для каждой вершины считать расстояние до ближайшей стены в уровне. Записать как float-атрибут `vAOFactor` (1.0 = далеко от стен = нет AO, 0.0 = вплотную к стене = max AO).

**Как считать**:
- `LevelCollision.IsInsideLevel` уже умеет проверять «точка внутри уровня»
- Для каждой вершины: сдвигаемся на ±offset по X и Z, проверяем `IsInsideLevel`
- Если шаг вдаль вышел за пределы уровня → рядом стена → AO

**Проблема IsInsideLevel**: использует `_activeBoxes` которые обновляются вокруг мяча, а не вокруг компилируемой клетки. Нужен доступ к `_cells` + bbox检查. → Новый метод в `LevelApi`: `DistanceToWall(x, y, z)` который использует `_cells` (все загруженные клетки), а не `_activeBoxes`.

### 2b. Vertex format change

Сейчас: `pos(3) + normal(3) + uv(2) = 8 floats = 32 bytes`

New: `pos(3) + normal(3) + uv(2) + ao(1) = 9 floats = 36 bytes`

**Затронутые файлы**:
- `LevelVboBuilder.cs` — Emit-функции добавляют 9-й float
- `LevelVboBuilder.cs` Draw — stride 36, vertex pointer offsets
- `ShadowShader.cs` — vertex shader: `attribute float vAOFactor; varying float vAO;`
- `ShadowShader.cs` — fragment shader: `final_color *= mix(1.0, vAO, uAOStrength)`

### 2c. AO computation algorithm

```
Для каждой вершины (x, y, z):
  ao = 1.0
  Для каждого из 8 направлений (rotY = 0°, 45°, ..., 315°):
    Для шагов d = 0.5, 1.0, 1.5, 2.0, 3.0:
      probeX = x + sin(rotY)*d
      probeZ = z + cos(rotY)*d
      Если !IsInsideLevel(probeX, y, probeZ):
        ao -= (1.0 - d/maxDist) * contribution_per_sample
        break  // стена найдена в этом направлении
  ao = clamp(ao, 0.15, 1.0)
```

Угловые вершины (2+ направления заблокированы) → ao ≈ 0.3–0.5.
Центр комнаты (все направления свободны) → ao = 1.0.
У стены (1 направление заблокировано) → ao ≈ 0.7–0.85.

### 2d. Alternative: simplified AO without IsInsideLevel

Проблема: `IsInsideLevel` heavy (iterates all activeBoxes). Для VBO-компиляции это одноразовая операция (максимум 2 VBO/кадр), но всё равно O(N×8×5) = O(40N) где N = вершин в клетке.

**Оптимизация**: использовать bbox-инфо из самой клетки. Для вершины в данной `Box b` — расстояние до стен бокса = `min(x-b.MinX, b.MaxX-x, z-b.MinZ, b.MaxZ-z)`. Это даёт AO **внутри комнаты**.

Но: AO в коридорных пересечениях и нишах учитывает neighbouring boxes. → Использовать `allBoxes` (3×3 cells) которые уже передаются в `CompileCellVbo`.

```
Для вершины (x, y, z):
  minDist = +inf
  Для каждого бокса в allBoxes:
    Если точка внутри бокса: расстояние до ближайшей стены бокса
    Иначе: расстояние до ближайшей поверхности бокса
  ao = smoothstep(0.0, 4.0, minDist)  // 0..4м переход
```

**Это быстрее и точнее** — не нужен Raycast, просто min по bounding boxes.

---

## Шаг 3: Hard shadow от стен (wall shadow — optional, большой шаг)

### Проблема
Шейдер считает освещение от каждой лампы, но не знает, что стена блокирует свет. Свет «проникает» сквозь стены — дальняя комната освещена лампой из соседней, хотя между ними стена.

### Подход: Shadow Volume per light (too heavy)
6+ ламп × shadow volumes = дорого. Отказываемся.

### Подход: Ray-marched soft shadows в fragment shader (medium cost)
На каждый фрагмент + каждый свет: шагаем от фрагмента к лампе и проверяем `IsInsideLevel`. Если луч вышел за пределы уровня — стена блокирует.

**Проблема**: `IsInsideLevel` — это CPU-side проверка, недоступна в shader. Нужна текстура с occupancy grid или distance field.

### Подход 3: Light leaking attenuation (cheap, good enough)

Вместо реальных теней от стен — эмпирическое правило: **снижаем вклад лампы пропорционально количеству стен между ней и фрагментом**.

Как: передавать в шейдер **количество ray-wall hits** для каждой лампы от камеры (уже считается в HorrorEntity для другого). → Слишком coupled.

### Рекомендуемый подход: AO уже частично решает проблему

Vertex AO (шаг 2) затемняет зоны рядом со стенами. Это не блокирует свет ламп за стеной, но делает стены/углы значительно темнее. В сочетании с пониженным ambient (шаг 1) — визуально углы и коридоры станут заметно темнее.

**Дополнительная улучшение**: для каждой лампы проверять, «видна» ли она из фрагмента через грубый **2D raycast** в XZ-плоскости используя AABB стены (baked в VBO как light-visibility mask). Это сложнее → выделить в отдельный шаг с пометкой OPTIONAL.

---

## Порядок реализации

| Шаг | Файлы | Сложность | Визуальный эффект |
|-----|-------|-----------|-------------------|
| 0. Detessellation | LevelVboBuilder.cs | Низкая | FPS + нет видимой разницы |
| 1. Тюнинг ambient | ShadowShader.cs, LightingManager.cs | Низкая | Тёмные углы/коридоры |
| 2. Vertex AO | LevelVboBuilder.cs, ShadowShader.cs, LevelApi.cs | Средняя | Мягкое затемнение у стен |
| 3. Wall shadow (optional) | ShadowShader.cs + occupancy texture | Высокая | Правильное блокирование света стенами |

**Шаги 0+1**: быстрые, можно делать вместе.
**Шаг 2**: основной визуальный выигрыш, требует изменения vertex format.
**Шаг 3**: можно отложить, потому что AO + низкий ambient уже дают 80% эффекта.

---

## Технические детали шага 2

### Vertex format change (8 → 9 floats)

**LevelVboBuilder.cs** — Emit function:
```csharp
private static void Emit(List<float> buf, float px, float py, float pz,
    float nx, float ny, float nz, float s, float t, float ao)
{
    buf.Add(px); buf.Add(py); buf.Add(pz);
    buf.Add(nx); buf.Add(ny); buf.Add(nz);
    buf.Add(s);  buf.Add(t);
    // 9th float: AO factor (1.0 = no occlusion, 0.0 = fully occluded)
    buf.Add(ao);
}
```

Stride: 9 × 4 = 36 bytes

**Draw** — pointer offsets:
```
VertexPointer(3, Float, 36, 0)
NormalPointer(Float, 36, 12)
TexCoordPointer(2, Float, 36, 24)
// New: AO
GL.EnableClientState(ArrayCap.VertexAttribArray... — нет, GL 2.1
```

GL 2.1 compatibility: нужно использовать `glVertexAttribPointer` с generic attribute — **или** передать AO через цвет (glColor), но это убивает tinting. **Или** через `gl_MultiTexCoord1`.

**Проще**: передать AO как 3-й компонент texture coord — `gl_MultiTexCoord0` = `(s, t, ao)`. В шейдере: `vec3 vTexCoordAOFactor = gl_MultiTexCoord0.xyz;`, split: `vec2 tc = vTexCoordAOFactor.xy; float ao = vTexCoordAOFactor.z;`.

**Тогда**: TexCoordPointer(3, Float, 36, 24) — 3 компонента вместо 2.
Stride 36: `pos(12) + normal(12) + tc(12)` = 36 ✓

### ShadowShader changes

**Vertex shader**:
```glsl
varying vec3 vWorldPos;
varying vec3 vNormal;
varying vec2 vTexCoord;
varying float vAO;

void main() {
    vWorldPos = gl_Vertex.xyz;
    vNormal = gl_Normal;
    vTexCoord = gl_MultiTexCoord0.xy;
    vAO = gl_MultiTexCoord0.z;  // AO factor baked in VBO
    gl_Position = gl_ModelViewProjectionMatrix * gl_Vertex;
}
```

**Fragment shader** — в конце перед `gl_FragColor`:
```glsl
// Apply vertex AO: darken in corners/near walls
color *= mix(1.0, vAO, uAOStrength);
```

Где `uAOStrength` uniform ≈ 0.75 (0 = no AO, 1 = full AO).

### AO calculation (LevelVboBuilder)

```csharp
private static float ComputeAO(float x, float y, float z, IReadOnlyList<Box> allBoxes)
{
    float minDist = 100f;
    bool insideAny = false;

    foreach (var b in allBoxes)
    {
        if (x > b.MinX && x < b.MaxX && y > b.MinY && y < b.MaxY && z > b.MinZ && z < b.MaxZ)
        {
            insideAny = true;
            float dx = MathF.Min(x - b.MinX, b.MaxX - x);
            float dz = MathF.Min(z - b.MinZ, b.MaxZ - z);
            float dist = MathF.Min(dx, dz);
            minDist = MathF.Min(minDist, dist);
        }
        else
        {
            // Distance to nearest face of box
            float cx = Math.Clamp(x, b.MinX, b.MaxX);
            float cz = Math.Clamp(z, b.MinZ, b.MaxZ);
            float cy = Math.Clamp(y, b.MinY, b.MaxY);
            float d = MathF.Sqrt((x-cx)*(x-cx) + (z-cz)*(z-cz) + (y-cy)*(y-cy));
            minDist = MathF.Min(minDist, d);
        }
    }

    if (!insideAny) return 0.3f; // outside level = dark

    // Smoothstep: minDist 0..3m → ao 0.2..1.0
    float t = Math.Clamp(minDist / 4f, 0f, 1f);
    return 0.2f + 0.8f * t * t;
}
```

Этот подход:
- Коридор шириной 2м: minDist ≈ 1м → ao ≈ 0.42
- Центр комнаты 30×30: minDist ≈ 15м → ao = 1.0
- Угол стены: minDist ≈ 0 → ao = 0.2
- Вне уровня: ao = 0.3 (не должно рендериться, но safety)

### Нормал-мап пола

TexCoordPointer меняется с `(2, ..., 24)` на `(3, ..., 24)`. Normal map sampling использует только `vTexCoord.xy` — `z` компонент (AO) игнорируется. Ок.

### Светильники VBO

У них свой VBO с отдельным форматом — `Emit(buf, x, y, z, nx, ny, nz, s, t)` без AO.Light fixtures emissive → AO не нужен. Их формат не меняется (8 floats × stride 32).
