using System.Collections.Generic;
using UnityEngine;

namespace Sango.Loader
{
    /// <summary>
    /// Sprite 加载器。
    ///
    /// 加载顺序：
    ///   ① 已导入为 Sprite 的 Unity 资源（Resources / 资源包由 ObjectLoader 先行处理）；
    ///   ② 外部图集解析器（预留扩展点，供后续外部图集格式注册）；
    ///   ③ 裸文件（png / jpg / jpeg）：交给 <see cref="TextureLoader"/> 加载贴图，再现场创建 Sprite。
    ///
    /// 所有创建出的 Sprite 都会按 cacheKey 缓存，避免同一张图重复 Sprite.Create。
    /// 外部图集可以在启动时通过 <see cref="RegisterAtlasResolver"/> 注册解析器，
    /// 由解析器按 "资源路径#子图名" 返回图集中的子图。
    /// </summary>
    public class SpriteLoader
    {
        /// <summary>
        /// 外部图集解析器：输入 "资源路径" 或 "资源路径#子图名"，输出已切好的 Sprite。
        /// 返回 false 表示当前资源不是该图集管理的范围，继续走默认加载流程。
        /// </summary>
        public delegate bool SpriteAtlasResolver(string assetPath, out UnityEngine.Sprite sprite);

        /// <summary>当前注册的外部图集解析器（可为空）。</summary>
        public static SpriteAtlasResolver AtlasResolver;

        static readonly Dictionary<string, UnityEngine.Sprite> spriteCache =
            new Dictionary<string, UnityEngine.Sprite>(64);

        /// <summary>注册外部图集解析器；传入 null 可取消注册。</summary>
        public static void RegisterAtlasResolver(SpriteAtlasResolver resolver)
        {
            AtlasResolver = resolver;
        }

        /// <summary>清空 Sprite 缓存（通常只在切换资源版本时调用）。</summary>
        public static void ClearCache()
        {
            spriteCache.Clear();
        }

        /// <summary>加载整张图的 Sprite。</summary>
        public static UnityEngine.Sprite LoadSprite(string assetPath)
        {
            return LoadSpriteInternal(assetPath, null);
        }

        /// <summary>
        /// 加载资源中的指定子图：
        ///   · 先尝试外部图集解析器（assetPath#spriteName）；
        ///   · 再尝试 Resources 下的多子图 Sprite；
        ///   · 都取不到时退回整张图。
        /// </summary>
        public static UnityEngine.Sprite LoadSprite(string assetPath, string spriteName)
        {
            if (string.IsNullOrEmpty(spriteName))
                return LoadSprite(assetPath);

            string key = assetPath + "#" + spriteName;
            UnityEngine.Sprite cached;
            if (spriteCache.TryGetValue(key, out cached) && cached != null)
                return cached;

            if (AtlasResolver != null)
            {
                UnityEngine.Sprite atlasSprite;
                if (AtlasResolver(key, out atlasSprite) && atlasSprite != null)
                {
                    spriteCache[key] = atlasSprite;
                    return atlasSprite;
                }
            }

            UnityEngine.Sprite[] sprites = null;
            if (CanUseResourcesPath(assetPath))
                sprites = Resources.LoadAll<UnityEngine.Sprite>(assetPath);
            if (sprites != null)
            {
                for (int i = 0; i < sprites.Length; i++)
                {
                    UnityEngine.Sprite s = sprites[i];
                    if (s != null && s.name == spriteName)
                    {
                        spriteCache[key] = s;
                        return s;
                    }
                }
            }

            return LoadSprite(assetPath);
        }

        /// <summary>
        /// 从资源包加载 Sprite：
        ///   · 优先取包内已导入的 Sprite；
        ///   · 其次取包内 Texture，现场创建 Sprite。
        /// </summary>
        public static UnityEngine.Sprite LoadSpriteFromPackage(string assetPath, string packageName)
        {
            if (string.IsNullOrEmpty(assetPath))
                return null;
            if (string.IsNullOrEmpty(packageName))
                return LoadSprite(assetPath);

            string key = "sprite_pkg:" + packageName + ":" + assetPath;
            UnityEngine.Sprite cached;
            if (spriteCache.TryGetValue(key, out cached) && cached != null)
                return cached;

            UnityEngine.Object obj = PackageManager.Instance.LoadAssets(packageName, assetPath,
                typeof(UnityEngine.Sprite));
            UnityEngine.Sprite sprite = obj as UnityEngine.Sprite;
            if (sprite != null)
            {
                spriteCache[key] = sprite;
                return sprite;
            }

            UnityEngine.Texture texture = PackageManager.Instance.LoadAssets(packageName, assetPath,
                typeof(UnityEngine.Texture)) as UnityEngine.Texture;
            return CreateSprite(texture, key);
        }

        /// <summary>
        /// 从贴图 / 图集区域创建 Sprite。
        /// 未来外部图集读到区域信息后，可直接调用本方法，无需再关心贴图加载。
        /// </summary>
        /// <param name="assetPath">贴图资源路径</param>
        /// <param name="cacheKey">缓存键；相同键只创建一次</param>
        /// <param name="rect">图集区域（贴图坐标）</param>
        /// <param name="pivot">轴心，默认中心</param>
        /// <param name="pixelsPerUnit">每单位像素</param>
        public static UnityEngine.Sprite LoadSprite(string assetPath, string cacheKey,
            Rect rect, Vector2 pivot, float pixelsPerUnit)
        {
            if (string.IsNullOrEmpty(assetPath))
                return null;

            if (string.IsNullOrEmpty(cacheKey))
                cacheKey = MakeRegionKey(assetPath, rect, pixelsPerUnit);

            UnityEngine.Sprite cached;
            if (spriteCache.TryGetValue(cacheKey, out cached) && cached != null)
                return cached;

            UnityEngine.Texture texture = TextureLoader.LoadFromFileSync(assetPath, true, false);
            return CreateSprite(texture, cacheKey, rect, pivot, pixelsPerUnit);
        }

        /// <summary>用已加载的贴图创建整图 Sprite。</summary>
        public static UnityEngine.Sprite CreateSprite(UnityEngine.Texture texture, string cacheKey)
        {
            return CreateSprite(texture, cacheKey, null, new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>用已加载的贴图创建指定区域 Sprite。</summary>
        public static UnityEngine.Sprite CreateSprite(UnityEngine.Texture texture, string cacheKey,
            Rect rect, Vector2 pivot, float pixelsPerUnit)
        {
            return CreateSprite(texture, cacheKey, (Rect?)rect, pivot, pixelsPerUnit);
        }

        static UnityEngine.Sprite CreateSprite(UnityEngine.Texture texture, string cacheKey,
            Rect? rect, Vector2 pivot, float pixelsPerUnit)
        {
            if (texture == null)
                return null;

            UnityEngine.Texture2D texture2D = texture as UnityEngine.Texture2D;
            if (texture2D == null)
                return null;

            if (string.IsNullOrEmpty(cacheKey))
                cacheKey = "tex:" + texture.GetInstanceID() + ":" +
                    (rect.HasValue ? RectKey(rect.Value) : "full");

            UnityEngine.Sprite cached;
            if (spriteCache.TryGetValue(cacheKey, out cached) && cached != null)
                return cached;

            Rect region = rect ?? new Rect(0, 0, texture2D.width, texture2D.height);
            region = ClampRect(region, texture2D.width, texture2D.height);
            if (region.width <= 0 || region.height <= 0)
                return null;

            UnityEngine.Sprite sprite = UnityEngine.Sprite.Create(texture2D, region, pivot,
                pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sprite.name = cacheKey;
            spriteCache[cacheKey] = sprite;
            return sprite;
        }

        static UnityEngine.Sprite LoadSpriteInternal(string assetPath, string cacheKey)
        {
            if (string.IsNullOrEmpty(assetPath))
                return null;

            string key = string.IsNullOrEmpty(cacheKey) ? "sprite:" + assetPath : cacheKey;
            UnityEngine.Sprite cached;
            if (spriteCache.TryGetValue(key, out cached) && cached != null)
                return cached;

            // ① 已按 Sprite 导入的 Unity 资源
            UnityEngine.Sprite sprite = null;
            if (CanUseResourcesPath(assetPath))
                sprite = Resources.Load<UnityEngine.Sprite>(assetPath);
            if (sprite != null)
            {
                spriteCache[key] = sprite;
                return sprite;
            }

            // ② 外部图集扩展点
            if (AtlasResolver != null)
            {
                UnityEngine.Sprite atlasSprite;
                if (AtlasResolver(assetPath, out atlasSprite) && atlasSprite != null)
                {
                    spriteCache[key] = atlasSprite;
                    return atlasSprite;
                }
            }

            // ③ Resources 里只导入了 Texture 的资源：取贴图后现场创建
            if (CanUseResourcesPath(assetPath))
            {
                UnityEngine.Texture2D resourceTexture = Resources.Load<UnityEngine.Texture2D>(assetPath);
                if (resourceTexture != null)
                    return CreateSprite(resourceTexture, key);
            }

            // ④ 裸文件：加载贴图后现场创建
            UnityEngine.Texture texture = TextureLoader.LoadFromFileSync(assetPath, true, false);
            return CreateSprite(texture, key);
        }

        static bool CanUseResourcesPath(string assetPath)
        {
            // mod://、http(s)://、盘符绝对路径都不是 Resources 路径，
            // 先跳过，避免 Resources.Load 打出无意义的告警。
            if (assetPath.IndexOf("://", System.StringComparison.Ordinal) >= 0)
                return false;
            return !System.IO.Path.IsPathRooted(assetPath);
        }

        static Rect ClampRect(Rect rect, int width, int height)
        {
            if (rect.x < 0) { rect.width += rect.x; rect.x = 0; }
            if (rect.y < 0) { rect.height += rect.y; rect.y = 0; }
            if (rect.x + rect.width > width)
                rect.width = width - rect.x;
            if (rect.y + rect.height > height)
                rect.height = height - rect.y;
            return rect;
        }

        static string MakeRegionKey(string assetPath, Rect rect, float pixelsPerUnit)
        {
            return "sprite:" + assetPath + ":" + RectKey(rect) + ":" + pixelsPerUnit;
        }

        static string RectKey(Rect rect)
        {
            return rect.x + "_" + rect.y + "_" + rect.width + "_" + rect.height;
        }
    }
}
