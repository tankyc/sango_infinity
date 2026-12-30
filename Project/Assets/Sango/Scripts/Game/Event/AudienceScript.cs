using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Sango.Core.Event;
using UnityEngine;

namespace Sango.Core.San11
{
    // 671F20 case 137 / 661260. Registration order and stage marks are independent.
    internal sealed class AudienceScript : System.IDisposable
    {
        const string WindowName = "window_city_diplomacy_scene";
        internal readonly Person[] Cast = new Person[9];
        internal readonly AudienceCues Cues = new AudienceCues(9);
        readonly int[] marks = new int[9];
        readonly Vector3[] points = new Vector3[9];
        readonly float[] yaws = new float[9];
        readonly bool council;
        internal Vector3 Eye, Target;
        internal float Fov = 40;
        internal int Count { get; private set; }
        internal bool Dirty { get; private set; }
        internal bool Running { get; private set; } = true;
        bool castChanged = true, disposed;
        San11Audience view;
        UGUIWindow.OpenSession session;

        internal AudienceScript(bool meeting)
        {
            council = meeting;
            Eye = meeting ? San11Renderer.CouncilEye : San11Renderer.AudienceEye;
            Target = meeting ? San11Renderer.CouncilTarget : San11Renderer.AudienceTarget;
            Cues.Script = this;
        }

        static Vector3 ReadPoint(EventStage stage, string key, Vector3 fallback)
        {
            var values = stage.GetArray(key);
            if (values == null || values.Count != 3) return fallback;
            return new Vector3(values[0].Value<float>(), values[1].Value<float>(), values[2].Value<float>());
        }

        internal void Execute(int op, EventStage step, Person actor)
        {
            if (disposed) return;
            switch (op)
            {
                case 2:
                    Running = step.GetBool("Enabled", true);
                    if (view && session.IsOpen) view.Paused = !Running;
                    break;
                case 3:
                case 4:
                case 5:
                    var eye = op == 5 ? Eye : ReadPoint(step, "Eye", Eye);
                    var target = op == 4 ? Target : ReadPoint(step, "Target", Target);
                    float degrees = op == 3 ? step.Params?.Value<float?>("Fov") ?? Fov : Fov;
                    if (!(degrees > 0 && degrees < 180) || (target - eye).sqrMagnitude < .001f) return;
                    Eye = eye;
                    Target = target;
                    Fov = degrees;
                    Dirty = true;
                    break;
                case 6:
                case 7:
                    if (Count >= Cast.Length || actor == null) return;
                    int mark = op == 6 ? step.GetInt("Mark", -1) : -1;
                    Cast[Count] = actor;
                    marks[Count] = mark;
                    points[Count] = op == 7 ? ReadPoint(step, "Position", Vector3.zero) : new Vector3(0, 50, 0);
                    yaws[Count] = op == 7 ? step.Params?.Value<float?>("Yaw") ?? 0 : 0;
                    Count++;
                    castChanged = true;
                    break;
                case 8:
                case 9:
                    int index = op == 8 ? step.GetInt("Index", -1) : System.Array.IndexOf(Cast, actor);
                    if (index >= 0 && index < Count)
                        Cues.Queue(index, step.GetInt("Command"), Mathf.Max(0, step.GetInt("DelayMs")) * .001f);
                    break;
            }
        }

        internal void Apply(San11Renderer renderer)
        {
            renderer.SetAudienceCamera(Eye, Target, Fov);
            for (int i = 0; i < Count; i++)
                renderer.SetScriptPose(i, marks[i], points[i], yaws[i]);
            Dirty = false;
        }

        internal void Present()
        {
            if (disposed || !castChanged) return;
            castChanged = false;
            if (!view)
            {
                var window = Window.Instance.Open(WindowName)?.ugui_instance;
                if (!window) return;
                session = new UGUIWindow.OpenSession(window);
                view = window.GetComponent<San11Audience>() ?? window.gameObject.AddComponent<San11Audience>();
                view.ShowCast(Sango.Path.FindFileExact("Assets/san11pkres.bin"), Cast, Cues, council);
            }
            else if (session.IsOpen) view.AppendActors(this);
            else return;
            view.Paused = !Running;
        }

        internal void Bind(List<GameDialog.TalkData> lines)
        {
            for (int i = 0; i < lines.Count; ++i)
            {
                var line = lines[i];
                int index = System.Array.IndexOf(Cast, line.person);
                if (index < 0 || index >= Count) continue;
                line.onShown += head => Cues.Say(index, 0, head);
                lines[i] = line;
            }
        }

        public void Dispose()
        {
            disposed = true;
            Cues.Script = null;
            if (session.IsOpen) Window.Instance.Close(WindowName);
            session = default;
            view = null;
        }
    }

    internal sealed partial class San11Renderer
    {
        internal void SetScriptPose(int slot, int mark, Vector3 point, float yaw)
        {
            if ((uint)mark < audiencePositions.Length)
                SetAudiencePose(slot, audiencePositions[mark], audienceYaw[mark]);
            else SetAudiencePose(slot, point, yaw);
        }
    }
}
