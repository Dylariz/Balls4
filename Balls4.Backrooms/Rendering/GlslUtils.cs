using System.Diagnostics;
using System.Runtime.InteropServices;
using OpenTK.Graphics.OpenGL;
using OpenTK.Mathematics;

namespace Balls4.Backrooms.Rendering;

internal static class GlslUtils
{
    public static int CompileShader(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int ok);
        string log = GL.GetShaderInfoLog(shader);
        if (ok == 0)
            Debug.Fail($"Shader compile failed ({type}):\n{log}");
        else if (!string.IsNullOrEmpty(log))
            Console.WriteLine($"[GlslUtils] {type} warning: {log}");
        return shader;
    }

    public static int LinkProgram(int vs, int fs)
    {
        int program = GL.CreateProgram();
        GL.AttachShader(program, vs);
        GL.AttachShader(program, fs);
        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int ok);
        string log = GL.GetProgramInfoLog(program);
        if (ok == 0)
            Debug.Fail($"Program link failed:\n{log}");
        else if (!string.IsNullOrEmpty(log))
            Console.WriteLine($"[GlslUtils] link warning: {log}");
        GL.DeleteShader(vs);
        GL.DeleteShader(fs);
        return program;
    }

    public static int BuildProgram(string vertSrc, string fragSrc)
    {
        int vs = CompileShader(ShaderType.VertexShader, vertSrc);
        int fs = CompileShader(ShaderType.FragmentShader, fragSrc);
        return LinkProgram(vs, fs);
    }

    public static void UniformMatrix4(int location, ref Matrix4 m)
    {
        GL.UniformMatrix4(location, false, ref m);
    }

    public static int CreateLevelVao(int vbo)
    {
        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 36, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 36, 12);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, 36, 24);
        GL.BindVertexArray(0);
        return vao;
    }

    public static int CreateLightVao(int vbo)
    {
        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 32, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 32, 12);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 32, 24);
        GL.BindVertexArray(0);
        return vao;
    }

    public static int CreateBallVao(int vbo)
    {
        int vao = GL.GenVertexArray();
        GL.BindVertexArray(vao);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 32, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 32, 12);
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 32, 24);
        GL.BindVertexArray(0);
        return vao;
    }

    public static int CreateShadowVao(int vbo)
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

    public static (int vao, int vbo, int ebo) CreateFullscreenQuadVao()
    {
        float[] verts =
        [
            0f, 0f, 0f, 0f,
            1f, 0f, 1f, 0f,
            1f, 1f, 1f, 1f,
            0f, 1f, 0f, 1f,
        ];
        uint[] indices = [0, 1, 2, 0, 2, 3];

        int vao = GL.GenVertexArray();
        int vbo = GL.GenBuffer();
        int ebo = GL.GenBuffer();

        GL.BindVertexArray(vao);

        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        var handle = GCHandle.Alloc(verts, GCHandleType.Pinned);
        try
        {
            GL.BufferData(BufferTarget.ArrayBuffer, verts.Length * sizeof(float), handle.AddrOfPinnedObject(), BufferUsageHint.StaticDraw);
        }
        finally
        {
            handle.Free();
        }

        GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
        var hIdx = GCHandle.Alloc(indices, GCHandleType.Pinned);
        try
        {
            GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), hIdx.AddrOfPinnedObject(), BufferUsageHint.StaticDraw);
        }
        finally
        {
            hIdx.Free();
        }

        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, 16, 0);
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 16, 8);

        GL.BindVertexArray(0);
        return (vao, vbo, ebo);
    }

    public static void BufferFloatData(BufferTarget target, float[] data, BufferUsageHint usage)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            GL.BufferData(target, data.Length * sizeof(float), handle.AddrOfPinnedObject(), usage);
        }
        finally
        {
            handle.Free();
        }
    }
}