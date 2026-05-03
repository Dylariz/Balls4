using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Textures;

/// <summary>Легковесная обёртка над OpenGL-текстурой.</summary>
internal sealed class GlTexture
{
    public uint Id { get; private set; }

    public static GlTexture Create(Bitmap bmp, bool repeat = true)
    {
        uint[] ids = new uint[1];
        GL.GenTextures(1, ids);
        GL.BindTexture(TextureTarget.Texture2D, ids[0]);

        // Конвертируем в Format32bppArgb через Clone — GDI+ правильно выставляет alpha=255
        Bitmap work = bmp.PixelFormat == System.Drawing.Imaging.PixelFormat.Format32bppArgb
            ? bmp
            : bmp.Clone(new Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);

        var data = work.LockBits(new Rectangle(0, 0, work.Width, work.Height),
            ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        int byteCount = Math.Abs(data.Stride) * work.Height;

        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8,
            work.Width, work.Height, 0,
            OpenTK.Graphics.OpenGL.PixelFormat.Bgra, PixelType.UnsignedByte, data.Scan0);

        work.UnlockBits(data);

        if (!ReferenceEquals(work, bmp)) work.Dispose();

        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);

        int wrap = repeat ? (int)TextureWrapMode.Repeat : (int)TextureWrapMode.ClampToEdge;
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, wrap);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, wrap);

        bmp.Dispose();

        return new GlTexture { Id = ids[0] };
    }

    public void Bind()
    {
        GL.BindTexture(TextureTarget.Texture2D, Id);
    }

    public void Destroy()
    {
        if (Id != 0)
        {
            uint id = Id;
            GL.DeleteTextures(1, ref id);
            Id = 0;
        }
    }
}