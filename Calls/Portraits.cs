using UnityEngine;

namespace Sideload.Calls
{
    /// <summary>
    /// Caller pictures for the pages. A page draws a runtime picture from PNG bytes (<c>s1://</c>), and the game's
    /// mugshots are sprites on textures the CPU cannot read, so the sprite's rectangle is drawn through the GPU into
    /// a readable texture once and encoded. Cached per sprite for the session.
    /// </summary>
    internal static class Portraits
    {
        private static readonly Dictionary<int, byte[]> _bySprite = new Dictionary<int, byte[]>();

        /// <summary>PNG bytes of a sprite, or null when it cannot be read.</summary>
        internal static byte[] Png(Sprite sprite)
        {
            if (sprite == null) return null;
            int key = sprite.GetInstanceID();
            if (_bySprite.TryGetValue(key, out byte[] cached)) return cached;

            byte[] png = null;
            RenderTexture previous = RenderTexture.active;
            RenderTexture rt = null;
            try
            {
                Texture2D source = sprite.texture;
                Rect r = sprite.textureRect;
                rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;

                var cut = new Texture2D(Mathf.Max(1, (int)r.width), Mathf.Max(1, (int)r.height), TextureFormat.RGBA32, false);
                cut.ReadPixels(new Rect(r.x, r.y, cut.width, cut.height), 0, 0);
                cut.Apply();
                png = ImageConversion.EncodeToPNG(cut);
                UnityEngine.Object.Destroy(cut);
            }
            catch (Exception e)
            {
                Core.Log?.Warning($"calls: the picture '{sprite.name}' could not be read, the page shows initials instead: {e.Message}");
            }
            finally
            {
                RenderTexture.active = previous;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }

            _bySprite[key] = png;
            return png;
        }

        /// <summary>A sprite from whatever a mod handed over as the caller's picture: a Sprite, a Texture2D, or
        /// nothing usable (null).</summary>
        internal static Sprite FromObject(object picture, string callId)
        {
            if (picture == null) return null;
            if (picture is Sprite sprite && sprite != null) return sprite;
            if (picture is Texture2D texture && texture != null)
            {
                Sprite made = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                made.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return made;
            }
            Core.Log?.Warning($"calls: the picture for '{callId}' is a {picture.GetType().Name}, not a Sprite or Texture2D - it is ignored.");
            return null;
        }
    }
}
