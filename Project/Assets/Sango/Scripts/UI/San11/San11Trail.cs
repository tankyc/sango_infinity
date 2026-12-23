using UnityEngine;

namespace Sango.Core.San11
{
    // KSEF type 6. 45AB50 uses the weapon origin and the local Y axis.
    // 45ED20 keeps both edges at the authored sample interval even at 30 Hz.
    internal sealed class San11Trail
    {
        public readonly int Side;
        public readonly San11Effects.Layer Layer;
        public readonly Mesh Mesh;
        struct Sample
        {
            public Vector3 A, B;
            public float Age, Alpha;
        }

        readonly Sample[] history;
        readonly Vector3[] points;
        readonly Vector2[] uv;
        readonly Color32[] colors;
        Sample current;
        Vector3 speedA, speedB;
        int first, count;
        bool tracking;

        public San11Trail(int side, San11Effects.Layer layer)
        {
            Side = side;
            Layer = layer;
            history = new Sample[layer.Samples];
            points = new Vector3[(layer.Samples+1)*2];
            uv = new Vector2[points.Length];
            colors = new Color32[points.Length];
            int[] indices = new int[layer.Samples*6];
            for (int i=0; i<layer.Samples; i++)
            {
                int a=2*i, j=6*i;
                indices[j]=a; indices[j+1]=a+1; indices[j+2]=a+2;
                indices[j+3]=a+2; indices[j+4]=a+1; indices[j+5]=a+3;
            }
            Mesh = new Mesh { name="KSEF weapon trail" };
            Mesh.MarkDynamic();
            Mesh.vertices=points;
            Mesh.triangles=indices;
        }

        public void Track(Matrix4x4 joint, bool swing)
        {
            tracking=swing;
            if (!swing) return;
            if (current.Age>0) count=0;
            current.Age=0;
            current.A = joint.GetColumn(3);
            current.B = current.A + (Vector3)joint.GetColumn(1)*Layer.Height;
            current.Alpha = 1;
        }

        static Vector3 Curve(Vector3 start, Vector3 end, Vector3 velocity, float time, float g,
            bool linear, out Vector3 speed)
        {
            float r=1/time;
            Vector3 slope=(end-start)*r;
            speed=slope;
            if (linear) return start+slope*g;
            Vector3 m=velocity-slope;
            Vector3 cubic=m*(r*(r-r/(10*time+1)));
            Vector3 square=-r*m-cubic*time;
            speed=velocity+(2*square+3*cubic*time)*time;
            return start+g*(velocity+g*(square+cubic*g));
        }

        void Write(int i, Sample s, float u)
        {
            int j=2*i;
            points[j]=s.A;
            points[j+1]=s.B;
            uv[j]=new Vector2(u,1);
            uv[j+1]=new Vector2(u,0);
            colors[j]=colors[j+1]=new Color32(255,255,255,(byte)(255*Mathf.Clamp01(s.Alpha)));
        }

        public bool Update(float dt)
        {
            int n=history.Length;
            float length=(n-1)*Layer.Interval;
            float decay=1+dt*Layer.Fade;
            if (!tracking && count==0) return false;
            if (dt>=length) count=0;
            for (int i=0;i<count;i++)
            {
                ref Sample s=ref history[(first+i)%n];
                s.Age+=dt;
                s.Alpha/=decay;
            }
            if (tracking)
            {
                tracking=false;
                if (count==0)
                {
                    history[first]=current;
                    count=1;
                    return false;
                }
                Sample last=history[first];
                float time=last.Age;
                int steps=(int)(time/Layer.Interval);
                Vector3 a=speedA,b=speedB;
                bool linear=count==1;
                for (int i=1;i<=steps;i++)
                {
                    float g=i*Layer.Interval;
                    first=(first+n-1)%n;
                    history[first]=new Sample {
                        A=Curve(last.A,current.A,a,time,g,linear,out speedA),
                        B=Curve(last.B,current.B,b,time,g,linear,out speedB),
                        Age=time-g, Alpha=1/(1+(time-g)*Layer.Fade)
                    };
                    count=Mathf.Min(count+1,n);
                }
            }
            else
            {
                current.Alpha/=decay;
                current.Age+=dt;
                if (current.Age>=length || count==0) { count=0; current.Age=0; return false; }
            }
            Write(0,current,current.Age/length);
            Sample sample=current;
            for (int i=0;i<n;i++)
            {
                if (i<count) sample=history[(first+i)%n];
                Write(i+1,sample,Mathf.Min(1,sample.Age/length));
            }
            Mesh.vertices=points;
            Mesh.uv=uv;
            Mesh.colors32=colors;
            return true;
        }
    }
}
