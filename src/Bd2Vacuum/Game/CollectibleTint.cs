using UnityEngine;

namespace Bd2Vacuum.Game;

internal static class CollectibleTint
{
    // 原生贴图自带颜色。每种贴图只在首次显示时取一次亮度，保留透明度和明暗层次。
    public static Texture2D Neutral(Texture source, Rect uv)
    {
        int width = Mathf.RoundToInt(source.width * uv.width), height = Mathf.RoundToInt(source.height * uv.height);
        var previous = RenderTexture.active;
        var buffer = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        try
        {
            Graphics.Blit(source, buffer, uv.size, uv.position);
            RenderTexture.active = buffer;
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            var pixels = texture.GetPixels32();
            for (var i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                var value = Math.Max(p.r, Math.Max(p.g, p.b));
                pixels[i] = new Color32(value, value, value, p.a);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(buffer);
        }
    }
}
