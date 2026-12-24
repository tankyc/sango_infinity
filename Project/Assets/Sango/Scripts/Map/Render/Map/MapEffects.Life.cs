using Sango.Core;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Sango.Render
{
    internal sealed partial class MapEffects
    {
        float nextWeather,weatherStart;
        int cycle,weatherId;
        Vector3 weatherOrigin,wind;
        internal int WeatherId => weatherId;

        // 4D2D90 uses 2500 + rand(4000) ms, one ground event (4) for
        // two cloud events (21). Use a local sequence to keep game RNG intact.
        void Weather(Vector3 focus)
        {
            if (time>=nextWeather)
            {
                int key=unchecked(config.seed+cycle++*71);
                weatherStart=time;
                nextWeather=time+.001f*(config.intervalMinMs+
                    (config.intervalSpanMs==0 ? 0 : (int)(Hash(key)%(uint)config.intervalSpanMs)));
                weatherId=Hash(key+1)%3==0 ? config.birdId : config.cloudId;
                if (Sample(key+2)>=config.density) weatherId=0;
                wind=Vector3.ProjectOnPlane(right,Vector3.up).normalized;
                var horizontal=Vector3.Cross(wind,Vector3.up);
                weatherOrigin=focus+wind*((Sample(key+3)-.7f)*90)+horizontal*((Sample(key+4)-.5f)*115);
                if (weatherId==config.birdId)
                    weatherOrigin.y=Max(Ground(weatherOrigin),Water(weatherOrigin));
                else
                {
                    weatherOrigin.y=config.cloudMinY+Sample(key+5)*config.cloudRange;
                    // A cloud directly over the ground target is often above
                    // the screen at 30° FOV. Choose a point on the same height
                    // plane once at spawn, so it stays in the world when panning.
                    var ray=camera.ViewportPointToRay(new Vector3(.29f+.28f*Sample(key+3),.63f+.2f*Sample(key+4),0));
                    if (ray.direction.y<-.01f)
                    {
                        float d=(weatherOrigin.y-ray.origin.y)/ray.direction.y;
                        if (d>80 && d<config.drawDistance) weatherOrigin=ray.GetPoint(d);
                    }
                }
            }
            if (weatherId==0 || (weatherOrigin-eye).sqrMagnitude>=config.drawDistance*config.drawDistance ||
                !GeometryUtility.TestPlanesAABB(planes,new Bounds(weatherOrigin,Vector3.one*240)) ||
                !FogIntel.IsWorldPosVisible(weatherOrigin)) return;
            float t=(time-weatherStart)/Max(.001f,nextWeather-weatherStart);
            float fade=Fade(t);
            if (fade<=0) return;
            float phase=Sample(cycle+config.seed);
            if (Custom(weatherId,weatherOrigin,wind,phase,1)) { ++Drawn; return; }
            if (weatherId==config.birdId) Birds(weatherOrigin,phase,t,fade,5);
            else
            {
                var layers=sprites.Layers(weatherId);
                if (layers==null || layers.Count==0) return;
                var p=weatherOrigin+wind*(t*42);
                for (int i=0;i<Min(3,layers.Count);i++)
                {
                    var l=layers[i];
                    Color color=l.Color;
                    color.a*=.42f*fade;
                    var center=p+wind*((i-1)*39f)+up*(i*4f);
                    sprites.Sprite(l.Image,center,right*Abs(l.Width),up*Abs(l.Height),
                        l.Frames[(cycle+i)%l.Frames.Length],color);
                }
            }
            ++Drawn;
        }

        void Birds(Vector3 origin,float phase,float t,float fade,int count)
        {
            var layers=sprites.Layers(config.birdId);
            if (layers==null || layers.Count==0) return;
            var l=layers[0];
            bool port=count==3;
            float angle=(t+phase)*PI*2;
            var flight=port ? new Vector3(Cos(angle)*24,0,Sin(angle)*13) : wind*(t*90-38);
            bool mirror=port && Vector3.Dot(right,new Vector3(-Sin(angle),0,Cos(angle)))<0;
            for (int j=0;j<count;j++)
            {
                float beat=phase*3+j*.24f+time*2.5f;
                var uv=l.Frames[(int)(Repeat(beat,1)*l.Frames.Length)];
                if (mirror) (uv.x,uv.z)=(uv.z,uv.x);
                float size=port ? 3.8f : 4.7f;
                var p=origin+flight+right*((j-count*.5f)*5.2f)+
                    Vector3.up*((port ? 11 : 18)+Sin(time*1.7f+j)*1.6f+Abs(j-count*.5f)*1.6f);
                sprites.Sprite(l.Image,p,right*size,up*size,uv,new Color(1,1,1,fade));
            }
        }

        void Smoke(Vector3 point,float phase,float fade,bool town)
        {
            int columns=town ? 2 : 1;
            for (int i=0;i<columns;i++)
            for (int j=0;j<4;j++)
            {
                float t=Repeat(time*.215f+j*.25f+phase+i*.39f,1);
                float size=(3.5f+7*t)*(town ? 1 : .62f);
                float drift=t*t*7+Sin(time*1.2f+phase*8+t*5)*t;
                var p=point+new Vector3((i==0 ? -7 : 6)*(town ? 1 : .3f)+drift,
                    (town ? 10 : 5)+t*(town ? 14 : 9),(i-.5f)*10+t*2);
                sprites.Sprite(11,p,right*size,up*size,Tile(j,2,2),
                    new Color(.95f,.91f,.82f,fade*.42f*Fade(t)));
            }
        }

        void Facility(Candidate c,float phase)
        {
            var layers=sprites.Layers(c.id);
            if (layers==null) return;
            bool state=c.id is >=5 and <=7, construction=c.id is >=138 and <=140;
            var side=Vector3.Cross(Vector3.up,c.forward);
            for (int i=0;i<layers.Count;i++)
            {
                var l=layers[i];
                var color=(Color)l.Color;
                float t=Repeat(time*(.36f+Sample(i+c.seed)*.12f)+phase+i*.375f,1);
                Vector3 p=c.point;
                float size=1;
                if (state)
                {
                    float a=(i*.38197f+phase)*PI*2;
                    p+=new Vector3(Cos(a)*12,9+t*12,Sin(a)*12);
                    color.a*=.7f*Fade(t);
                }
                else if (construction)
                {
                    p+=side*(Sample(i+c.seed)*15-7.5f)+c.forward*5+Vector3.up*(1+t*6);
                    color.a*=.61f*Fade(t);
                    size=.48f+.4f*t;
                }
                else if (l.Image==21)
                {
                    // Workers, horses and music use the original animated UV strips.
                    p+=c.forward*(6.4f+(i&1)*1.4f)+side*(Sin((phase+i*.26f+time*.08f)*PI*2)*5.5f)+
                       Vector3.up*(Abs(l.Height)*.5f+.24f);
                }
                else
                {
                    p+=Vector3.up*(4+t*3)+side*((i%3-1)*2);
                    color.a*=Fade(t)*.65f;
                }
                color.a*=c.fade;
                float age=Repeat(time+phase*4,12);
                var uv=l.Mode is 1 or 2 ? l.Frame(age,t,i) : l.Frames[i%l.Frames.Length];
                sprites.Sprite(l.Image,p,right*(Abs(l.Width)*size),up*(Abs(l.Height)*size),
                    uv,color,l.Blend==1);
            }
        }
    }
}
