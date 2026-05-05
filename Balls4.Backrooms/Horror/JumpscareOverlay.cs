using Balls4.Backrooms.Rendering;
using Balls4.Backrooms.Textures;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Horror;

/// <summary>
/// Финальный оверлей-jumpscare. Анимированное лицо из GIF-атласа
/// на дёргающемся динамическом фоне. 3с интенсивной анимации, затем Environment.Exit.
/// </summary>
internal sealed class JumpscareOverlay
{
	private bool _initialized;
	private float _t;
	private int _atlasTex;
	private const float TotalDuration = 3.0f;

	// Atlas layout: 10 columns x 10 rows = 100 frames
	private const int AtlasCols = 10;
	private const int AtlasRows = 10;
	private const int TotalFrames = 100;
	private const float FrameDuration = 0.06f;

	// VBO/VAO: fullscreen quad (pos2 + tc2 = 4 floats, stride=16)
	private int _quadVbo;
	private int _quadVao;
	private bool _glInit;

	// Dynamic VBO for random geometry (background flashes, glitch bars, vignette, circles)
	// Format: pos3 + color4 = 7 floats, stride=28
	private int _dynVbo;
	private int _dynVao;
	private const int DynBufMax = 4096;
	private float[] _dynBuf = new float[DynBufMax];
	private int _dynVertCount;

	private OverlayShader? _shader;
	private FlatColorShader? _flatShader;
	private int _overlayQuadVao;
	private int _overlayQuadVbo;

	public void SetShader(OverlayShader shader) => _shader = shader;
	public void SetFlatColorShader(FlatColorShader shader) => _flatShader = shader;

	public void OnInitialize()
	{
		_initialized = true;

		string path = Path.Combine(AppContext.BaseDirectory, "Textures", "jumpscare_atlas.png");
		if (!File.Exists(path))
		{
			Console.WriteLine($"[Jumpscare] Atlas not found: {path}");
			return;
		}

		try
		{
			var bytes = File.ReadAllBytes(path);
			using var ms = new MemoryStream(bytes);
			using var bmp = new Bitmap(ms);
			_atlasTex = (int)GlTexture.Create(bmp, repeat: false).Id;
			Console.WriteLine($"[Jumpscare] Atlas loaded");
		}
		catch (Exception ex)
		{
			Console.WriteLine($"[Jumpscare] Failed to load atlas: {ex.Message}");
		}
	}

	private void EnsureGl()
	{
		if (_glInit) return;
		_glInit = true;

		float[] quadData =
		[
			-0.5f, -0.5f, 0f, 0f,
			0.5f, -0.5f, 1f, 0f,
			0.5f, 0.5f, 1f, 1f,
			-0.5f, -0.5f, 0f, 0f,
			0.5f, 0.5f, 1f, 1f,
			-0.5f, 0.5f, 0f, 1f,
		];
		_quadVbo = GL.GenBuffer();
		GL.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
		GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, quadData, BufferUsageHint.StaticDraw);
		_quadVao = CreatePos2Tc2Vao(_quadVbo);

		_overlayQuadVbo = GL.GenBuffer();
		GL.BindBuffer(BufferTarget.ArrayBuffer, _overlayQuadVbo);
		GlslUtils.BufferFloatData(BufferTarget.ArrayBuffer, quadData, BufferUsageHint.StaticDraw);
		_overlayQuadVao = CreatePos2Tc2Vao(_overlayQuadVbo);

		_dynVbo = GL.GenBuffer();
		GL.BindBuffer(BufferTarget.ArrayBuffer, _dynVbo);
		GL.BufferData(BufferTarget.ArrayBuffer, DynBufMax * 4, IntPtr.Zero, BufferUsageHint.StreamDraw);
		_dynVao = CreatePos3Color4Vao(_dynVbo);

		GL.BindBuffer(BufferTarget.ArrayBuffer, 0);
	}

	private static int CreatePos2Tc2Vao(int vbo)
	{
		int vao = GL.GenVertexArray();
		GL.BindVertexArray(vao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
		GL.EnableVertexAttribArray(0);
		GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 16, 0);
		GL.EnableVertexAttribArray(1);
		GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 16, 8);
		GL.BindVertexArray(0);
		return vao;
	}

	private static int CreatePos3Color4Vao(int vbo)
	{
		int vao = GL.GenVertexArray();
		GL.BindVertexArray(vao);
		GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
		GL.EnableVertexAttribArray(0);
		GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 28, 0);
		GL.EnableVertexAttribArray(1);
		GL.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, 28, 12);
		GL.BindVertexArray(0);
		return vao;
	}

	// -- Dynamic buffer helpers --

	private void DynReset() => _dynVertCount = 0;

	private void DynVert(float x, float y, float z, float r, float g, float b, float a)
	{
		int off = _dynVertCount * 7;
		if (off + 7 > DynBufMax) return;
		_dynBuf[off] = x; _dynBuf[off + 1] = y; _dynBuf[off + 2] = z;
		_dynBuf[off + 3] = r; _dynBuf[off + 4] = g; _dynBuf[off + 5] = b; _dynBuf[off + 6] = a;
		_dynVertCount++;
	}

	private void DynQuad(float x0, float y0, float x1, float y1, float z, float r, float g, float b, float a)
	{
		DynVert(x0, y0, z, r, g, b, a);
		DynVert(x1, y0, z, r, g, b, a);
		DynVert(x1, y1, z, r, g, b, a);
		DynVert(x0, y0, z, r, g, b, a);
		DynVert(x1, y1, z, r, g, b, a);
		DynVert(x0, y1, z, r, g, b, a);
	}

	private void DynCircleFilled(float cx, float cy, float radius, float z, float r, float g, float b, float a, int seg)
	{
		for (int i = 0; i < seg; i++)
		{
			float a0 = 2f * MathF.PI * i / seg;
			float a1 = 2f * MathF.PI * (i + 1) / seg;
			DynVert(cx, cy, z, r, g, b, a);
			DynVert(cx + radius * MathF.Cos(a0), cy + radius * MathF.Sin(a0), z, r, g, b, a);
			DynVert(cx + radius * MathF.Cos(a1), cy + radius * MathF.Sin(a1), z, r, g, b, a);
		}
	}

	private void DynFlush(ref Matrix4 orthoProj, ref Matrix4 identity)
	{
		if (_dynVertCount == 0) return;

		GL.BindBuffer(BufferTarget.ArrayBuffer, _dynVbo);
		GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, _dynVertCount * 28, _dynBuf);

		bool useFlat = _flatShader != null && _flatShader.Ready;
		if (useFlat)
			_flatShader!.Begin(ref orthoProj, ref identity);

		GL.BindVertexArray(_dynVao);
		GL.DrawArrays(PrimitiveType.Triangles, 0, _dynVertCount);
		GL.BindVertexArray(0);

		if (useFlat)
			_flatShader!.End();
	}

	// -- Draw --

	public void Draw(float time, bool flashFrame, ref Matrix4 projMatrix, ref Matrix4 viewMatrix)
	{
		if (!_initialized) return;

		EnsureGl();

		_t += 0.016f;

		bool useShader = _shader != null && _shader.Ready;

		GL.Disable(EnableCap.DepthTest);
		GL.Disable(EnableCap.CullFace);
		GL.Enable(EnableCap.Blend);
		GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

		Matrix4 orthoProj = Matrix4.CreateOrthographicOffCenter(-0.5f, 0.5f, -0.5f, 0.5f, -1f, 1f);
		Matrix4 identity = Matrix4.Identity;

		if (useShader)
			_shader!.Begin(ref orthoProj, ref identity);

		float t = Math.Clamp(_t / TotalDuration, 0f, 1f);

		// === Белая вспышка (<0.05) ===
		if (_t < 0.05f)
		{
			if (useShader)
			{
				_shader!.SetAtlasUv(-1f, -1f, -1f, -1f);
				_shader.SetEmissive(1f, 1f, 1f);
				_shader.SetColor(1f, 1f, 1f, 1f);
				GL.BindVertexArray(_overlayQuadVao);
				GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
				GL.BindVertexArray(0);
			}
			goto end;
		}

		// === Динамический фон — рваные красно-чёрные вспышки ===
		DrawBackground(t, time, useShader, ref orthoProj, ref identity);

		// Build transform matrix: shake + zoom + jitter + tilt
		float shakeAmp = t < 0.3f ? t * 0.1f : 0.03f + (t - 0.3f) * 0.04f;
		shakeAmp *= 1f + 2f * MathF.Sin(time * 47f);
		float sx = (Random.Shared.NextSingle() * 2f - 1f) * shakeAmp;
		float sy = (Random.Shared.NextSingle() * 2f - 1f) * shakeAmp;

		float jx2 = 0f, jy2 = 0f;
		if (t > 0.15f)
		{
			float jerkT = (t - 0.15f) % 0.12f;
			if (jerkT < 0.03f)
			{
				float jerkStr = Math.Clamp((t - 0.15f) * 1.5f, 0f, 1f) * 0.06f;
				jx2 = (Random.Shared.NextSingle() * 2f - 1f) * jerkStr;
				jy2 = (Random.Shared.NextSingle() * 2f - 1f) * jerkStr;
			}
		}

		float zoom;
		if (t < 0.2f)
			zoom = 0.5f + 2.5f * (t / 0.2f) * (t / 0.2f);
		else if (t < 0.5f)
			zoom = 3.0f + (t - 0.2f) * 4f;
		else
			zoom = 4.2f + (t - 0.5f) * 6f;

		float distort = t < 0.2f ? t / 0.2f : 1f;
		float imgJx = distort * (Random.Shared.NextSingle() * 2f - 1f) * 0.015f;
		float imgJy = distort * (Random.Shared.NextSingle() * 2f - 1f) * 0.01f;

		float tiltRad = distort * MathF.Sin(time * 23f) * 0.08f;

		Matrix4 modelMat = Matrix4.CreateTranslation(sx + jx2 + imgJx, sy + jy2 + imgJy, 0f)
			* Matrix4.CreateScale(zoom, zoom, 1f)
			* Matrix4.CreateRotationZ(tiltRad);

		// === Кадр из атласа ===
		if (_atlasTex != 0)
		{
			DrawAtlasFrame(t, useShader, ref modelMat);
		}

		// === Красный пульсирующий оверлей ===
		float tintBase = t * 0.4f;
		float tintFlicker = 0.2f * MathF.Sin(time * 25f) * MathF.Sin(time * 37f);
		float tintAlpha = Math.Clamp(tintBase + tintFlicker, 0f, 0.7f);

		if (useShader)
		{
			_shader!.SetAtlasUv(-1f, -1f, -1f, -1f);
			_shader.SetEmissive(0f, 0f, 0f);
			_shader.SetColor(1f, 0f, 0f, tintAlpha);
			Matrix4 id = Matrix4.Identity;
			_shader.SetModelMatrix(ref id);
			GL.BindVertexArray(_overlayQuadVao);
			GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
			GL.BindVertexArray(0);
		}

		// === Виньетка (4 прямоугольника) — через FlatColorShader ===
		{
			float vigSize = 0.5f - t * 0.25f;
			float vigA = 0.5f + t * 0.4f;

			DynReset();
			DynQuad(-0.5f, vigSize, 0.5f, 0.5f, 0f, 0f, 0f, 0f, vigA);
			DynQuad(-0.5f, -0.5f, 0.5f, -vigSize, 0f, 0f, 0f, 0f, vigA);
			DynQuad(-0.5f, -vigSize, -vigSize, vigSize, 0f, 0f, 0f, 0f, vigA);
			DynQuad(vigSize, -vigSize, 0.5f, vigSize, 0f, 0f, 0f, 0f, vigA);
			DynFlush(ref orthoProj, ref identity);
		}

		// === Белые резкие вспышки (после 0.3) ===
		if (t > 0.3f && Random.Shared.NextSingle() < 0.15f)
		{
			if (useShader)
			{
				_shader!.SetAtlasUv(-1f, -1f, -1f, -1f);
				_shader.SetEmissive(1f, 1f, 1f);
				_shader.SetColor(1f, 1f, 1f, 0.5f + Random.Shared.NextSingle() * 0.5f);
				Matrix4 id2 = Matrix4.Identity;
				_shader.SetModelMatrix(ref id2);
				GL.BindVertexArray(_overlayQuadVao);
				GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
				GL.BindVertexArray(0);
			}
		}

		// === Глитч-полосы (после 0.4) — через FlatColorShader ===
		if (t > 0.4f && Random.Shared.NextSingle() < 0.5f)
		{
			int bars = Random.Shared.Next(2, 8);

			DynReset();
			for (int b = 0; b < bars; b++)
			{
				float by = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
				float bh = 0.002f + Random.Shared.NextSingle() * 0.01f;
				float bx = (Random.Shared.NextSingle() * 2f - 1f) * 0.3f;
				float bw = 0.1f + Random.Shared.NextSingle() * 0.4f;
				float gr = Random.Shared.NextSingle();
				DynQuad(bx - bw, by - bh, bx + bw, by + bh, 0.003f, gr * 0.3f, 0f, 0f, 0.8f);
			}
			DynFlush(ref orthoProj, ref identity);
		}

		// === Чёрная дыра (>75%) — через FlatColorShader ===
		if (t > 0.75f)
		{
			float collapse = (t - 0.75f) / 0.25f;
			float holeR = 0.5f * (1f - collapse * collapse);

			DynReset();
			DynQuad(-0.5f, holeR, 0.5f, 0.5f, 0f, 0f, 0f, 0f, 1f);
			DynQuad(-0.5f, -0.5f, 0.5f, -holeR, 0f, 0f, 0f, 0f, 1f);
			DynQuad(-0.5f, -holeR, -holeR, holeR, 0f, 0f, 0f, 0f, 1f);
			DynQuad(holeR, -holeR, 0.5f, holeR, 0f, 0f, 0f, 0f, 1f);
			DynFlush(ref orthoProj, ref identity);
		}

	end:
		if (useShader)
			_shader!.End();

		GL.Enable(EnableCap.DepthTest);
		GL.Enable(EnableCap.CullFace);

		if (_t >= TotalDuration)
			Environment.Exit(0);
	}

	// -- Динамический фон --------------------------------------------------

	private void DrawBackground(float t, float time, bool useShader, ref Matrix4 orthoProj, ref Matrix4 identity)
	{
		DynReset();

		DynQuad(-0.5f, -0.5f, 0.5f, 0.5f, 0f, 0f, 0f, 0f, 1f);

		int flashes = (int)(6 + t * 15);
		for (int i = 0; i < flashes; i++)
		{
			float fx = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
			float fy = (Random.Shared.NextSingle() * 2f - 1f) * 0.5f;
			float fw = 0.03f + Random.Shared.NextSingle() * 0.15f;
			float fh = 0.003f + Random.Shared.NextSingle() * 0.04f;
			float pulse = MathF.Sin(time * 30f + i * 1.7f) * 0.5f + 0.5f;
			float r = 0.15f * pulse + 0.05f * t;
			float a = 0.6f * pulse;
			DynQuad(fx - fw, fy - fh, fx + fw, fy + fh, 0f, r, 0f, 0f, a);
		}

		if (t > 0.2f)
		{
			float bgA = Math.Clamp((t - 0.2f) * 1.5f, 0f, 0.5f);
			for (int i = 0; i < 4; i++)
			{
				float bx = (Random.Shared.NextSingle() * 2f - 1f) * 0.4f;
				float by = (Random.Shared.NextSingle() * 2f - 1f) * 0.4f;
				float br = 0.05f + Random.Shared.NextSingle() * 0.12f;
				DynCircleFilled(bx, by, br, 0f, 0.12f * bgA, 0f, 0.02f * bgA, bgA, 10);
			}
		}

		DynFlush(ref orthoProj, ref identity);
	}

	// -- Кадр из спрайт-атласа --------------------------------------------

	private void DrawAtlasFrame(float t, bool useShader, ref Matrix4 modelMat)
	{
		if (!useShader) return;

		int frame = (int)(_t / FrameDuration) % TotalFrames;
		int col = frame % AtlasCols;
		int row = frame / AtlasCols;

		float u0 = (float)col / AtlasCols;
		float u1 = (float)(col + 1) / AtlasCols;
		float v0 = (float)row / AtlasRows;
		float v1 = (float)(row + 1) / AtlasRows;

		_shader!.SetAtlasUv(u0, v0, u1, v1);
		_shader.SetEmissive(0f, 0f, 0f);
		_shader.SetColor(1f, 1f, 1f, 1f);
		_shader.SetModelMatrix(ref modelMat);

		GL.ActiveTexture(TextureUnit.Texture0);
		GL.BindTexture(TextureTarget.Texture2D, _atlasTex);
		_shader.SetTexture(0);

		float halfW = 0.18f, halfH = 0.22f;
		float[] atlasQuadData =
		[
			-halfW, -halfH, 0f, 1f,
			halfW, -halfH, 1f, 1f,
			halfW, halfH, 1f, 0f,
			-halfW, -halfH, 0f, 1f,
			halfW, halfH, 1f, 0f,
			-halfW, halfH, 0f, 0f,
		];

		GL.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
		GL.BufferSubData(BufferTarget.ArrayBuffer, IntPtr.Zero, atlasQuadData.Length * 4, atlasQuadData);
		GL.BindVertexArray(_quadVao);
		GL.DrawArrays(PrimitiveType.Triangles, 0, 6);
		GL.BindVertexArray(0);

		GL.BindTexture(TextureTarget.Texture2D, 0);
	}
}
