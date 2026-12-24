using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Sample = Sango.Render.San11TroopEffect.Sample;

namespace Sango.Core.San11
{
    // The offline KSEF sampler stores local particles, never screenshots.
    // The live camera, stage transforms and the mounted archive's WFTX still
    // determine each quad. A changed or missing entry uses the runtime decoder.
    internal sealed class San11DuelEffects : System.IDisposable
    {
        readonly Dictionary<int,(TextAsset asset,int[] starts)> clips = new();
        readonly Dictionary<(int image,int blend),Batch> batches = new();
        readonly MaterialPropertyBlock block = new();

        public San11DuelEffects(San11Effects bank)
        {
            foreach (var pair in bank.Entries)
            {
                int id = pair.Key;
                var asset = Resources.Load<TextAsset>("San11Duel/Duel" + id);
                if (!asset) continue;
                var header = asset.GetData<uint>();
                if (header.Length < 38 || header.Length % 19 != 0 || header[0] != 0x32465853 ||
                    header[1] != id || header[2] != pair.Value.length || header[3] != header.Length/19-1 ||
                    header[5] != 60 || header[6] != pair.Value.tag) continue;
                var data = asset.GetData<Sample>();
                int end = data[data.Length-1].tick;
                var starts = new int[end+2];
                int cursor = 1;
                for (int tick = 0; tick <= end; tick++)
                {
                    starts[tick] = cursor;
                    while (cursor < data.Length && data[cursor].tick == tick)
                    {
                        var s = data[cursor];
                        if (s.type > 3 || s.blend > 1 || !bank.Textures.ContainsKey(s.image)) break;
                        cursor++;
                    }
                }
                starts[end+1] = cursor;
                if (cursor == data.Length) clips.Add(id,(asset,starts));
            }
        }

        public bool Append(int id, float age, Vector3 origin, Quaternion rotation,
            Quaternion billboard, out bool finished)
        {
            finished = false;
            if (!clips.TryGetValue(id,out var clip)) return false;
            int tick = (int)(age*60);
            finished = tick >= clip.starts.Length-1;
            if (finished) return true;
            var data = clip.asset.GetData<Sample>();
            for (int i=clip.starts[tick]; i<clip.starts[tick+1]; i++)
            {
                var s = data[i];
                Vector3 x,y;
                if (s.type < 2)
                {
                    var face = s.type == 0 ? billboard :
                        billboard * Quaternion.AngleAxis(s.angle * Mathf.Rad2Deg,Vector3.forward);
                    x = face * Vector3.right;
                    y = face * Vector3.up;
                }
                else
                {
                    y = rotation * s.up;
                    x = s.type == 3 ? Vector3.Cross(y,billboard*Vector3.forward).normalized : Vector3.zero;
                    if (x == Vector3.zero) x = rotation * s.right;
                }
                var key = (s.image,(int)s.blend);
                if (!batches.TryGetValue(key,out var batch)) batches.Add(key,batch = new Batch());
                batch.Put(origin + rotation * s.position,x*(s.width*.5f),y*(s.height*.5f),s.uv,s.tint);
            }
            return true;
        }

        // Group simultaneous particles by WFTX image and blend mode so a large
        // impact doesn't submit one draw per spark or exhaust the mobile budget.
        sealed class Batch
        {
            readonly List<Vector3> positions = new();
            readonly List<Vector2> uv = new();
            readonly List<Color32> colors = new();
            readonly List<int> indices = new();
            public readonly Mesh Mesh = new Mesh { name = "KSEF particles" };
            public Batch() => Mesh.MarkDynamic();

            public void Put(Vector3 p, Vector3 x, Vector3 y, Vector4 frame, uint tint)
            {
                int v = positions.Count;
                positions.Add(p-x-y); positions.Add(p+x-y);
                positions.Add(p+x+y); positions.Add(p-x+y);
                uv.Add(new Vector2(frame.x,frame.w)); uv.Add(new Vector2(frame.z,frame.w));
                uv.Add(new Vector2(frame.z,frame.y)); uv.Add(new Vector2(frame.x,frame.y));
                var color = new Color32((byte)(tint>>16),(byte)(tint>>8),(byte)tint,(byte)(tint>>24));
                for (int i=0;i<4;i++) colors.Add(color);
                indices.Add(v); indices.Add(v+1); indices.Add(v+2);
                indices.Add(v); indices.Add(v+2); indices.Add(v+3);
            }

            public bool Upload()
            {
                if (positions.Count == 0) return false;
                Mesh.Clear();
                Mesh.SetVertices(positions);
                Mesh.SetUVs(0,uv);
                Mesh.SetColors(colors);
                Mesh.SetTriangles(indices,0,false);
                positions.Clear(); uv.Clear(); colors.Clear(); indices.Clear();
                return true;
            }
        }

        public void Flush(CommandBuffer cmd, Matrix4x4 vp, Material material, Dictionary<int,Texture2D> textures)
        {
            block.SetMatrix("_ModelToClip",vp);
            block.SetVector("_Frame",new Vector4(0,0,1,1));
            // The shared effect shader doubles alpha for the procedural layers.
            block.SetVector("_Tint",new Vector4(1,1,1,.5f));
            for (int blend=0; blend<=1; blend++)
                foreach (var pair in batches)
                {
                    if (pair.Key.blend != blend || !pair.Value.Upload()) continue;
                    block.SetTexture("_MainTex",textures[pair.Key.image]);
                    cmd.DrawMesh(pair.Value.Mesh,Matrix4x4.identity,material,0,2+blend,block);
                }
        }

        public void Dispose()
        {
            foreach (var batch in batches.Values) San11Renderer.Free(batch.Mesh);
        }
    }
}
