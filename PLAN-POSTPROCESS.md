# Plan: Lethal Company-стиль постпроцесс

## Что делаем

Рендерим сцену в FBO (текстуру), затем рисуем полноэкранный квад GLSL-шейдером с 6 эффектами. Red tint из HorrorScene переезжает в шейдер как uniform.

## Важно: зависимости от PLAN-AO-DETESS

Постпроцесс выполняется **ПОСЛЕ** PLAN-AO-DETESS. Ключевые изменения, которые AO-план вносит и которые здесь учтены:

1. **Vertex format 8→9 floats** (stride 32→36): AO-план добавляет `ao` как 9-й float, packing через `gl_MultiTexCoord0.z`. Структура VBO: `pos(3)+normal(3)+tc+ao(1) = 36 bytes`. Постпроцесс не трогает VBO — рендерит сцену в FBO как есть.
2. **TexCoordPointer(3, Float, 36, 24)**: AO-план меняет TexCoordPointer на 3 компонента. Постпроцесс работает поверх FBO-текстуры — не влияет.
3. **ShadowShader vertex shader** содержит `vAO = gl_MultiTexCoord0.z` + fragment shader `color *= mix(1.0, vAO, uAOStrength)`. Эти шейдерные изменения — внутри Pass 1 (рендер сцены в FBO), постпроцесс-шейдер — отдельный Pass 2. Не конфликтуют.
4. **Ambient/bounce константы снижены**: AO-план (шаг 1) снизит global ambient, per-light ambient, bounce. Постпроцесс получает уже тёмную сцену — green/cold tint можно сделать слабее (иначе слишком темно).
5. **HorrorScene.Render**: AO-план НЕ меняет Render. Постпроцесс ПОЛНОСТЬЮ переписывает Render (Pass 1 в FBO + Pass 2 постпроцесс). → **Единственный конфликт** — оба плана затрагивают HorrorScene.Render, но AO-план его не трогает фактически, значит постпроцесс-план актуален как есть.

## Эффекты (6 шт, без scanlines — по запросу)

| # | Эффект | Описание | Страшность |
|---|--------|----------|------------|
| 1 | **Vignette** | Затемнение углов, туннельное зрение | Высокая |
| 2 | **Film grain** | Шум `fract(sin(dot(uv, time)))` — дешёвая плёнка | Высокая |
| 3 | **Chromatic aberration** | Сдвиг R/G/B каналов от центра — ломающийся сигнал | Высокая |
| 4 | **Cold/green tint** | Сдвиг цветовой температуры в зелёный/холодный — backrooms атмосфера | Средняя |
| 5 | **Barrel distortion** | Бочкообразное искажение — эффект объектива глазка камеры | Средняя |
| 6 | **VHS tracking** | Случайный горизонтальный сдвиг строк — глитч при близости entity | Очень высокая |

## Адаптивность к entity

- **entityProximity** (0..1) — uniforms, передаются из HorrorScene:
  - `0.0` = entity нет/далеко — базовый фильтр (лёгкий vignette + grain)
  - `0.5` = entityIdle/Watched — усиление grain, chromatic aberration растёт
  - `1.0` = entity Charging — макс: grain рваный, chromatic aberration сильный, VHS tracking включается, vignette сужается
- **redTint** (0..0.3) — заменяет текущий red overlay quad на uniform в шейдере

## Файлы

### 1. PostProcessShader.cs (новый файл) — `Balls4.Backrooms/Rendering/PostProcessShader.cs`

По паттерну ShadowShader — compile, link, uniforms. OpenTK API (`GL.CreateShader`, `GL.Uniform*`, и т.д.), никаких `OpenGL gl` параметров.

**Vertex shader (GLSL 120):**
```glsl
#version 120
varying vec2 vTexCoord;
void main()
{
    vTexCoord = gl_MultiTexCoord0.xy;
    gl_Position = gl_ModelViewProjectionMatrix * gl_Vertex;
}
```

**Fragment shader (GLSL 120):**
```glsl
#version 120
uniform sampler2D uTexture;       // FBO-текстура сцены
uniform vec2 uResolution;         // ширина, высота в пикселях
uniform float uTime;              // _time из HorrorScene
uniform float uEntityProximity;   // 0..1 — близость/опасность entity
uniform float uRedTint;           // 0..0.3 — красный оверлей при charge

varying vec2 vTexCoord;

// ── Effects ──────────────────────────────────────────────

float hash(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

vec2 barrelDistort(vec2 uv, float k)
{
    vec2 cc = uv - 0.5;
    float r2 = dot(cc, cc);
    float distort = 1.0 + k * r2;
    return 0.5 + cc * distort;
}

void main()
{
    vec2 uv = vTexCoord;

    // ── 1. Barrel distortion ──────────────────────────────
    float barrelK = 0.05 + uEntityProximity * 0.15;
    uv = barrelDistort(uv, barrelK);

    if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0)
    {
        gl_FragColor = vec4(0.0, 0.0, 0.0, 1.0);
        return;
    }

    // ── 6. VHS tracking ──────────────────────────────────
    float vhsStr = smoothstep(0.3, 0.8, uEntityProximity);
    float lineHash = hash(vec2(floor(uv.y * uResolution.y / 2.0), floor(uTime * 15.0)));
    uv.x += (lineHash - 0.5) * 0.02 * vhsStr;
    float bigStripe = step(0.97, hash(vec2(floor(uv.y * 8.0), floor(uTime * 3.0))));
    uv.x += (hash(vec2(floor(uTime * 7.0), 0.0)) - 0.5) * 0.08 * vhsStr * bigStripe;

    // ── 3. Chromatic aberration ───────────────────────────
    float caStr = 0.001 + uEntityProximity * 0.005;
    vec2 dir = uv - 0.5;
    float r = texture2D(uTexture, uv + dir * caStr).r;
    float g = texture2D(uTexture, uv).g;
    float b = texture2D(uTexture, uv - dir * caStr).b;
    vec3 color = vec3(r, g, b);

    // ── 2. Film grain ─────────────────────────────────────
    float grainStr = 0.04 + uEntityProximity * 0.12;
    float grain = hash(uv + fract(uTime)) * 2.0 - 1.0;
    color += grain * grainStr;

    // ── 4. Cold/green tint ────────────────────────────────
    // NOTE: после PLAN-AO-DETESS шага 1 сцена уже тёмная.
    // Тинт ослаблен относительно оригинала (0.92→0.96, 0.85→0.92),
    // иначе в сочетании с низким ambient сцена станет слишком тёмной.
    color.r *= 0.96;
    color.g *= 0.98;
    color.b *= 0.92;

    // ── 1. Vignette ───────────────────────────────────────
    float vigRadius = 0.55 - uEntityProximity * 0.2;
    float vigSoft = 0.35;
    float dist = distance(vTexCoord, 0.5);
    float vig = smoothstep(vigRadius, vigRadius - vigSoft, dist);
    color *= 1.0 - vig;

    // ── 5. Red tint ───────────────────────────────────────
    color.r = mix(color.r, 1.0, uRedTint);
    color.g *= 1.0 - uRedTint * 0.7;
    color.b *= 1.0 - uRedTint * 0.7;

    gl_FragColor = vec4(color, 1.0);
}
```

**Uniform locations:**
- `_uTexture` — sampler2D (всегда 0)
- `_uResolution` — vec2
- `_uTime` — float
- `_uEntityProximity` — float
- `_uRedTint` — float

**API:**
```csharp
void Initialize()   // компиляция шейдера
bool Ready { get; }
void Begin(float time, float entityProximity, float redTint, int width, int height)  // UseProgram + set uniforms
void End()           // UseProgram(0)
```

### 2. HorrorScene.cs — интеграция FBO + постпроцесс

**Путь**: `Balls4.Backrooms/Scene/HorrorScene.cs`

#### Новые поля:
```csharp
private readonly PostProcessShader _postProcess = new();
private int _fbo;                // framebuffer object (OpenTK: int, не uint)
private int _fboColorTexture;    // цветовая текстура FBO
private int _fboDepthRb;         // depth renderbuffer
private int _fboWidth, _fboHeight; // текущий размер FBO (0 = не создан)
```

#### Initialize — после `_shadowShader.Initialize()`:
```csharp
_postProcess.Initialize();
// FBO создаётся лениво в ResizeFBO при первом Render
```

#### CreateFBO — новый метод:
```csharp
private void CreateFBO(int w, int h)
{
    _fboWidth = w;
    _fboHeight = h;

    // 1. Цветовая текстура
    _fboColorTexture = GL.GenTexture();
    GL.BindTexture(TextureTarget.Texture2D, _fboColorTexture);
    GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0,
        PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
    GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
    GL.BindTexture(TextureTarget.Texture2D, 0);

    // 2. Depth renderbuffer
    _fboDepthRb = GL.GenRenderbuffer();
    GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _fboDepthRb);
    GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferInternalFormat.DepthComponent24, w, h);
    GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);

    // 3. FBO
    _fbo = GL.GenFramebuffer();
    GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
    GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
        TextureTarget.Texture2D, _fboColorTexture, 0);
    GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
        RenderbufferTarget.Renderbuffer, _fboDepthRb);

    var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
    if (status != FramebufferErrorCode.FramebufferComplete)
        Debug.Fail($"FBO incomplete: {status}");

    GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
}
```

#### ResizeFBO — вызывать при каждом Render:
```csharp
private void ResizeFBO(int w, int h)
{
    if (w == _fboWidth && h == _fboHeight) return;

    // Удалить старые
    if (_fbo != 0)
    {
        GL.DeleteFramebuffer(_fbo);
        GL.DeleteTexture(_fboColorTexture);
        GL.DeleteRenderbuffer(_fboDepthRb);
    }
    CreateFBO(w, h);
}
```

#### DisposeFBO — при закрытии (опционально, GC справится, но чисто):
```csharp
private void DisposeFBO()
{
    if (_fbo != 0)
    {
        GL.DeleteFramebuffer(_fbo);
        GL.DeleteTexture(_fboColorTexture);
        GL.DeleteRenderbuffer(_fboDepthRb);
        _fbo = 0;
    }
}
```

#### Render — переписать:

**Важно**: рендер сцены в FBO включает в себя tudo что уже есть (shadow shader с AO, уровень, мяч, хоррор). Постпроцесс — это просто ещё один pass поверх.

```csharp
public void Render()
{
    // Размеры viewport для FBO
    GL.GetInteger(GetPName.Viewport, out int vpX, out int vpY, out int vpW, out int vpH);

    // ── Pass 1: рендер сцены в FBO ──────────────────────────────
    ResizeFBO(vpW, vpH);
    GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);

    GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
    GL.LoadIdentity();

    _level.Update(_ball.X, _ball.Z);
    _cachedLightPositions = _level.GetLightPositions();
    _lighting.AllLightPositions = _cachedLightPositions;

    float ceilY = _level.GetCeilingY(_ball.X, _ball.Y, _ball.Z);
    _camera.Apply(_ball.X, _ball.Y, _ball.Z,
        (x, y, z) => _level.IsInsideLevel(x, y, z), ceilY);
    _lighting.Update(_time, _camera.EyeX, _camera.EyeY, _camera.EyeZ);

    int lightCount = _cachedLightPositions.Length / 4;
    float flicker = 0.88f + 0.12f * MathF.Sin(_time * 11.7f) * MathF.Sin(_time * 3.3f);

    if (_shadowShader.Ready)
    {
        _shadowShader.Begin(flicker,
            _ball.X, _ball.Y, _ball.Z, World.BallRadius,
            _cachedLightPositions, lightCount,
            _camera.EyeX, _camera.EyeY, _camera.EyeZ);
    }

    _level.Draw(_shadowShader.Ready ? _shadowShader : null);

    if (_shadowShader.Ready)
        _shadowShader.End();

    _level.DrawLights();

    GL.Enable(EnableCap.CullFace);
    _ballRdr.Draw(_ball);
    _spawner.Draw(_time, _camera.EyeX, _camera.EyeZ);

    // ── Pass 2: постпроцесс на экран ────────────────────────────
    GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

    // Вычислить entityProximity + redTint
    float entityProximity = _spawner.EntityProximity;
    float redTint = _spawner.WantsScreenTint ? _spawner.ScreenTintAlpha : 0f;

    GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
    GL.Disable(EnableCap.DepthTest);
    GL.Disable(EnableCap.Lighting);
    GL.Disable(EnableCap.CullFace);

    GL.Enable(EnableCap.Texture2D);
    GL.BindTexture(TextureTarget.Texture2D, _fboColorTexture);

    if (_postProcess.Ready)
        _postProcess.Begin(_time, entityProximity, redTint, vpW, vpH);

    // Fullscreen quad — ortho
    GL.MatrixMode(MatrixMode.Projection);
    GL.PushMatrix();
    GL.LoadIdentity();
    GL.Ortho(0, 1, 0, 1, -1, 1);
    GL.MatrixMode(MatrixMode.Modelview);
    GL.PushMatrix();
    GL.LoadIdentity();

    GL.Color3(1f, 1f, 1f); // белый — не затемнять текстуру
    GL.Begin(PrimitiveType.Quads);
    GL.TexCoord2(0f, 0f); GL.Vertex3(0f, 0f, 0f);
    GL.TexCoord2(1f, 0f); GL.Vertex3(1f, 0f, 0f);
    GL.TexCoord2(1f, 1f); GL.Vertex3(1f, 1f, 0f);
    GL.TexCoord2(0f, 1f); GL.Vertex3(0f, 1f, 0f);
    GL.End();

    GL.PopMatrix();
    GL.MatrixMode(MatrixMode.Projection);
    GL.PopMatrix();
    GL.MatrixMode(MatrixMode.Modelview);

    if (_postProcess.Ready)
        _postProcess.End();

    GL.BindTexture(TextureTarget.Texture2D, 0);
    GL.Disable(EnableCap.Texture2D);
    GL.Enable(EnableCap.DepthTest);
    GL.Enable(EnableCap.Lighting);
    GL.Enable(EnableCap.CullFace);

    // Jumpscare overlay (поверх постпроцесса)
    if (_spawner.WantsJumpscare)
        _spawner.DrawJumpscareOverlay(_time);
}
```

### 3. HorrorSpawner.cs — добавить свойство EntityProximity

**Путь**: `Balls4.Backrooms/Horror/HorrorSpawner.cs`

```csharp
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
```

### 4. Удалить red overlay quad из HorrorScene.Render

Текущий блок `if (_spawner.WantsScreenTint)` строки 209–235 — удалить. Red tint теперь через uniform `uRedTint` в шейдере.

## Порядок выполнения

1. **PostProcessShader.cs** — создать по паттерну ShadowShader (OpenTK API: `GL.CreateShader`, `GL.Uniform*`)
2. **HorrorSpawner.cs** — добавить свойство `EntityProximity`
3. **HorrorScene.cs** — добавить FBO поля + CreateFBO/ResizeFBO/DisposeFBO + переписать Render (Pass 1 в FBO + Pass 2 постпроцесс) + удалить red overlay quad
4. **Тест** — запустить, проверить что сцена рендерится, эффекты работают, entity связь работает

## Риски и компромиссы

- **FBO через OpenTK** — `GL.GenFramebuffer`, `GL.FramebufferTexture2D`, etc. — всё есть в OpenTK 4.x. Не нужен кастомный P/Invoke
- **Depth renderbuffer** — `GL.GenRenderbuffer`, `GL.RenderbufferStorage`, `GL.FramebufferRenderbuffer` — всё нативно в OpenTK
- **Производительность** — один fullscreen pass ~0.1ms на современных GPU. Заметного влияния нет
- **Barrel distortion** — UV может выйти за [0,1], обязателen clamp-to-edge на текстуре FBO (указан в CreateFBO)
- **Viewport размеры** — берём через `GL.GetInteger(GetPName.Viewport)` в Render, не из glControl (HorrorScene не имеет ссылки на glControl)
- **Cold/green tint ослаблен** — после AO-плана (шаг 1) сцена уже тёмная. Сильный green tint поверх = слишком темно. Коэффициенты: `r*=0.96, g*=0.98, b*=0.92` вместо `0.92, 0.98, 0.85`
