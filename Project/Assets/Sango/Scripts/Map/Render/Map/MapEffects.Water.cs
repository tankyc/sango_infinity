using UnityEngine;
using static UnityEngine.Mathf;

namespace Sango.Render
{
    internal sealed partial class MapEffects
    {
        // Use the original frames and colors. The motion below is authored for
        // the Unity terrain and its water heights, not the KSEF curve interpreter.
        void Waves(Candidate c,float phase)
        {
            var layers=sprites.Layers(c.id);
            if (layers==null || layers.Count==0) return;
            Vector3 tangent=Vector3.Cross(c.forward,Vector3.up);
            int waves=c.id==9 ? 2 : 1;
            for (int j=0;j<waves;j++)
            {
                float t=Repeat(time*(.21f+phase*.055f)+phase+j*.5f,1);
                var crest=layers[j%layers.Count];
                var p=c.point+c.forward*((t-.46f)*17*c.scale)+tangent*((j-.5f*(waves-1))*9*c.scale);
                float width=Abs(crest.Width)*(.7f+.35f*t)*c.scale;
                float depth=Abs(crest.Height)*c.scale;
                Color tint=crest.Color;
                tint.a*=c.fade*Sin(PI*t);
                int frame=(c.seed&1)^j;
                sprites.Sprite(crest.Image,p,tangent*width,c.forward*depth,
                    crest.Frames[frame%crest.Frames.Length],tint);
                if (far || layers.Count<=waves) continue;
                var wake=layers[waves];
                Color shadow=wake.Color;
                shadow.a*=c.fade*Fade(t);
                sprites.Sprite(wake.Image,p-c.forward*4+Vector3.up*.04f,tangent*(width*.93f),
                    c.forward*(depth*.9f),wake.Frames[frame%wake.Frames.Length],shadow);
            }
        }

        void Rapids(Candidate c,float phase)
        {
            var layers=sprites.Layers(c.id);
            if (layers==null || layers.Count<2) return;
            Vector3 tangent=Vector3.Cross(c.forward,Vector3.up);
            int count=far ? 3 : 9;
            for (int j=0;j<count;j++)
            {
                var l=layers[j%layers.Count];
                float t=Repeat(phase+time*.54f+j*.376f,1);
                var p=c.point+c.scale*(c.forward*((t-.5f)*26)+tangent*((Sample(c.seed+j)-.5f)*26));
                float size=c.scale*(.5f+.4f*t);
                var uv=l.Frames[(int)(t*l.Frames.Length)];
                var color=(Color)l.Color;
                color.a*=.88f*Fade(t)*c.fade;
                bool spray=l.Image==16;
                if (spray) p.y+=Sin(t*PI)*2.8f;
                sprites.Sprite(l.Image,p,(spray ? right : tangent)*Abs(l.Width)*size,
                    (spray ? up : c.forward)*Abs(l.Height)*size,uv,color);
            }
        }

        void Cascade(Candidate c,float phase)
        {
            var layers=sprites.Layers(c.id);
            if (layers==null) return;
            int index=layers.FindIndex(l=>l.Image==23);
            if (index<0) return;
            var water=layers[index];
            // Walk downhill along the authored orientation. Sample the fall in
            // segments so water stays above the actual lip and meets the pool.
            Vector3 tangent=Vector3.Cross(c.forward,Vector3.up);
            float reach=(c.id==16 ? 48 : c.id==17 ? 32 : 26)*c.scale;
            float width=(c.id==16 ? 12 : 8)*c.scale;
            Vector3 point=c.point;
            point.y=Max(point.y,Ground(point)+1.4f);
            float top=point.y;
            var foot=c.point+c.forward*reach;
            float bottom=Max(Water(foot)+.32f,Ground(foot)+.7f);
            // All sections share their edges. Divide a continuous UV strip
            // along the fall instead of repeating a complete drop on every segment.
            const int segments=14;
            for (int k=1;k<=segments;k++)
            {
                float t=k/(float)segments;
                var next=c.point+c.forward*(reach*t);
                float pool=Water(next),ground=Ground(next);
                next.y=Max(Lerp(top,bottom,t*t),ground+1.1f);
                if (t>.8f && pool>=ground) next.y=Max(next.y,pool+.35f);
                Vector3 path=point-next;
                var middle=(next+point)*.5f;
                for (int j=-2;j<=2;j++)
                {
                    var uv=water.Frames[(j+2)%water.Frames.Length];
                    float offset=j*.162f+.028f*Sin(phase*6+j*2+time*1.8f);
                    float v=uv.y,length=uv.w-v;
                    uv.y=v+length*(k-1)/segments;
                    uv.w=v+length*t;
                    float light=.68f+.20f*Sin(time*7-t*14+j);
                    sprites.Sprite(water.Image,middle+tangent*(width*offset),tangent*width,
                        path,uv,new Color(.75f,.91f,1,light*c.fade));
                }
                point=next;
            }
            // Short highlights accelerate under gravity, with different phases
            // across the width of the fall.
            for (int j=0;j<(far ? 4 : 12);j++)
            {
                float t=Repeat(phase+time*.82f+j*.382f,1);
                var p=c.point+c.forward*(t*reach)+tangent*((Sample(c.seed+j)-.5f)*width*.76f);
                p.y=Max(Ground(p)+1.5f,Lerp(top,bottom,t*t))+.4f;
                var velocity=c.forward*reach+Vector3.down*((top-bottom)*2*t);
                sprites.Sprite(water.Image,p,tangent*width*.37f,velocity*.23f,water.Frames[j%water.Frames.Length],
                    new Color(.92f,.98f,1,Fade(t)*c.fade));
            }
            for (int j=0;j<(far ? 2 : 7);j++)
            {
                float t=Repeat(phase+j*.411f+time*.85f,1);
                var p=point+c.scale*(tangent*((Sample(c.seed+j)-.5f)*9)+
                    Vector3.up*(Sin(t*PI)*4)+c.forward*(t*5));
                float size=(4+9*t)*c.scale;
                sprites.Sprite(16,p,right*size,up*size,Tile((int)(t*16),4,4),
                    new Color(.87f,.96f,1,Fade(t)*c.fade));
            }
        }

        static Vector4 Tile(int frame,int columns,int rows)
        {
            float x=frame%columns,y=frame/columns;
            return new Vector4(x/columns,y/rows,(x+1)/columns,(y+1)/rows);
        }

        void Spring(Candidate c,float phase)
        {
            var layers=sprites.Layers(c.id);
            if (layers==null || layers.Count==0) return;
            // The existing poison-spring pass already covers all 231 cells
            // with bubbles. Add only the purple vapor at the 11 SEFF vents.
            var vapor=layers[0];
            for (int j=0;j<2;j++)
            {
                float t=Repeat(phase+time*.24f+j*.5f,1);
                var p=c.point+(Vector3.up*(2+6*t)+c.forward*(t*6))*c.scale;
                var color=(Color)vapor.Color;
                color.a*=c.fade*Fade(t);
                float size=(.7f+.58f*t)*c.scale;
                sprites.Sprite(vapor.Image,p,right*Abs(vapor.Width)*size,up*Abs(vapor.Height)*size,
                    vapor.Frames[(int)(t*vapor.Frames.Length)],color);
            }
        }
    }
}
