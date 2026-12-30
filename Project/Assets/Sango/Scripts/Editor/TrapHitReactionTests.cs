using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public sealed class TrapHitReactionTests
    {
        static San11TroopLibrary Bank => AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(
            "Assets/Mods/Content/" + San11TroopLibrary.Path);

        [Test]
        public void UnrenderedAndCancelledHitsAreInert()
        {
            var hit = new TrapHitReaction(new Troop());
            hit.Sample(0, null, 1);
            hit.Release();
            hit.Sample(.25f, null, 1);
            hit.Release();
        }

        [Test]
        public void HitCapturesLossesAndCannotTakeOverAnotherAnimation()
        {
            using var stage = new TroopStage(Bank, TroopExample.All[0], false, false);
            var unit = stage.attacker;
            var origin = unit.transform.position;
            TroopReaction Capture() => new TroopReaction(unit, null, origin, unit.transform.forward, 29);
            var first = Capture();
            Assert.False(TrapHitReaction.TryAttach(first), "cast still owns the actor");
            stage.playback.Finish();
            unit.SetStrength(.25f);
            Assert.True(TrapHitReaction.TryAttach(first));
            Assert.AreEqual(29, first.route);
            Assert.Less(first.after, first.before);
            Assert.AreEqual(unit.Count, first.after);
            first.elapsed = TroopReaction.Duration * .25f;
            Assert.AreEqual(5, first.Sample(1).motion);
            Assert.That(first.Sample(first.after).alpha, Is.InRange(.48f, .51f));
            var second = Capture();
            Assert.False(TrapHitReaction.TryAttach(second), "another hit still owns the actor");
            first.Release();
            Assert.False(TrapHitReaction.TryAttach(first), "a completed hit cannot restart");
            Assert.True(TrapHitReaction.TryAttach(second));
            first.Release();
            Assert.AreSame(second, unit.Reaction);
            second.Release();
            Assert.IsNull(unit.Reaction);
        }

        [Test]
        public void SchemeRendererDrawsTheSoldierImpactAtTheHitPoint()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires graphics device");
            if (string.IsNullOrEmpty(Path.ContentRootPath)) Path.Init();
            var sample = Bank.Effect(36);
            Assert.NotNull(sample);
            Assert.Greater(sample.starts.Last(), 1);
            Assert.LessOrEqual(sample.duration, TrapHitReaction.Duration);
            int peak = Enumerable.Range(0, sample.starts.Length - 1)
                .OrderByDescending(t => sample.starts[t + 1] - sample.starts[t]).First();
            using var fx = new SchemeEffects();
            Assert.Greater(fx.Duration(36), 0);
            var cam = new GameObject("Trap hit", typeof(Camera)).GetComponent<Camera>();
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(256, 256, 24);
            var image = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            try
            {
                cam.enabled = false;
                cam.cullingMask = 1 << 30;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.orthographic = true;
                cam.orthographicSize = 26;
                cam.targetTexture = target;
                cam.transform.position = new Vector3(0, 64, 76);
                cam.transform.LookAt(Vector3.up * 6);
                fx.Draw(36, (peak + .5f) / 60f, Vector3.zero, 1, cam, 30);
                fx.Flush(cam, 30);
                cam.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                Assert.Greater(image.GetPixels32().Count(p => p.r + p.g + p.b > 24), 12);
            }
            finally
            {
                RenderTexture.active = previous;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(cam.gameObject);
                UnityEngine.Object.DestroyImmediate(image);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
