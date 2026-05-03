# Plan: Миграция OpenGL 3.2 Compatibility → OpenGL 4.6 Core Profile

## Цель

Перевести проект с Compatibility profile на Core profile 4.6. Core profile убирает весь deprecated fixed pipeline — `GL.Begin/End`, `GL.Vertex/Normal/TexCoord`, `GL.Material`, `GL.Light`, `GL.MatrixMode/PushMatrix/PopMatrix/LoadIdentity`, `GL.Ortho`, client-side arrays (`VertexPointer/NormalPointer/TexCoordPointer`), display lists (`GenLists/NewList/CallList`).

Сейчас: `APIVersion = new Version(3, 2), Profile = Compatability`
Цель: `APIVersion = new Version(4, 6), Profile = Core`

## Принцип

- **VAO** вместо client-side arrays. Каждый VBO оборачивается в VAO с `VertexAttribPointer`
- **Шейдеры** вместо fixed pipeline lighting/material. `uModelViewProj`, `uModelView` — uniform-матрицы
- **CPU-side Matrix4** вместо `GL.MatrixMode/LoadIdentity/Translate/Rotate/Scale/PopMatrix`. Все матрицы считаются на CPU, передаются как uniform
- **UBO** (Uniform Buffer Objects) где уместно — для света (15 ламп один буфер)
- **GLSL 460 core** вместо `#version 120`. `in/out` вместо `varying/attribute`, `texture()` вместо `texture2D()`

## Затронутые файлы (по убыванию deprecated-вызовов)

| Файл | Deprecated вызовов | Что менять |
|------|-------------------|------------|
| `WatcherEntity.cs` | 83 | Display lists → VBO/VAO + шейдер. Material → uniform. Matrix stack → uniform |
| `JumpscareOverlay.cs` | 65 | Immediate mode → VAO fullscreen quad + uniform overlay shader. Matrix stack → CPU Matrix4 |
| `HorrorScene.cs` | 27 | Pass 2 quad → VAO. TexEnv → удалить (в Core не нужен). GL.LoadIdentity → CPU матрицы |
| `LevelVboBuilder.cs` | 26 | Client-side arrays → VAO. Material → uniform emissive шейдер. Color → vertex attrib / uniform |
| `BallRenderer.cs` | 23 | Client-side arrays → VAO. Matrix stack → CPU Matrix4. Shadow VBO → VAO |
| `LightingManager.cs` | 17 | Полный удалить — весь свет уже в ShadowShader (15 uniform lights). Fixed pipeline лампы больше не нужны |
| `HorrorParticles.cs` | 14 | Immediate mode quads/points → particle VBO/VAO + point sprite shader |
| `ShadowShader.cs` | 4 | GLSL 120→460 core. Убрать Enable/Disable(Lighting/ColorMaterial). Нормалмап через uniform |
| `Camera.cs` | 4 | GL.Translate/Rotate → CPU Matrix4 (уже считает EyeX/Y/Z). Вернуть Matrix4 view |
| `HorrorEntity.cs` | 4 | PushMatrix/Translate/Rotate/PopMatrix → uniform матрица модели |
| `MainForm.cs` | 3 | MatrixMode/LoadIdentity/MultMatrix для проекции → CPU Matrix4 + uniform |
| `PostProcessShader.cs` | 0* | GLSL 120→460 core. gl_ModelViewProjectionMatrix → uniform |

## Новые файлы

| Файл | Назначение |
|------|-----------|
| `Rendering/GlslUtils.cs` | Общие хелперы: compile/link/check, Matrix4→uniform, VAO хелперы |
| `Rendering/OverlayShader.cs` | Шейдер для JumpscareOverlay: fullscreen quad + uniform (эмиссия, цвет, tex, transform) |
| `Rendering/ParticleShader.cs` | Point sprite шейдер для HorrorParticles |
| `Rendering/EntityShader.cs` | Шейдер для WatcherEntity: позиция + emissive/ambient uniform |
| `Rendering/BallShader.cs` | Шейдер для мяча: позиция + текстура + fixed-pipeline-lighting-replacement |
| `Rendering/LightFixtureShader.cs` | Шейдер для светильников: emissive + текстура |

## Общая архитектура рендеринга после миграции

```
MainForm: создаёт projMatrix (CPU Matrix4)
  → HorrorScene.Render():
    1. Вычислить viewMatrix = Camera.GetViewMatrix() (CPU Matrix4)
    2. FBO Pass 1:
       - ShadowShader.Begin(projMatrix, viewMatrix, ...) — uProj, uView
       - LevelVboBuilder.Draw() — VAO, uModel = Matrix4.Identity
       - BallRenderer.Draw() — VAO, uModel = translate+rot+scale
       - WatcherEntity.Draw() — VAO, uModel = translate+billboard
       - HorrorParticles.Draw() — particle VAO, point sprite shader
    3. FBO Pass 2:
       - PostProcessShader — fullscreen quad VAO
    4. JumpscareOverlay.Draw() — overlay VAO
```

## Порядок миграции (шаги, независимые где возможно)

### Шаг 0: Подготовка инфраструктуры

**GlslUtils.cs** — общие хелперы:
- `CompileShader(type, source)` → shader ID
- `LinkProgram(vs, fs)` → program ID
- `CheckShader/CheckProgram` — из ShadowShader (рефакторинг)
- `CreateVao(vbo, stride, attribs)` — генерик VAO из VBO + layout
- `UploadUniformMatrix4(location, ref Matrix4)` — `GL.UniformMatrix4`

**Camera.cs** — добавить `GetViewMatrix()`:
```csharp
public Matrix4 GetViewMatrix()
{
    // Из текущих EyeX/Y/Z, RotX, RotY, dist
    // Эквивалент текущих GL.Translate/Rotate
    return Matrix4.LookAt(Eye, Target, Up);
    // Или собрать из Ry·Rx·T как сейчас
}
```

**MainForm.cs** — проекцию считать на CPU:
```csharp
 private Matrix4 _projMatrix;
 // OnResize: _projMatrix = Matrix4.CreatePerspectiveFieldOfView(...)
 // Передавать в HorrorScene.BeginFrame(_projMatrix)
```

**HorrorScene.cs** — добавить:
```csharp
private Matrix4 _projMatrix;
public void BeginFrame(Matrix4 projMatrix) => _projMatrix = projMatrix;
```

Убрать из HorrorScene.ConfigureGl:
- `GL.TexEnv(...)` — в Core не существует, текстурный режим через шейдер

---

### Шаг 1: ShadowShader + PostProcessShader → GLSL 460

Версия шейдера `#version 120` работает и в Core, но для полной композиции —Upgrade.

**ShadowShader.cs**:
```glsl
#version 460 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec3 aTexCoordAO; // xy=tc, z=ao

uniform mat4 uProj;
uniform mat4 uView;
uniform mat4 uModel;

out vec3 vWorldPos;
out vec3 vNormal;
out vec2 vTexCoord;
out float vAO;

void main()
{
    vec4 worldPos = uModel * vec4(aPos, 1.0);
    vWorldPos = worldPos.xyz;
    vNormal = mat3(uModel) * aNormal;
    vTexCoord = aTexCoordAO.xy;
    vAO = aTexCoordAO.z;
    gl_Position = uProj * uView * worldPos;
}
```

Фрагментный: `in` вместо `varying`, `texture()` вместо `texture2D()`. Логика без изменений.

Убрать из `Begin()`:
```csharp
GL.Disable(EnableCap.Lighting);
GL.Disable(EnableCap.ColorMaterial);
```
Убрать из `End()`:
```csharp
GL.Enable(EnableCap.Lighting);
GL.Enable(EnableCap.ColorMaterial);
GL.ColorMaterial(TriangleFace.Front, ColorMaterialParameter.AmbientAndDiffuse);
```

Добавить в Begin():
```csharp
GL.UniformMatrix4(_uProj, false, ref projMatrix);
GL.UniformMatrix4(_uView, false, ref viewMatrix);
```

**PostProcessShader.cs** — аналогично `#version 460 core`, `in/out`, uniform `uProj`/`uModel`.

---

### Шаг 2: LevelVboBuilder → VAO

Сейчас: `EnableClientState` + `VertexPointer/NormalPointer/TexCoordPointer` + `DrawArrays`.

Миграция:
1. При `CompileCellVbo` — сразу создать VAO:
```csharp
cell.VaoId = CreateLevelVao(cell.VboId); // 9-float: pos3@0, normal3@12, tc+ao3@24
cell.LightVaoId = CreateLightVao(cell.LightVboId); // 8-float: pos3@0, normal3@12, tc2@24
```

2. `Draw(shader)`:
```csharp
foreach (var cell in _renderCells)
{
    if (cell.VaoId == 0) continue;
    GL.BindVertexArray(cell.VaoId);
    // Bind texture, set tint uniform
    GL.DrawArrays(PrimitiveType.Triangles, cell.FloorStart, cell.FloorCount);
    ...
    GL.BindVertexArray(0);
}
```

3. `DrawLightFixturesVbo()` → новый шейдер `LightFixtureShader`:
   - `GL.Material(Emission, emissive)` → uniform `uEmissive`
   - `GL.Color3(...)` → uniform `uTint`

4. `BindOrDisable()` — убрать `GL.Enable/Disable(Texture2D)`, текстуры биндить через `GL.ActiveTexture`

---

### Шаг 3: BallRenderer → VAO + шейдер

1. **VBO → VAO** при EnsureVbo:
```csharp
_modelVao = GL.GenVertexArray();
GL.BindVertexArray(_modelVao);
GL.BindBuffer(BufferTarget.ArrayBuffer, _modelVbo);
// pos3@0, normal3@12, tc2@24, stride=32
GL.EnableVertexAttribArray(0); GL.VertexAttribPointer(0, 3, Float, false, 32, 0);
GL.EnableVertexAttribArray(1); GL.VertexAttribPointer(1, 3, Float, false, 32, 12);
GL.EnableVertexAttribArray(2); GL.VertexAttribPointer(2, 2, Float, false, 32, 24);
GL.BindVertexArray(0);
```

2. **Shadow VBO → VAO** аналогично (pos3@0, color4@12, stride=28)

3. **Матрица модели** — на CPU:
```csharp
Matrix4 model = Matrix4.CreateTranslation(ball.X, ball.Y, ball.Z)
    * ToMatrix4(ball.RotMatrix)
    * Matrix4.CreateScale(scale, scale, scale)
    * Matrix4.CreateTranslation(-_model.CenterX, -_model.CenterY, -_model.CenterZ);
GL.UniformMatrix4(_uModel, false, ref model);
```

4. **BallShader.cs** — шейдер мяча:
   - vertex: `uProj * uView * uModel * vec4(aPos, 1.0)`
   - fragment: lighting от ближайших ламп (можно переиспользовать логику ShadowShader или упрощённо — uniform массив ламп)

5. Убрать `GL.PushMatrix/PopMatrix/Translate/Scale/MultMatrix`

---

### Шаг 4: HorrorEntity + WatcherEntity → VBO/VAO + EntityShader

**HorrorEntity.cs** — убрать `GL.PushMatrix/Translate/Rotate/PopMatrix`:
```csharp
// Вместо этого — вернуть матрицу модели
public virtual Matrix4 GetModelMatrix(float camEyeX, float camEyeZ)
{
    float yawDeg = MathF.Atan2(camEyeX - PosX, camEyeZ - PosZ) * 180f / MathF.PI;
    return Matrix4.CreateTranslation(PosX, PosY, PosZ)
        * Matrix4.CreateRotationY(yawDeg * MathF.PI / 180f);
}
```

**WatcherEntity.cs** — полный рерайт:

1. **Display lists → VBO/VAO**:
   - `BuildBody()` — вместо `GL.Begin/Normal/Vertex`, записать в `List<float>` (pos3+normal3)
   - `BuildEyes()` — аналогично
   - Скомпилировать в VBO + VAO один раз при OnInitialize

2. **Material → uniform**:
   - `uEmissive` (vec3), `uColor` (vec4) — uniform в EntityShader
   - Пульсация глаз, jitter, stretch — всё через CPU-матрицу:
```csharp
Matrix4 model = baseModelMatrix
    * Matrix4.CreateTranslation(jitterX, jitterY, 0)
    * Matrix4.CreateScale(stretchX, stretchY, stretchZ);
GL.UniformMatrix4(_uModel, false, ref model);
```

3. **EntityShader.cs**:
```glsl
#version 460 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNormal;

uniform mat4 uProj, uView, uModel;
uniform vec3 uEmissive;
uniform vec4 uColor;
uniform vec3 uLightPos[7]; // из ShadowShader
// ... per-pixel lighting

out vec4 FragColor;
void main()
{
    // Версия LightingManager в шейдере (7 ближайших ламп + ambient)
    vec3 color = uColor.rgb * lighting + uEmissive;
    FragColor = vec4(color, uColor.a);
}
```

---

### Шаг 5: HorrorParticles → VBO/VAO + ParticleShader

1. **Туман (billboard quads)** → динамический VBO/VAO:
   - Каждый кадр обновлять VBO (уже есть `_shadowBuf`-подобный паттерн в BallRenderer)
   - Vertex format: `pos3 + color4 + size1` = 8 floats
   - Vertex shader: распаковка billboard-квадов из point + size (geometry shader или CPU-side expand)
   - Проще: CPU-side expand (уже так — 4 вершин на частицу) → VBO → VAO → `DrawArrays(Triangles)`

2. **Искры (GL_POINTS)** → VBO/VAO с point sprite:
```glsl
#version 460 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec4 aColor;
layout(location = 2) in float aSize;

uniform mat4 uProj, uView;

out vec4 vColor;
void main()
{
    vColor = aColor;
    gl_Position = uProj * uView * vec4(aPos, 1.0);
    gl_PointSize = aSize;
}
```
Fragment: `if (length(gl_PointCoord - 0.5) > 0.5) discard;` для круглых точек.

3. Убрать: `GL.Begin/End`, `GL.Vertex3`, `GL.Color4`, `GL.Material`, `PointSmooth`

---

### Шаг 6: JumpscareOverlay → VAO + OverlayShader

1. **Fullscreen quad VAO** — один раз при инициализации:
```csharp
float[] quad = { 0f,0f, 1f,0f, 1f,1f, 0f,1f }; // NDC quad
uint[] indices = { 0,1,2, 0,2,3 };
```

2. **OverlayShader.cs** — все эффекты через uniform:
```glsl
uniform mat4 uTransform; // shake + zoom + jitter + tilt — на CPU
uniform vec4 uColor;
uniform vec3 uEmissive;
uniform sampler2D uAtlas;
uniform vec4 uAtlasUv; // (u0,v0,u1,v1)
uniform int uMode; // 0=flat, 1=atlas, 2=glitch_bar
```

3. CPU-side матрица трансформации:
```csharp
Matrix4 t = Matrix4.Identity;
t *= Matrix4.CreateTranslation(shakeX, shakeY, 0);
t *= Matrix4.CreateScale(zoom, zoom, 1);
t *= Matrix4.CreateRotationZ(tiltRad);
GL.UniformMatrix4(_uTransform, false, ref t);
```

4. Убрать: весь immediate mode, `GL.Ortho`, `GL.MatrixMode/PushMatrix/PopMatrix`

---

### Шаг 7: HorrorScene.Render — финальная сборка

1. **Pass 1 (FBO)**:
```csharp
GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
GL.Clear(...);

// ShadowShader (стены/пол/потолок)
_shadowShader.Begin(_projMatrix, viewMatrix, flicker, ...);
_level.Draw(_shadowShader);
_shadowShader.End();

// Светильники (новый шейдер)
_level.DrawLights(_projMatrix, viewMatrix);

// Мяч (новый шейдер)
_ballRdr.Draw(_ball, _projMatrix, viewMatrix);

// Хоррор (новый шейдер)
_spawner.Draw(_time, _projMatrix, viewMatrix);
```

2. **Pass 2 (постпроцесс)**:
```csharp
GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
_postProcess.Begin(_projMatrix, viewMatrix, ...);
GL.BindVertexArray(_fullscreenQuadVao);
GL.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedInt, 0);
GL.BindVertexArray(0);
_postProcess.End();
```

3. **Jumpscare** — сверху:
```csharp
_spawner.DrawJumpscareOverlay(_time, _projMatrix);
```

4. Убрать: `GL.LoadIdentity()`, `GL.MatrixMode`, `GL.TexEnv`

---

### Шаг 8: Удалить LightingManager

`LightingManager` — 100% fixed pipeline (`GL.Light`, `GL.LightModel`, `GL.ColorMaterial`). Весь свет уже в ShadowShader (15 uniform lights). Фиксплайновые лампы нужны были только для мяча, теней и entity — после миграции этих объектов на шейдеры LightingManager не нужен.

- Удалить `LightingManager.cs`
- Убрать `_lighting` из HorrorScene
- Убрать `_lighting.Update(...)` из Render

---

### Шаг 9: MainForm.Designer.cs → Core 4.6

Когда все шаги 1-8 завершены:
```csharp
Profile = OpenTK.Windowing.Common.ContextProfile.Core,
APIVersion = new Version(4, 6),
```

---

## Шейдерные изменения сводка

| Шейдер | Сейчас | После |
|--------|--------|-------|
| ShadowShader | `#version 120`, `gl_Vertex/gl_Normal/gl_MultiTexCoord0/gl_ModelViewProjectionMatrix` | `#version 460 core`, `layout(location) in`, uniform `uProj/uView/uModel` |
| PostProcessShader | `#version 120`, `gl_MultiTexCoord0/gl_ModelViewProjectionMatrix` | `#version 460 core`, fullscreen quad VAO, uniform `uTransform` |
| EntityShader | (нет) | `#version 460 core`, `uEmissive/uColor`, per-pixel lighting |
| BallShader | (нет) | `#version 460 core`, текстура, per-pixel lighting |
| OverlayShader | (нет) | `#version 460 core`, fullscreen quad, uniform transforms |
| ParticleShader | (нет) | `#version 460 core`, point sprites + billboard quads |
| LightFixtureShader | (нет) | `#version 460 core`, `uEmissive/uTexture` |

## Риски

1. **VAO обязателен в Core** — любой draw без VAO = undefined behavior. Проверить все `GL.DrawArrays/DrawElements` вызовы
2. **gl_MultiTexCoord0.z (AO)** — в Core нет `gl_MultiTexCoord`. Перенести в `layout(location=2) in vec3 aTexCoordAO`
3. **GL.Flush / GL.Finish** — не использовать (не нужны)
4. **Тестирование по шагам** — каждый шаг проверять на Compatibility 4.6, переключить на Core только в шаге 9

## Порядок выполнения

0. GlslUtils + Camera.GetViewMatrix + MainForm proj на CPU
1. ShadowShader → GLSL 460 + uniform матрицы
2. LevelVboBuilder → VAO
3. BallRenderer → VAO + BallShader
4. WatcherEntity → VBO/VAO + EntityShader
5. HorrorParticles → VBO/VAO + ParticleShader
6. JumpscareOverlay → VAO + OverlayShader
7. HorrorScene.Render — собрать всё
8. Удалить LightingManager
9. Переключить на Core 4.6

Каждый шаг — компилируется и работает на Compatibility 4.6. Шаг 9 — финальный переключатель.
