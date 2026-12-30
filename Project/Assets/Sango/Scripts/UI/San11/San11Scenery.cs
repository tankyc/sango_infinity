using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Sango.Core.San11
{
    // Slots from 74EB00 / 750350. Repeated slots share geometry and textures.
    internal sealed class San11Scenery
    {
        public readonly List<(Skeleton pose, San11Part part, int id)> Layers =
            new List<(Skeleton, San11Part, int)>();
        public readonly San11Camera Camera;
        public readonly Motion[,] Platforms = new Motion[2,5];
        public readonly San11Effects Effects;
        public readonly int HoofEffect;
        // WKMD 1744 extends from -9780 to +9780. The grassland and forest
        // ground meshes extend from -10000 to +10000. Keep the sky domes fixed.
        public readonly float GroundSpan;
        public static bool Repeats(int id) => id == 1744 || id == 1746 || id == 1752 ||
            id == 1756 || id == 1758 || id == 1760 || id == 1762;

        public San11Scenery(string path, bool duel, CancellationToken stop, int field = 1)
        {
            using var source = new San11Archive(path);
            Camera = new San11Camera(source, duel);
            void Add(int id)
            {
                stop.ThrowIfCancellationRequested();
                var mesh = source.Read(id, "WKMD0010");
                var texture = source.Read(id - 1, "WFTX0010");
                int bones = mesh.Int(56);
                Data.Check(bones == 1 || bones == 10, "scene bones");
                var pose = new Skeleton(mesh, bones);
                pose.Sample(null, 0);
                int layers = texture.Int(12);
                Data.Check(layers > 0 && layers <= 10, "scene textures");
                for (int i = 0; i < layers; i++)
                {
                    stop.ThrowIfCancellationRequested();
                    var part = new San11Part(mesh, texture, bones, i);
                    // Shot 37 looks in from z=10530. Continue the tiled forest
                    // ground across the exposed vertical skirt for wide screens.
                    if (id==1760)
                        for (int v=0;v<part.Positions.Count;v++)
                        {
                            Vector3 p = part.Positions[v];
                            if (p.z!=2500 || p.y!=-2900) continue;
                            part.Positions[v] = new Vector3(p.x,-48,11500);
                            part.UV[v] -= Vector2.up*9;
                        }
                    if (part.Triangles.Count > 0) Layers.Add((pose, part, id));
                }
            }

            if (duel)
            {
                // 4FCE90: field 0 uses slots 50/52/51/53, the others 15/17/16/18.
                HoofEffect = field == 0 ? 217 : 192;
                GroundSpan = field == 0 ? 19560 : 20000;
                switch (field)
                {
                    case 0: Add(1748); Add(1742); Add(1744); Add(1746); break;
                    case 1: Add(1754); Add(1750); Add(1752); break;
                    case 2: Add(1764); Add(1758); Add(1756); Add(1760); Add(1762); break;
                    default: throw new System.ArgumentOutOfRangeException(nameof(field));
                }
            }
            else
            {
                Add(1738); Add(1740);
                Add(1724); Add(1726);
                Add(1732); Add(1728); Add(1730);
                Add(1734); Add(1736);
                for (int side = 0; side < 2; side++)
                    for (int level = 0; level < 5; level++)
                        Platforms[side,level] = new Motion(source.Read(1397 + 2 * level + side, "FCVD0022"), 10);
            }
            Effects = new San11Effects(source, duel, stop);
        }
    }
}
