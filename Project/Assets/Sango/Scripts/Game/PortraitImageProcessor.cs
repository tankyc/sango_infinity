using System;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>
    /// 单个肖像槽位的裁切参数（归一化 UV 坐标，原点左下角）。
    /// </summary>
    [Serializable]
    public struct PortraitCropParams
    {
        public float centerX;
        public float centerY;
        public float zoom;
        public bool flipX;

        public static PortraitCropParams DefaultHalfBody()
        {
            return new PortraitCropParams
            {
                centerX = 0.5f,
                centerY = 0.5f,
                zoom = 1.0f,
                flipX = false
            };
        }

        public static PortraitCropParams DefaultAvatar()
        {
            return new PortraitCropParams
            {
                centerX = 0.5f,
                centerY = 0.62f,
                zoom = 1.6f,
                flipX = false
            };
        }

        public static PortraitCropParams DefaultCritical()
        {
            return new PortraitCropParams
            {
                centerX = 0.5f,
                centerY = 0.5f,
                zoom = 1.0f,
                flipX = false
            };
        }
    }

    /// <summary>
    /// 肖像图片加载、归一化裁切数学、超采样导出与 PNG 编码工具。
    /// </summary>
    public static class PortraitImageProcessor
    {
        public const int HalfBodyWidth = 240;
        public const int HalfBodyHeight = 240;
        public const int AvatarWidth = 64;
        public const int AvatarHeight = 80;
        public const int CriticalWidth = 512;
        public const int CriticalHeight = 512;

        public const int MaxSourceDimension = 2048;
        public const float MinZoom = 1.0f;
        public const float MaxZoom = 6.0f;

        /// <summary>
        /// 按 cover-fit 计算归一化裁切框，并将 zoom / centerX / centerY 钳位到合法范围后写回 crop。
        /// </summary>
        public static Rect ComputeCropUVRect(int srcWidth, int srcHeight, int dstWidth, int dstHeight, ref PortraitCropParams crop)
        {
            if (srcWidth <= 0 || srcHeight <= 0 || dstWidth <= 0 || dstHeight <= 0)
            {
                crop.zoom = MinZoom;
                crop.centerX = 0.5f;
                crop.centerY = 0.5f;
                return new Rect(0f, 0f, 1f, 1f);
            }

            float srcAspect = (float)srcWidth / srcHeight;
            float dstAspect = (float)dstWidth / dstHeight;

            float baseW;
            float baseH;
            if (srcAspect >= dstAspect)
            {
                // 原图更宽：高度铺满，裁切左右
                baseH = 1f;
                baseW = dstAspect / srcAspect;
            }
            else
            {
                // 原图更高：宽度铺满，裁切上下
                baseW = 1f;
                baseH = srcAspect / dstAspect;
            }

            if (float.IsNaN(crop.zoom) || float.IsInfinity(crop.zoom)) crop.zoom = MinZoom;
            if (float.IsNaN(crop.centerX) || float.IsInfinity(crop.centerX)) crop.centerX = 0.5f;
            if (float.IsNaN(crop.centerY) || float.IsInfinity(crop.centerY)) crop.centerY = 0.5f;

            crop.zoom = Mathf.Clamp(crop.zoom, MinZoom, MaxZoom);

            float uvW = Mathf.Clamp01(baseW / crop.zoom);
            float uvH = Mathf.Clamp01(baseH / crop.zoom);

            float halfW = uvW * 0.5f;
            float halfH = uvH * 0.5f;

            crop.centerX = Mathf.Clamp(crop.centerX, halfW, 1f - halfW);
            crop.centerY = Mathf.Clamp(crop.centerY, halfH, 1f - halfH);

            return new Rect(crop.centerX - halfW, crop.centerY - halfH, uvW, uvH);
        }

        /// <summary>
        /// 将正向裁切框转换为 RawImage.uvRect（flipX 时负宽实现零开销水平镜像预览）。
        /// </summary>
        public static Rect ToPreviewUVRect(Rect cropUv, bool flipX)
        {
            if (!flipX) return cropUv;
            return new Rect(cropUv.xMax, cropUv.y, -cropUv.width, cropUv.height);
        }

        /// <summary>
        /// 将视口拖拽像素位移换算为裁切中心偏移（画面跟随手指/鼠标移动方向）。
        /// </summary>
        public static void ApplyPanDelta(ref PortraitCropParams crop, Vector2 dragDeltaPx, Vector2 viewportSizePx, Rect currentCropUv)
        {
            if (viewportSizePx.x <= 0.001f || viewportSizePx.y <= 0.001f) return;

            float du = (dragDeltaPx.x / viewportSizePx.x) * currentCropUv.width;
            float dv = (dragDeltaPx.y / viewportSizePx.y) * currentCropUv.height;

            if (crop.flipX)
                crop.centerX += du;
            else
                crop.centerX -= du;

            crop.centerY -= dv;
        }

        /// <summary>
        /// 从本地路径加载原图纹理（支持 PNG / JPG / JPEG / 24或32位 BI_RGB BMP），并自动限制最大边至 2048。
        /// </summary>
        public static Texture2D LoadSourceTextureFromFile(string filePath, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(filePath) || !System.IO.File.Exists(filePath))
            {
                error = "图片文件不存在";
                return null;
            }

            byte[] bytes;
            try
            {
                bytes = System.IO.File.ReadAllBytes(filePath);
            }
            catch (Exception e)
            {
                error = "读取图片失败: " + e.Message;
                return null;
            }

            return LoadSourceTextureFromBytes(bytes, out error);
        }

        internal static Texture2D LoadSourceTextureFromBytes(byte[] bytes, out string error)
        {
            error = null;
            if (bytes == null || bytes.Length < 4)
            {
                error = "图片文件为空或已损坏";
                return null;
            }

            Texture2D tex = null;
            if (bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
            {
                tex = DecodeBmp(bytes, out error);
                if (tex == null) return null;
            }
            else
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(tex, bytes, false) || tex.width <= 0 || tex.height <= 0)
                {
                    DestroyTemp(tex);
                    error = "无法解码所选图片（支持 PNG/JPG/BMP）";
                    return null;
                }
            }

            int maxEdge = Mathf.Max(tex.width, tex.height);
            if (maxEdge > MaxSourceDimension)
            {
                float scale = (float)MaxSourceDimension / maxEdge;
                int newW = Mathf.Max(1, Mathf.RoundToInt(tex.width * scale));
                int newH = Mathf.Max(1, Mathf.RoundToInt(tex.height * scale));
                Texture2D shrunk = ResizeBilinear(tex, newW, newH);
                DestroyTemp(tex);
                tex = shrunk;
            }

            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            return tex;
        }

        /// <summary>
        /// 使用超采样盒式双线性滤波，将 source 按 crop 导出为精确尺寸的 RGBA32 Texture2D。
        /// </summary>
        public static Texture2D RenderCropToTexture2D(Texture2D source, int dstWidth, int dstHeight, PortraitCropParams crop)
        {
            if (source == null || dstWidth <= 0 || dstHeight <= 0)
                return null;

            Texture2D readable = source;
            bool createdReadable = false;
            if (!source.isReadable)
            {
                readable = CopyToReadable(source);
                createdReadable = true;
            }

            try
            {
                int srcW = readable.width;
                int srcH = readable.height;
                Color32[] srcPixels = readable.GetPixels32();
                Rect uv = ComputeCropUVRect(srcW, srcH, dstWidth, dstHeight, ref crop);

                float srcCropW = uv.width * srcW;
                float srcCropH = uv.height * srcH;
                int samplesX = Mathf.Clamp(Mathf.CeilToInt(srcCropW / dstWidth), 1, 4);
                int samplesY = Mathf.Clamp(Mathf.CeilToInt(srcCropH / dstHeight), 1, 4);
                float invSamples = 1f / (samplesX * samplesY);

                Color32[] dstPixels = new Color32[dstWidth * dstHeight];

                for (int y = 0; y < dstHeight; y++)
                {
                    int rowOffset = y * dstWidth;
                    for (int x = 0; x < dstWidth; x++)
                    {
                        float r = 0f, g = 0f, b = 0f, a = 0f;
                        for (int sy = 0; sy < samplesY; sy++)
                        {
                            float ny = (y + (sy + 0.5f) / samplesY) / dstHeight;
                            float v = Mathf.Clamp01(uv.y + ny * uv.height);
                            for (int sx = 0; sx < samplesX; sx++)
                            {
                                float nx = (x + (sx + 0.5f) / samplesX) / dstWidth;
                                if (crop.flipX) nx = 1f - nx;
                                float u = Mathf.Clamp01(uv.x + nx * uv.width);
                                SampleBilinearColor32(srcPixels, srcW, srcH, u, v, out float sr, out float sg, out float sb, out float sa);
                                r += sr;
                                g += sg;
                                b += sb;
                                a += sa;
                            }
                        }
                        dstPixels[rowOffset + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(r * invSamples), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(g * invSamples), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(b * invSamples), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(a * invSamples), 0, 255));
                    }
                }

                Texture2D result = new Texture2D(dstWidth, dstHeight, TextureFormat.RGBA32, false);
                result.SetPixels32(dstPixels);
                result.Apply(false, false);
                result.wrapMode = TextureWrapMode.Clamp;
                return result;
            }
            finally
            {
                if (createdReadable && readable != null)
                    DestroyTemp(readable);
            }
        }

        public static byte[] EncodePng(Texture2D texture)
        {
            if (texture == null) return null;
            return ImageConversion.EncodeToPNG(texture);
        }

        private static Texture2D CopyToReadable(Texture2D source)
        {
            RenderTexture rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                Texture2D copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
                copy.Apply(false, false);
                return copy;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static void SampleBilinearColor32(
            Color32[] src, int srcW, int srcH, float u, float v,
            out float r, out float g, out float b, out float a)
        {
            float fx = Mathf.Clamp(u * srcW - 0.5f, 0f, srcW - 1f);
            float fy = Mathf.Clamp(v * srcH - 0.5f, 0f, srcH - 1f);
            int x0 = (int)fx;
            int y0 = (int)fy;
            int x1 = x0 + 1 < srcW ? x0 + 1 : x0;
            int y1 = y0 + 1 < srcH ? y0 + 1 : y0;
            float tx = fx - x0;
            float ty = fy - y0;
            float itx = 1f - tx;
            float ity = 1f - ty;

            int row0 = y0 * srcW;
            int row1 = y1 * srcW;
            Color32 c00 = src[row0 + x0];
            Color32 c10 = src[row0 + x1];
            Color32 c01 = src[row1 + x0];
            Color32 c11 = src[row1 + x1];

            float w00 = itx * ity;
            float w10 = tx * ity;
            float w01 = itx * ty;
            float w11 = tx * ty;

            r = c00.r * w00 + c10.r * w10 + c01.r * w01 + c11.r * w11;
            g = c00.g * w00 + c10.g * w10 + c01.g * w01 + c11.g * w11;
            b = c00.b * w00 + c10.b * w10 + c01.b * w01 + c11.b * w11;
            a = c00.a * w00 + c10.a * w10 + c01.a * w01 + c11.a * w11;
        }

        private static Texture2D ResizeBilinear(Texture2D source, int newW, int newH)
        {
            // 等比缩放，保持全图不裁切
            Texture2D readable = source;
            bool createdReadable = false;
            if (!source.isReadable)
            {
                readable = CopyToReadable(source);
                createdReadable = true;
            }
            try
            {
                int srcW = readable.width;
                int srcH = readable.height;
                Color32[] srcPixels = readable.GetPixels32();
                int samplesX = Mathf.Clamp(Mathf.CeilToInt((float)srcW / newW), 1, 4);
                int samplesY = Mathf.Clamp(Mathf.CeilToInt((float)srcH / newH), 1, 4);
                float inv = 1f / (samplesX * samplesY);
                Color32[] pixels = new Color32[newW * newH];
                for (int y = 0; y < newH; y++)
                {
                    int row = y * newW;
                    for (int x = 0; x < newW; x++)
                    {
                        float r = 0f, g = 0f, b = 0f, a = 0f;
                        for (int sy = 0; sy < samplesY; sy++)
                        {
                            float v = (y + (sy + 0.5f) / samplesY) / newH;
                            for (int sx = 0; sx < samplesX; sx++)
                            {
                                float u = (x + (sx + 0.5f) / samplesX) / newW;
                                SampleBilinearColor32(srcPixels, srcW, srcH, u, v, out float sr, out float sg, out float sb, out float sa);
                                r += sr; g += sg; b += sb; a += sa;
                            }
                        }
                        pixels[row + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(r * inv), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(g * inv), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(b * inv), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(a * inv), 0, 255));
                    }
                }
                Texture2D dst = new Texture2D(newW, newH, TextureFormat.RGBA32, false);
                dst.SetPixels32(pixels);
                dst.Apply(false, false);
                return dst;
            }
            finally
            {
                if (createdReadable && readable != null)
                    DestroyTemp(readable);
            }
        }

        private static Texture2D DecodeBmp(byte[] bytes, out string error)
        {
            error = null;
            if (bytes.Length < 54)
            {
                error = "BMP 文件头不完整";
                return null;
            }

            int pixelOffset = BitConverter.ToInt32(bytes, 10);
            int headerSize = BitConverter.ToInt32(bytes, 14);
            if (headerSize < 40)
            {
                error = "不支持的 BMP 格式（仅支持 24/32 位无压缩 BMP）";
                return null;
            }

            int width = BitConverter.ToInt32(bytes, 18);
            int rawHeight = BitConverter.ToInt32(bytes, 22);
            short bitCount = BitConverter.ToInt16(bytes, 28);
            int compression = BitConverter.ToInt32(bytes, 30);

            bool topDown = rawHeight < 0;
            long absH = Math.Abs((long)rawHeight);

            if (width <= 0 || width > 16384 || absH <= 0 || absH > 16384 || (bitCount != 24 && bitCount != 32) || (compression != 0 && compression != 3))
            {
                error = "仅支持 24/32 位无压缩 BMP 图片（尺寸不超过 16384×16384）";
                return null;
            }

            int height = (int)absH;

            int bytesPerPixel = bitCount / 8;
            int stride = ((width * bytesPerPixel + 3) / 4) * 4;
            if (pixelOffset < 0 || (long)pixelOffset + (long)stride * height > bytes.Length)
            {
                error = "BMP 像素数据越界或文件损坏";
                return null;
            }

            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                int srcRow = topDown ? (height - 1 - y) : y;
                int rowStart = pixelOffset + srcRow * stride;
                int dstStart = y * width;
                for (int x = 0; x < width; x++)
                {
                    int idx = rowStart + x * bytesPerPixel;
                    byte b = bytes[idx];
                    byte g = bytes[idx + 1];
                    byte r = bytes[idx + 2];
                    byte a = bytesPerPixel == 4 ? bytes[idx + 3] : (byte)255;
                    if (bytesPerPixel == 4 && compression == 0) a = 255;
                    pixels[dstStart + x] = new Color32(r, g, b, a);
                }
            }

            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        public static void DestroyTemp(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(obj);
            else
                UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
