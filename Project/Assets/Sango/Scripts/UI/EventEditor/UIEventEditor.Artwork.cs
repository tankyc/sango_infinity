using System;
using Newtonsoft.Json.Linq;
using Sango.Core;
using Sango.Core.Event;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    public sealed partial class UIEventEditor
    {
        // 编辑器只持有一张预览图。来自游戏资源缓存的纹理由缓存管理。
        Texture picture;
        Texture2D ownedPicture, pickedSource;
        string pictureName;
        int pictureIndex;
        bool pictureScene, pictureVisible;
        internal Action<Action<string>, Action, Action<string>> ImagePicker = NativeImagePicker.PickImage;

        void ReleaseCropSource()
        {
            EventArtwork.Release(pickedSource);
            pickedSource = null;
        }

        void ReleasePicture()
        {
            EventArtwork.Release(ownedPicture);
            ownedPicture = null;
            picture = null;
        }

        Texture GetPicture(JObject p, bool scene)
        {
            if (p == null || (scene && p.Value<bool>("Close"))) return null;
            string name = Str(p, "Image");
            int index = p.Value<int?>(scene ? "EveScene" : "EvePicture") ?? -1;
            if (name.Length == 0 && index < 0) return null;
            pictureVisible = true;
            if (picture && pictureName == name && pictureIndex == index && pictureScene == scene) return picture;
            ReleasePicture();
            pictureName = name;
            pictureIndex = index;
            pictureScene = scene;
            if (document.TryGetPicture(name, out var png))
            {
                ownedPicture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                if (ownedPicture.LoadImage(png, true)) picture = ownedPicture;
                else ReleasePicture();
            }
            else
            {
                try { picture = EventArtwork.Load(name, index, out ownedPicture, scene); }
                catch (Exception e)
                {
                    // 手填的资源路径无效时，仍要能重新选择相册图片。
                    ReleasePicture();
                    Debug.LogWarning("无法预览事件图片 " + e.Message);
                }
            }
            return picture;
        }

        string ImageCaption(JObject p)
        {
            string name = Str(p, "Image");
            if (document.TryGetPicture(name, out _)) return "相册图片 · 待保存";
            return name.StartsWith("event_", StringComparison.Ordinal) && name.EndsWith(".png", StringComparison.Ordinal)
                ? "自建图片" : name;
        }

        void ImageReference(JObject p, bool scene)
        {
            // 演出优先使用名称。仅在没有指定图片时显示编号，保留原来的编号供清空名称后回退。
            if (Str(p, "Image") == "")
            {
                if (scene) Number(p, "EveScene", "场景编号 · -1 关闭", -1, -1, EventArtwork.SceneCount - 1);
                else Number(p, "EvePicture", "插图编号", -1, -1, EventArtwork.PictureCount - 1);
            }
            Field("图片名称", ImageCaption(p), () => InputBox("图片名称", Str(p, "Image"), value =>
            {
                Set(p, "Image", value.Trim());
                if (scene && value.Trim().Length > 0) dirty |= p.Remove("Close");
            }));
        }

        static RawImage PictureView(RectTransform parent, Texture source, float aspect, bool interactive = false)
        {
            var r = Fill(parent, interactive ? "Crop" : "Artwork");
            var image = r.gameObject.AddComponent<RawImage>();
            image.texture = source;
            image.raycastTarget = interactive;
            var fit = r.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = aspect;
            return image;
        }

        void PreviewPicture(JObject p, bool scene)
        {
            var tex = GetPicture(p, scene);
            if (tex) PictureView(Cell(Row(282), 0, 1), tex, (float)tex.width / tex.height);
        }

        void ArtworkFields(JObject p, bool scene)
        {
            var tex = GetPicture(p, scene);
            if (!tex)
            {
                Line("从相册导入图片", () => PickPicture(p, scene), Jade);
                if (Str(p, "Image") != "") Hint("图片未找到，可重新导入或检查图片名称。", Gold);
                return;
            }

            var row = Row(244);
            var thumb = Cell(row, 0, .55f);
            Paint(thumb, Slate);
            PictureView(thumb, tex, (float)tex.width / tex.height);
            var tools = Cell(row, .55f, 1);
            Button(Cell(Band(tools, "Import", 0, 78), 0, 1), "从相册换图", () => PickPicture(p, scene), Deep, Jade);
            Button(Cell(Band(tools, "Adjust", 78, 78), 0, 1), "编辑图片", () => CropPicture(p, scene, tex, false));
            Button(Cell(Band(tools, "Remove", 156, 78), 0, 1), "移除图片", () =>
                Dialog("移除这条指令的图片？原图和其他指令不受影响。", () =>
                {
                    p.Remove("Image");
                    p.Remove(scene ? "EveScene" : "EvePicture");
                    dirty = true;
                }, "移除", true), Slate, Red);
        }

        void PickPicture(JObject p, bool scene)
        {
            var box = Overlay(194);
            Label(Cell(Band(box, "Prompt", 0, 92), 0, 1), "正在等待相册选择…", 25, Gold, TextAnchor.MiddleCenter);
            Button(Cell(Band(box, "Actions", 94, 78), .25f, .75f), "取消", Dismiss);
            var waiting = modal;
            bool Active() => this && isActiveAndEnabled && waiting && modal == waiting;
            ImagePicker(path =>
            {
                try
                {
                    if (Active()) Run(() => ImportPicture(p, scene, path));
                }
                finally
                {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                    // 手机桥接层返回缓存中的临时 PNG。桌面选择器返回原图，绝不删除。
                    if (!string.IsNullOrEmpty(path) && System.IO.Path.GetDirectoryName(path) == Application.temporaryCachePath
                        && System.IO.Path.GetFileName(path).StartsWith("portrait_pick_", StringComparison.Ordinal))
                    {
                        try { System.IO.File.Delete(path); }
                        catch (Exception e) { Debug.LogWarning("清理相册临时文件失败 " + e.Message); }
                    }
#endif
                }
            }, () => { if (Active()) Run(Dismiss); },
                error => { if (Active()) Dialog(error, null, "知道了"); });
        }

        void ImportPicture(JObject p, bool scene, string path)
        {
            var source = PortraitImageProcessor.LoadSourceTextureFromFile(path, out var error);
            if (!source) throw new InvalidOperationException(error);
            CropPicture(p, scene, source, true);
        }

        void CropPicture(JObject p, bool scene, Texture source, bool ownsSource)
        {
            var area = ModalArea();
            if (ownsSource) pickedSource = (Texture2D)source;
            Paint(area, Ink);
            int width = scene ? 1280 : 1024;
            int height = scene ? 720 : 768;
            var crop = PortraitCropParams.DefaultHalfBody();
            var top = Band(area, "Toolbar", 0, 82);
            Button(Cell(top, 0, .19f), "取消", Dismiss);
            Label(Cell(top, .2f, .78f), scene ? "场景背景　16 ∶ 9" : "事件插图　4 ∶ 3", 26, Gold, TextAnchor.MiddleCenter);
            var image = PictureView(Fill(area, "Viewport", 12, 92, 12, 152), source, (float)width / height, true);
            var bottom = Fill(area, "Adjustments");
            bottom.anchorMax = Vector2.right;
            bottom.offsetMax = new Vector2(0, 146);
            var status = Label(Cell(Band(bottom, "Status", 0, 60), 0, 1), "", 22, Muted, TextAnchor.MiddleCenter);
            var bar = Band(bottom, "Controls", 60, 84);
            void Refresh()
            {
                var uv = PortraitImageProcessor.ComputeCropUVRect(source.width, source.height, width, height, ref crop);
                image.uvRect = PortraitImageProcessor.ToPreviewUVRect(uv, crop.flipX);
                status.text = $"拖动调整位置　双指缩放　{crop.zoom:0.00} 倍";
            }
            void Zoom(float amount) { crop.zoom += amount; Refresh(); }
            var input = image.gameObject.AddComponent<UIPortraitEditor.PortraitViewportInput>();
            input.onZoomDelta = Zoom;
            input.onDragDelta = delta =>
            {
                var uv = PortraitImageProcessor.ComputeCropUVRect(source.width, source.height, width, height, ref crop);
                PortraitImageProcessor.ApplyPanDelta(ref crop, delta, image.rectTransform.rect.size, uv);
                Refresh();
            };
            Button(Cell(bar, 0, .25f), "缩小", () => Zoom(-.25f));
            Button(Cell(bar, .25f, .5f), "放大", () => Zoom(.25f));
            Button(Cell(bar, .5f, .75f), "镜像", () => { crop.flipX = !crop.flipX; Refresh(); });
            Button(Cell(bar, .75f, 1), "重置", () => { crop = PortraitCropParams.DefaultHalfBody(); Refresh(); });
            Button(Cell(top, .79f, 1), "应用", () =>
            {
                document.AttachPicture(p, ExportPicture(source, image.uvRect, width, height));
                if (scene) p.Remove("Close");
                dirty = true;
                Dismiss();
            }, Jade, Ink);
            Refresh();
        }

        // 按所见的 UV 直接采样一次，兼容游戏缓存中已禁用 CPU 读取的纹理。
        static byte[] ExportPicture(Texture source, Rect uv, int width, int height)
        {
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D result = null;
            try
            {
                Graphics.Blit(source, target, uv.size, uv.position);
                RenderTexture.active = target;
                result = new Texture2D(width, height, TextureFormat.RGBA32, false);
                result.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                return PortraitImageProcessor.EncodePng(result);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                EventArtwork.Release(result);
            }
        }
    }
}
