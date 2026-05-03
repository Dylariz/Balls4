using OpenTK.Graphics.OpenGL;

namespace Balls4.Backrooms.Textures;

/// <summary>Фабрика OpenGL-текстур с мипмаппингом (устраняет шиммер на полу/потолке).</summary>
internal static class TextureManager
{
    public static GlTexture Create(Bitmap bmp, bool repeat = true) =>
        GlTexture.Create(bmp, repeat);

    public static GlTexture LoadFromFile(string path)
    {
        using var bmp = new Bitmap(path);
        var tex = GlTexture.Create(bmp, repeat: false);

        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return tex;
    }
}