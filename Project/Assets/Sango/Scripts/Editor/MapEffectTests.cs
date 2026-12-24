using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;
using IO=System.IO;
using Obj=UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class MapEffectTests
    {
        MapRender map;
        string configPath,assets,root;
        MapEffectConfig config;
        Camera view;
        EffectLibrary bank;
        RenderTexture target;
        long layersOffset;

        [OneTimeSetUp]
        public void ReadTerrain()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            var content=IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath,"../../Build/Content"));
            assets=IO.Path.Combine(content,"Assets");
            var file=IO.Path.Combine(content,"Map","DefaultMap.bin");
            configPath=IO.Path.ChangeExtension(file,".effects.json");
            using var r=new IO.BinaryReader(IO.File.OpenRead(file));
            int version=r.ReadInt32();
            Assert.AreEqual(10,version);
            map=new MapRender { FileName=file,WorkContent=r.ReadString(),mapWidth=r.ReadInt32(),mapHeight=r.ReadInt32() };
            map.mapData=new MapData(map);
            map.mapData.Init();
            map.mapGrid=new MapGrid(map) { gridSize=r.ReadInt32() };
            r.BaseStream.Position+=7*map.mapWidth*map.mapHeight/16;
            r.ReadString();
            map.mapData.OnLoad(version,r);
            layersOffset=r.BaseStream.Position;
        }

        [SetUp]
        public void SetUp()
        {
            root=IO.Path.Combine(Application.temporaryCachePath,"Ambient_"+Guid.NewGuid().ToString("N"));
            bank=new EffectLibrary(assets,root);
            config=MapEffectConfig.Read(configPath,map.mapData,map.mapGrid.gridSize);
            view=new GameObject("Map FX camera",typeof(Camera)).GetComponent<Camera>();
            view.enabled=false;
            view.clearFlags=CameraClearFlags.SolidColor;
            view.backgroundColor=new Color(.09f,.21f,.26f,1);
            view.cullingMask=1<<LayerMask.NameToLayer("TransparentFX");
            view.targetTexture=target=new RenderTexture(960,540,24);
            view.fieldOfView=30;
            view.farClipPlane=1700;
        }

        [TearDown]
        public void Clean()
        {
            if (view) {view.targetTexture=null;Obj.DestroyImmediate(view.gameObject);}
            if (target) Obj.DestroyImmediate(target);
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root,true);
        }

        [Test]
        public void ScaledExternalPairKeepsMetadataAndIgnoresUnrelatedInstalledNames()
        {
            IO.Directory.CreateDirectory(root);
            string file = IO.Path.Combine(root, "DefaultMap.bin");
            var external = new MapRender { FileName = file, mapWidth = map.mapWidth, mapHeight = map.mapHeight,
                mapData = map.mapData, mapGrid = map.mapGrid };
            string json = IO.Path.ChangeExtension(file, ".effects.json");
            string output = IO.Path.Combine(root, "scaled.effects.json");
            Assert.AreEqual(json, MapEffectConfig.Locate(file));
            Assert.IsFalse(MapEffectConfig.WriteScaled(external, 2, output));
            IO.File.Copy(configPath, json);
            string source = IO.File.ReadAllText(json);
            Assert.IsTrue(MapEffectConfig.WriteScaled(external, 2, output));
            var before = Newtonsoft.Json.Linq.JObject.Parse(source);
            var after = Newtonsoft.Json.Linq.JObject.Parse(IO.File.ReadAllText(output));
            foreach (string name in new[] { "sourceSha256", "source", "facilities", "gridSize", "seed", "density" })
                Assert.IsTrue(Newtonsoft.Json.Linq.JToken.DeepEquals(before[name], after[name]), name);
            Assert.AreEqual(source, IO.File.ReadAllText(json));
            IO.File.Delete(output);
            IO.File.WriteAllText(json, "{\"version\":1,\"enabled\":false}");
            Assert.IsTrue(MapEffectConfig.WriteScaled(external, 2, output));
            CollectionAssert.AreEqual(IO.File.ReadAllBytes(json), IO.File.ReadAllBytes(output));
            IO.File.Delete(output);
            before["width"] = 123;
            IO.File.WriteAllText(json, before.ToString());
            Assert.Throws<IO.InvalidDataException>(() => MapEffectConfig.WriteScaled(external, 2, output));
            Assert.IsFalse(IO.File.Exists(output));
        }

        void Look(Vector3 p,float distance=180)
        {
            view.transform.position=p+new Vector3(0,.82f,-.57f)*distance;
            view.transform.LookAt(p);
        }

        [Test]
        public void AllOriginalPointsAndHeadingsMatchLinkAndTheDefaultTerrain()
        {
            using var pack=new San11Archive(IO.Path.Combine(assets,"san11pkres.bin"));
            var seff=pack.Read(4792,"SEFF0001");
            using var fx=MapEffects.Load(map);
            Assert.NotNull(fx);
            Assert.AreEqual(126,seff.Int(8));
            Assert.AreEqual(126,config.sites.Length);
            Assert.AreEqual(34,config.facilities.Length);
            int waves=0,springs=0;
            for (int i=0;i<config.sites.Length;i++)
            {
                var s=config.sites[i];
                int a=12+18*i;
                Assert.AreEqual(seff.U16(a),s.id);
                Assert.AreEqual(seff.Float(a+2),s.x);
                Assert.AreEqual(seff.Float(a+6),s.y);
                Assert.AreEqual(seff.Float(a+10),s.z);
                Assert.AreEqual(seff.Float(a+14),s.yaw);
                var p=fx.Anchor(i);
                Assert.AreEqual(s.z,p.x);
                Assert.AreEqual(s.x,p.z);
                Assert.AreEqual(1,s.Forward.magnitude,.0001f);
                int x=Mathf.RoundToInt(p.z/5),z=Mathf.RoundToInt(p.x/5);
                if (s.id==8 || s.id==9)
                {
                    waves++;
                    Assert.Greater(map.mapData.GetWaterHeight(x,z),map.mapData.GetHeight(x,z));
                    Assert.AreEqual(map.mapData.GetWaterHeight(x,z)+.24f,p.y,.001f);
                }
                else if (s.id==23) springs++;
            }
            Assert.AreEqual(110,waves);
            Assert.AreEqual(11,springs);
            foreach (var f in config.facilities)
            {
                Assert.IsNotEmpty(bank.Sources(f.normal));
                Assert.IsNotEmpty(bank.Sources(f.construction));
                Assert.AreEqual(f.normal,config.FacilityEffect(f.type,true,500,2000));
                Assert.AreEqual(-1,config.FacilityEffect(f.type,true,499,2000));
                Assert.AreEqual(f.construction,config.FacilityEffect(f.type,false,150,500));
                Assert.AreEqual(-1,config.FacilityEffect(f.type,false,149,500));
            }
        }

        [Test]
        public void MapMismatchBadDataAndUnknownTypesAreRejected()
        {
            Assert.Throws<IO.InvalidDataException>(()=>MapEffectConfig.Read(configPath,map.mapData,22));
            config.sites[0].yaw=float.NaN;
            Assert.Throws<IO.InvalidDataException>(()=>config.Validate(map.mapData,20));
            config.sites[0].yaw=0;
            config.sites[0].id=197;
            Assert.Throws<IO.InvalidDataException>(()=>config.Validate(map.mapData,20));
            Assert.AreEqual(-1,config.FacilityEffect(65,true,10,10));
            Assert.AreEqual(-1,config.CityEffect(0));
            Assert.AreEqual(5,config.CityEffect(7));
            Assert.AreEqual(6,config.CityEffect(6));
            Assert.AreEqual(7,config.CityEffect(4));
        }

        [Test]
        public void MapModelsLoadUpdateAndReleaseTheMapSidecar()
        {
            var world=new Sango.Tools.Rect(0,0,map.mapData.world_width,map.mapData.world_height);
            var models=new MapModels(map)
            {
                staticObjectsQuadTree=new Sango.Tools.QuadTree2D<IMapManageObject>(world,8),
                modelInstanceDatas=Array.Empty<MapModels.ModelInstanceData>()
            };
            var p=config.sites.First(s=>s.id==8).Position;
            Look(p);
            map.mapCamera=new MapCamera(map) { camera=view,look_position=p };
            try
            {
                using var r=new IO.BinaryReader(new IO.MemoryStream(new byte[4]));
                models.OnLoad(10,r);
                Assert.NotNull(models.effects);
                models.Update(world);
                Assert.Greater(models.effects.Quads,0);
                Assert.Greater(models.effects.Submissions,0);
            }
            finally
            {
                models.ClearAllModels();
                map.mapCamera=null;
            }
            Assert.IsNull(models.effects);
        }

        [Test]
        public void WorkshopConstructionAndExistingAnimationAreMutuallyExclusive()
        {
            config.weather=false;
            config.sites=Array.Empty<MapEffectConfig.Site>();
            var point=new Vector3(1990,12,1760);
            Look(point);
            var market=new Building { BuildingType=new BuildingType {Id=32,durabilityLimit=500},durability=149 };
            using var fx=new MapEffects(config,map.mapData,bank);
            int Count(bool animated)
            {
                fx.Begin(view,false,false,true,3);
                fx.Building(market,point,animated);
                fx.Draw(point);
                return fx.Quads;
            }
            Assert.Zero(Count(true));
            market.durability=150;
            Assert.Greater(Count(true),0);
            market.isComplate=true;
            Assert.Zero(Count(false));
            market.durability=250;
            Assert.Greater(Count(false),0);
            Assert.Zero(Count(true));
            market.isUpgrading=true;
            Assert.Greater(Count(true),0);
            var row=config.facilities.First(f=>f.type==32);
            row.enabled=false;
            config.Validate(map.mapData,20);
            Assert.Zero(Count(false));
            config.facilities=new[]{row,row};
            Assert.Throws<IO.InvalidDataException>(()=>config.Validate(map.mapData,20));
        }

        [Test]
        public void ViewBudgetTopViewAndSavedEditorReplacement()
        {
            config.weather=false;
            config.mobileLimit=2;
            config.farLimit=1;
            var s=config.sites.First(x=>x.id==8);
            config.sites=Enumerable.Repeat(s,12).ToArray();
            using var fx=new MapEffects(config,map.mapData,bank);
            var focus=fx.Anchor(0);
            Look(focus);
            Assert.IsFalse(fx.Begin(view,true,false,true,1));
            Assert.IsTrue(fx.Begin(view,false,false,true,1));
            fx.Draw(focus);
            Assert.AreEqual(2,fx.Drawn);
            Assert.AreEqual(1,fx.Submissions);
            Assert.IsTrue(fx.Begin(view,false,true,true,1));
            fx.Draw(focus);
            Assert.AreEqual(1,fx.Drawn);
            fx.Begin(view,false,false,false,1);
            fx.Draw(focus);
            Assert.AreEqual(12,fx.Drawn);
            Assert.AreEqual(1,fx.Submissions);
            var doc=bank.Original(2000,bank.Sources(2000));
            doc.key=8;
            doc.layers[0].hidden=true;
            doc.applied=true;
            bank.Save(doc,0,null);
            fx.Begin(view,false,false,false,2);
            fx.Draw(focus);
            Assert.AreEqual(0,fx.Quads);
            doc.applied=false;
            bank.Save(doc,0,null);
            fx.Begin(view,false,false,false,3);
            fx.Draw(focus);
            Assert.Greater(fx.Quads,0);
            config.density=0;
            Assert.IsFalse(fx.Begin(view,false,false,false,4));
        }

        [Test]
        public void PlacedUserDesignIsIndependentOfGameOverridesAndMissingWorksAreSkipped()
        {
            config.weather = false;
            config.falls = false;
            config.sites = new[] { config.sites[0].Copy() };
            config.sites[0].id = 2000;
            config.Validate(map.mapData, map.mapGrid.gridSize);
            using var fx = new MapEffects(config, map.mapData, bank);
            var focus = fx.Anchor(0);
            Look(focus);
            Assert.IsTrue(fx.Begin(view, false, false, true, 1));
            fx.Draw(focus);
            Assert.Zero(fx.Drawn);
            var doc = bank.Original(2000, bank.Sources(2000));
            doc.applied = false;
            bank.Save(doc, 0, null);
            Assert.IsTrue(fx.Begin(view, false, false, true, 2));
            fx.Draw(focus);
            Assert.AreEqual(1, fx.Drawn);
            using var cache = new EffectOverrides(bank);
            Assert.IsNull(cache.Get(2000));
            Assert.NotNull(cache.Get(2000, true));
            Assert.IsNull(cache.Get(2000));
            Assert.IsFalse(MapEffectConfig.Supports(2000));
            config.sites[0].id = 2100;
            Assert.Throws<IO.InvalidDataException>(() => config.Validate(map.mapData, map.mapGrid.gridSize));
        }

        [Test]
        public void WeatherUsesIndependentClockAndReachesBothBranches()
        {
            config.sites=Array.Empty<MapEffectConfig.Site>();
            var focus=new Vector3(2310,10,2710);
            Look(focus,290);
            using var fx=new MapEffects(config,map.mapData,bank);
            var ids=new HashSet<int>();
            var state=UnityEngine.Random.state;
            for(int i=0;i<32;i++)
            {
                fx.Begin(view,false,false,false,7*i);
                fx.Draw(focus);
                ids.Add(fx.WeatherId);
                fx.Begin(view,false,false,false,7*i+1);
                fx.Draw(focus);
                Assert.Greater(fx.Quads,0);
            }
            CollectionAssert.AreEquivalent(new[]{4,21},ids);
            Assert.AreEqual(state,UnityEngine.Random.state);
        }

        [Test]
        public void BirdsAndCloudsEnterTheDefaultCameraView()
        {
            config.sites=Array.Empty<MapEffectConfig.Site>();
            var focus=new Vector3(2310,10,2710);
            var rotation=Quaternion.Euler(45,MapCamera.NorthYaw,0);
            view.transform.SetPositionAndRotation(focus-rotation*Vector3.forward*300,rotation);
            using var fx=new MapEffects(config,map.mapData,bank);
            var seen=new HashSet<int>();
            var before=Capture(null);
            for (int i=0;i<20 && seen.Count<2;i++)
            {
                fx.Begin(view,false,false,true,7*i);
                fx.Draw(focus);
                if (seen.Contains(fx.WeatherId)) continue;
                fx.Begin(view,false,false,true,7*i+1.25f);
                fx.Draw(focus);
                var after=Capture("Weather-"+fx.WeatherId);
                int changed=0;
                for (int j=0;j<after.Length;j++)
                    if (Math.Abs(after[j].r-before[j].r)>3) changed++;
                if (changed>30) seen.Add(fx.WeatherId);
            }
            CollectionAssert.AreEquivalent(new[]{4,21},seen);
            fx.Begin(view,false,false,true,7*20);
            fx.Draw(focus);
            view.transform.position+=new Vector3(1500,0,0);
            fx.Begin(view,false,false,true,7*20+1);
            fx.Draw(focus);
            Assert.Zero(fx.Submissions);
        }

        [Test]
        public void CityActivityReactsToStateAndDistance()
        {
            config.sites=Array.Empty<MapEffectConfig.Site>();
            config.weather=false;
            var point=new Vector3(2150,20,1840);
            Look(point);
            using var fx=new MapEffects(config,map.mapData,bank);
            var town=new City { BuildingTypeId=1 };
            var port=new Port { BuildingTypeId=3,BelongCity=town };
            int Count(BuildingBase b,bool far=false)
            {
                fx.Begin(view,false,far,true,3);
                fx.Building(b,point,false);
                fx.Draw(point);
                return fx.Quads;
            }
            Assert.AreEqual(8,Count(town));
            Assert.AreEqual(3,Count(port));
            Assert.AreEqual(0,Count(port,true));
            town.disasterBits=1;
            Assert.Greater(Count(port,true),0);
            Assert.Greater(Count(town,true),0);
        }

        Color32[] Capture(string file)
        {
            var previous=RenderTexture.active;
            var pixels=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            try
            {
                view.Render();
                RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                pixels.Apply();
                if (file!=null) IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath,"../Logs/"+file+".png"),pixels.EncodeToPNG());
                return pixels.GetPixels32();
            }
            finally { RenderTexture.active=previous; Obj.DestroyImmediate(pixels); }
        }

        [TestCase(8)]
        [TestCase(17)]
        [TestCase(23)]
        public void DefaultMapSurfaceAndEffectsRenderTogether(int id)
        {
            config.weather=false;
            config.sites=new[]{config.sites.First(s=>s.id==id)};
            Assert.IsNull(MapCellTerrainAsset.Current);
            if (!SystemInfo.supportsInstancing || !MapCellTerrainAsset.IsSupported()) Assert.Ignore("Terrain instancing unavailable");
            using var r=new IO.BinaryReader(IO.File.OpenRead(map.FileName));
            r.BaseStream.Position=layersOffset;
            map.mapLayer=new MapLayer(map);
            var materials=new HashSet<Material>(map.mapLayer.layerDatas.Select(l=>l.material));
            try
            {
                map.mapLayer.OnLoad(10,r);
                using var asset=MapCellTerrainAsset.Build(map);
                Assert.NotNull(asset);
                using var batch=new TerrainCellBatchRenderer();
                var cells=new IMapCell[16*16];
                map.mapTerrain=new MapTerrain(map) { terrainCells=cells };
                for (int x=0;x<16;x++)
                for (int y=0;y<16;y++) cells[x*16+y]=new MapCellBatch(map,x*64,y*64,64,64);
                batch.Setup(map,asset);
                batch.SetEnabled(true);
                using var fx=new MapEffects(config,map.mapData,bank);
                int index=Array.FindIndex(config.sites,s=>s.id==id);
                var p=fx.Anchor(index);
                if (id==17) p+=new Vector3(11,-25,0);
                view.cullingMask|=1;
                view.transform.position=p+new Vector3(125,142,-110);
                view.transform.LookAt(p);
                batch.Render(view,220,0);
                var before=Capture("Ground-"+id);
                batch.Render(view,220,0);
                fx.Begin(view,false,false,false,1.5f);
                fx.Draw(p);
                var after=Capture("Terrain-"+id);
                Assert.Greater(before.Distinct().Take(101).Count(),100,"No terrain visible");
                Assert.Greater(after.Count(pixel=>!pixel.Equals(before[0])),before.Length/3);
                int changed=0;
                for(int i=0;i<before.Length;i++)
                    if (Mathf.Abs(before[i].r-after[i].r)+Mathf.Abs(before[i].g-after[i].g)+Mathf.Abs(before[i].b-after[i].b)>8) changed++;
                Assert.Greater(changed,80);
                Assert.Less(changed,after.Length/3);
            }
            finally
            {
                foreach (var l in map.mapLayer.layerDatas) if (l!=null) materials.Add(l.material);
                foreach (var mat in materials) if (mat) Obj.DestroyImmediate(mat);
                map.mapLayer=null;
                map.mapTerrain=null;
            }
        }

        [TestCase(8)]
        [TestCase(9)]
        [TestCase(16)]
        [TestCase(17)]
        [TestCase(18)]
        [TestCase(19)]
        [TestCase(20)]
        [TestCase(23)]
        public void VisibleGeometryFromEverySiteKind(int id)
        {
            config.sites=new[]{config.sites.First(x=>x.id==id)};
            config.weather=false;
            using var fx=new MapEffects(config,map.mapData,bank);
            var focus=fx.Anchor(0);
            if (id is 16 or 17 or 19 or 20) focus+=new Vector3(12,-14,0);
            Look(focus,145);
            var before=Capture(null);
            fx.Begin(view,false,false,false,1.23f);
            fx.Draw(focus);
            Assert.Greater(fx.Quads,0);
            var after=Capture("MapFx-"+id);
            int changed=0;
            for (int j=0;j<before.Length;j++)
                if (Mathf.Abs(before[j].r-after[j].r)+Mathf.Abs(before[j].g-after[j].g)+Mathf.Abs(before[j].b-after[j].b)>8) changed++;
            Assert.Greater(changed,80);
        }
    }
}
