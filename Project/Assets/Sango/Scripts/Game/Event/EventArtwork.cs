using System;
using System.IO;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.UI;
using UnityObject = UnityEngine.Object;

namespace Sango.Core.Event
{
    internal static class EventArtwork
    {
        internal const int PictureCount = 49;
        internal const int SceneCount = 14;

        // Without an extension the content loader tries PNG/JPG/JPEG in each
        // override directory before looking in the base content directory.
        internal static string FileStem(int index, bool scene) =>
            scene ? $"eve_scene_{index:D2}" : $"eve_picture_{index:D2}";

        // 67B45D..67B476, 77B49C group 4. Gallery indices are zero based.
        internal static int PictureEntry(int index) => (uint)index < PictureCount ? 9 + index : -1;

        // 67A519..67A53C, 4311C0 and 77B55C groups 2 and 1.
        internal static int SceneEntry(int index) => index switch
        {
            >= 0 and < 8 => 58 + index,
            >= 8 and < SceneCount => 3 + index - 8,
            _ => -1
        };

        // The cache owns external images. Only textures decoded directly from LINK
        // belong to the current event and should be released when its window closes.
        internal static Texture Load(string name, int index, out Texture2D owned, bool scene = false)
        {
            owned = null;
            if (!string.IsNullOrEmpty(name))
            {
                var custom = GameRenderHelper.LoadEventPicture(name);
                if (custom != null) return custom;
            }
            int entry = scene ? SceneEntry(index) : PictureEntry(index);
            if (entry < 0) return null;
            var external = GameRenderHelper.LoadEventPicture(FileStem(index, scene));
            if (external != null) return external;

            string path = Sango.Path.FindFileExact("Assets/san11pkres.bin");
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                using var archive = new San11Archive(path);
                owned = Decode(archive, entry);
                return owned;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                                       ex is UnauthorizedAccessException || ex is OverflowException)
            {
                Log.Warning($"事件插画 LINK {entry} 读取失败：{ex.Message}");
                return null;
            }
        }

        internal static Texture2D Decode(San11Archive archive, int entry, bool readable = false)
        {
            var data = archive.Read(entry, "WFTX");
            var pixels = data.Pixels(out int width, out int height, -1);
            // WFTX starts at the top, SetPixels32 at the bottom.
            for (int y = 0; y < height / 2; ++y)
            {
                int top = y * width, bottom = (height - 1 - y) * width;
                for (int x = 0; x < width; ++x)
                    (pixels[top + x], pixels[bottom + x]) = (pixels[bottom + x], pixels[top + x]);
            }
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = $"Event LINK {entry}", wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, !readable);
            return tex;
        }

        internal static void Release(UnityObject obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityObject.Destroy(obj);
            else UnityObject.DestroyImmediate(obj);
        }
    }

    // This layer stays behind the dialogue and choice windows across multiple stages.
    internal sealed class EventBackdrop : IDisposable
    {
        RawImage image;
        Texture2D owned;

        internal void Show(Transform root, Texture texture, Texture2D decoded, float fade)
        {
            if (image == null)
            {
                var go = new GameObject("Event backdrop", typeof(RectTransform), typeof(Canvas), typeof(RawImage));
                go.layer = root.gameObject.layer;
                go.transform.SetParent(root, false);
                var canvas = go.GetComponent<Canvas>();
                canvas.overrideSorting = true;
                canvas.sortingLayerName = "Pop";
                canvas.sortingOrder = 100; // window_event_picture 110, window_dialog5 550
                image = go.GetComponent<RawImage>();
                image.raycastTarget = false;
                var rect = image.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }

            image.texture = texture;
            EventArtwork.Release(owned);
            owned = decoded;
            image.canvasRenderer.SetAlpha(fade > 0 ? 0 : 1);
            if (fade > 0) image.CrossFadeAlpha(1, fade, true);
            var bounds = image.rectTransform.rect;
            float screen = bounds.width / Mathf.Max(1, bounds.height);
            float aspect = (float)texture.width / texture.height;
            float w = Mathf.Min(1, screen / aspect), h = Mathf.Min(1, aspect / Mathf.Max(.01f, screen));
            image.uvRect = new Rect((1 - w) / 2, (1 - h) / 2, w, h);
        }

        public void Dispose()
        {
            if (image != null)
            {
                image.gameObject.SetActive(false);
                EventArtwork.Release(image.gameObject);
                image = null;
            }
            EventArtwork.Release(owned);
            owned = null;
        }
    }
}
