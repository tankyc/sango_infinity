using System.Collections.Generic;
using NUnit.Framework;
using Sango.Render;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public class TreeWindTests
    {
        [Test]
        public void TreeShaderCompilesAndExposesWindProperties()
        {
            Shader shader = Shader.Find("Sango/tree_urp");
            Assert.IsNotNull(shader, "Could not find shader Sango/tree_urp");
            Assert.IsFalse(ShaderUtil.ShaderHasError(shader), "Sango/tree_urp must compile without shader errors");

            var names = new HashSet<string>();
            int count = ShaderUtil.GetPropertyCount(shader);
            for (int i = 0; i < count; i++)
                names.Add(ShaderUtil.GetPropertyName(shader, i));

            Assert.IsTrue(names.Contains("_TreeWindAmp"), "Missing _TreeWindAmp property");
            Assert.IsTrue(names.Contains("_TreeWindSpeed"), "Missing _TreeWindSpeed property");
            Assert.IsTrue(names.Contains("_TreeWindHeight"), "Missing _TreeWindHeight property");
        }

        [Test]
        public void AllPlantSpeciesHaveDistinctValidWindConfigsAndScaleCorrectly()
        {
            Assert.AreEqual(10, MapModels.DefaultPlantWindConfigs.Length, "Expected 10 vegetation wind configs (modelId 5..14)");

            var amplitudes = new HashSet<float>();
            for (int modelId = 5; modelId <= 14; modelId++)
            {
                Assert.IsTrue(MapModels.TryGetDefaultPlantWind(modelId, out MapModels.PlantWindConfig cfg),
                    $"Missing wind config for modelId {modelId}");
                Assert.Greater(cfg.amplitude, 0f);
                Assert.Greater(cfg.speed, 0f);
                Assert.Greater(cfg.height, 0f);
                amplitudes.Add(cfg.amplitude);
            }

            Assert.Greater(amplitudes.Count, 5, "Different vegetation types should use varied wind amplitudes");

            Assert.IsTrue(MapModels.TryGetDefaultPlantWind(5, out var shrub));
            Assert.IsTrue(MapModels.TryGetDefaultPlantWind(7, out var pine));
            Assert.IsTrue(MapModels.TryGetDefaultPlantWind(9, out var fanLeaf));
            Assert.IsTrue(MapModels.TryGetDefaultPlantWind(11, out var bananaLeaf));
            Assert.Less(shrub.amplitude, pine.amplitude, "Shrub should sway less than pine");
            Assert.Less(pine.amplitude, fanLeaf.amplitude, "Pine should sway less than broad fan-leaf tree");
            Assert.Less(fanLeaf.amplitude, bananaLeaf.amplitude, "Fan-leaf tree should sway less than banana-leaf tree");

            float prevScale = MapModels.GlobalPlantWindScale;
            try
            {
                var mpb = new MaterialPropertyBlock();
                MapModels.GlobalPlantWindScale = 1.5f;
                MapModels.ApplyPlantWindToPropertyBlock(mpb, bananaLeaf);
                Assert.AreEqual(bananaLeaf.amplitude * 1.5f, mpb.GetFloat("_TreeWindAmp"), 1e-4f);
                Assert.AreEqual(bananaLeaf.speed, mpb.GetFloat("_TreeWindSpeed"), 1e-4f);
                Assert.AreEqual(bananaLeaf.height, mpb.GetFloat("_TreeWindHeight"), 1e-4f);
            }
            finally
            {
                MapModels.GlobalPlantWindScale = prevScale;
            }
        }
    }
}
