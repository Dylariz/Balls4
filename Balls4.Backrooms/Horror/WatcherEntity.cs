using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Человекоподобная тёмная фигура со светящимися красными глазами.
/// 3D-геометрия (экструдированные квады), смотрит на камеру (billboard).
/// </summary>
internal sealed class WatcherEntity : HorrorEntity
{
    private int _bodyList;
    private int _eyeList;
    private bool _initialized;

    public override float GetGazeThreshold() => 4.0f;
    public override float GetChargeSpeed() => 120f;

    // Полуглубина тела по Z
    private const float D = 0.2f;

    // -- Инициализация -----------------------------------------------------

    public override void OnInitialize()
    {
        if (_initialized) return;
        _initialized = true;

        _bodyList = GL.GenLists(1);
        GL.NewList(_bodyList, ListMode.Compile);
        BuildBody();
        GL.EndList();

        _eyeList = GL.GenLists(1);
        GL.NewList(_eyeList, ListMode.Compile);
        BuildEyes();
        GL.EndList();
    }

    // -- 3D-хелпер: экструдированный квад (фронт + бэк + 4 боковины = 6 квадов) --

    private static void Quad(
        float x0, float y0, float x1, float y1)
    {
        // Фронтальная грань (+Z)
        GL.Normal3(0f, 0f, 1f);
        GL.Vertex3(x0, y0, D);
        GL.Vertex3(x1, y0, D);
        GL.Vertex3(x1, y1, D);
        GL.Vertex3(x0, y1, D);

        // Задняя грань (-Z)
        GL.Normal3(0f, 0f, -1f);
        GL.Vertex3(x1, y0, -D);
        GL.Vertex3(x0, y0, -D);
        GL.Vertex3(x0, y1, -D);
        GL.Vertex3(x1, y1, -D);

        // Правая (x1)
        if (x1 > x0)
        {
            GL.Normal3(1f, 0f, 0f);
            GL.Vertex3(x1, y0, D);
            GL.Vertex3(x1, y0, -D);
            GL.Vertex3(x1, y1, -D);
            GL.Vertex3(x1, y1, D);
        }

        // Левая (x0)
        if (x0 < x1)
        {
            GL.Normal3(-1f, 0f, 0f);
            GL.Vertex3(x0, y0, -D);
            GL.Vertex3(x0, y0, D);
            GL.Vertex3(x0, y1, D);
            GL.Vertex3(x0, y1, -D);
        }

        // Верхняя (y1)
        GL.Normal3(0f, 1f, 0f);
        GL.Vertex3(x0, y1, D);
        GL.Vertex3(x1, y1, D);
        GL.Vertex3(x1, y1, -D);
        GL.Vertex3(x0, y1, -D);

        // Нижняя (y0)
        GL.Normal3(0f, -1f, 0f);
        GL.Vertex3(x0, y0, -D);
        GL.Vertex3(x1, y0, -D);
        GL.Vertex3(x1, y0, D);
        GL.Vertex3(x0, y0, D);
    }

    // -- Тело (всё внутри одного GL_QUADS) ---------------------------------

    private static void BuildBody()
    {
        float[] bodyColor = [0.03f, 0.03f, 0.04f, 1f];
        float[] noEmit = [0f, 0f, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.AmbientAndDiffuse, bodyColor);
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
        GL.Color4(0.03f, 0.03f, 0.04f, 1f);
        GL.Disable(EnableCap.Texture2D);

        GL.Begin(PrimitiveType.Quads);

        // Голова — аппроксимация трапециевидным квадом (вместо треугольника для GL_QUADS)
        float headBW = 0.25f, headTW = 0.1f;
        float headBot = 3.1f, headTop = 3.9f;
        Quad(-headBW, headBot, headBW, headBot + 0.1f); // основание шеи
        Quad(-headBW, headBot, -headTW, headTop); // левый скос
        Quad(headTW, headTop, headBW, headBot); // правый скос
        Quad(-headTW, headTop, headTW, headTop + 0.15f); // макушка

        // Торс
        float torsoTop = 3.1f, torsoBot = 1.7f, torsoHW = 0.3f;
        Quad(-torsoHW, torsoBot, torsoHW, torsoTop);

        // Руки — тонкие квады, повёрнутые
        DrawArm(-torsoHW, torsoTop, -0.35f, 1.5f, 15f);
        DrawArm(torsoHW, torsoTop, 0.35f, 1.5f, -15f);

        // Ноги
        DrawLeg(-0.15f, torsoBot, -0.2f, 1.8f);
        DrawLeg(0.15f, torsoBot, 0.2f, 1.8f);

        GL.End();
    }

    private static void DrawArm(float startX, float topY, float endX, float length, float angle)
    {
        float bw = 0.075f;
        float rad = angle * MathF.PI / 180f;
        float dirX = MathF.Sin(rad);
        float dirY = -MathF.Cos(rad);
        float tipX = startX + dirX * length;
        float tipY = topY + dirY * length;
        // Аппроксимация руки простым квадом от старта до кончика
        Quad(startX - bw, tipY, startX + bw, topY);
    }

    private static void DrawLeg(float topX, float topY, float botX, float length)
    {
        float bw = 0.075f;
        float botY = topY - length;
        Quad(topX - bw, botY, topX + bw, topY);
    }

    // -- Глаза (emissive квады, чуть выступают вперёд) ---------------------

    private static void BuildEyes()
    {
        float w = 0.08f, h = 0.06f, y = 3.45f, sp = 0.12f, ez = D + 0.03f;

        GL.Begin(PrimitiveType.Quads);
        GL.Normal3(0f, 0f, 1f);
        // Левый
        GL.Vertex3(-sp - w, y - h, ez);
        GL.Vertex3(-sp + w, y - h, ez);
        GL.Vertex3(-sp + w, y + h, ez);
        GL.Vertex3(-sp - w, y + h, ez);
        // Правый
        GL.Vertex3(sp - w, y - h, ez);
        GL.Vertex3(sp + w, y - h, ez);
        GL.Vertex3(sp + w, y + h, ez);
        GL.Vertex3(sp - w, y + h, ez);
        GL.End();
    }

    // -- Состояния рисования -----------------------------------------------

    public override void DrawIdle(float time)
    {
        float sway = MathF.Sin(time * 1.2f) * 0.02f;
        GL.Rotate(sway * 57.2958f, 0f, 0f, 1f);

        float[] noEmit = [0f, 0f, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
        GL.Color4(0.03f, 0.03f, 0.04f, Alpha);
        GL.CallList(_bodyList);

        float pulse = 0.7f + 0.3f * MathF.Sin(time * 2f);
        float eyeR = 0.8f * pulse;
        float[] eyeEmit = [eyeR, 0f, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, eyeEmit);
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.AmbientAndDiffuse, [eyeR, 0f, 0f, Alpha]);
        GL.Color4(eyeR, 0f, 0f, Alpha);
        GL.CallList(_eyeList);

        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
    }

    public override void DrawWatched(float time, float gazeProgress)
    {
        float jitter = 0.05f + 0.1f * gazeProgress;
        float jx = (Random.Shared.NextSingle() * 2f - 1f) * jitter;
        float jy = (Random.Shared.NextSingle() * 2f - 1f) * jitter * 0.5f;
        GL.Translate(jx, jy, 0f);

        float scale = 1f + 0.1f * gazeProgress;
        GL.Scale(scale, scale, scale);

        float[] noEmit = [0f, 0f, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
        float alphaFlicker = 0.7f + 0.3f * Random.Shared.NextSingle();
        GL.Color4(0.03f, 0.03f, 0.04f, Alpha * alphaFlicker);
        GL.CallList(_bodyList);

        float pulseAmp = 0.3f + 0.7f * gazeProgress;
        float pulse = 1f - pulseAmp + pulseAmp * (0.5f + 0.5f * MathF.Sin(time * (2f + 6f * gazeProgress)));
        float eyeR = 1.0f * pulse, eyeG = 0.1f * pulse;
        float[] eyeEmit = [eyeR, eyeG, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, eyeEmit);
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.AmbientAndDiffuse, [eyeR, eyeG, 0f, Alpha]);
        GL.Color4(eyeR, eyeG, 0f, Alpha);
        GL.CallList(_eyeList);

        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
    }

    public override void DrawCharging(float time, float chargeProgress)
    {
        float jx = (Random.Shared.NextSingle() * 2f - 1f) * 0.2f;
        float jy = (Random.Shared.NextSingle() * 2f - 1f) * 0.1f;
        GL.Translate(jx, jy, 0f);

        float dx = TargetPosX - StartPosX;
        float dz = TargetPosZ - StartPosZ;
        float dist = MathF.Sqrt(dx * dx + dz * dz);
        if (dist > 0.01f)
        {
            float angle = MathF.Atan2(dx, -dz) * 57.2958f;
            GL.Rotate(angle, 0f, 1f, 0f);
            float stretch = 1f + chargeProgress;
            GL.Scale(1f, 1f, stretch);
            GL.Rotate(-angle, 0f, 1f, 0f);
        }

        float[] noEmit = [0f, 0f, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
        GL.Color4(0.03f, 0.03f, 0.04f, Alpha);
        GL.CallList(_bodyList);

        float pulse = 0.7f + 0.3f * MathF.Sin(time * 12f);
        float eyeR = 1.0f * pulse, eyeG = 0.1f * pulse;
        float[] eyeEmit = [eyeR, eyeG, 0f, 1f];
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, eyeEmit);
        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.AmbientAndDiffuse, [eyeR, eyeG, 0f, Alpha]);
        GL.Color4(eyeR, eyeG, 0f, Alpha);
        GL.CallList(_eyeList);

        GL.Material(TriangleFace.FrontAndBack, MaterialParameter.Emission, noEmit);
    }

    public override void OnTriggerJumpscare()
    {
    }
}