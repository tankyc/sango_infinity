using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public sealed class MapFireSettingTests
    {
        [Test]
        public void DefaultAndSavedModeAreIncludedInSnapshots()
        {
            var settings = new GameSetting();
            Assert.IsTrue(settings.UseParticleFire);
            Assert.IsTrue(new GameSettingSnapshot().UseParticleFire);
            settings.LoadSettings();
            bool saved = PlayerPrefs.GetInt(nameof(GameSetting.UseParticleFire), 1) == 1;
            Assert.AreEqual(saved, settings.UseParticleFire);
            settings.UseParticleFire = !saved;
            Assert.AreEqual(!saved, settings.CreateSnapshot().UseParticleFire);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancelRestoresFirePreviewAfterRefreshingSettings(bool initial)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_game_setting.prefab");
            var window = UnityEngine.Object.Instantiate(prefab).GetComponent<UIGameSetting>();
            var settings = GameSetting.Instance;
            bool previous = settings.UseParticleFire;
            var handlers = GameEvent.OnGameSetting;
            try
            {
                settings.UseParticleFire = initial;
                GameEvent.OnGameSetting = settings.AddMapFireSetting;
                window.Open();
                var field = window.GetComponentsInChildren<UIDropdownField>(true)
                    .First(f => f.title && f.title.text == "地图火焰");
                Assert.IsTrue(field.dropdown.interactable);
                CollectionAssert.AreEqual(new[] { "粒子火焰", "原火焰模型" },
                    field.dropdown.options.Select(o => o.text));
                Assert.AreEqual(initial ? 0 : 1, field.dropdown.value);
                field.dropdown.value = initial ? 1 : 0;
                Assert.AreEqual(!initial, settings.UseParticleFire);
                window.RefreshSetting();
                window.OnCancel();
                Assert.AreEqual(initial, settings.UseParticleFire);
            }
            finally
            {
                GameEvent.OnGameSetting = handlers;
                settings.UseParticleFire = previous;
                UnityEngine.Object.DestroyImmediate(window.gameObject);
            }
        }
    }
}
