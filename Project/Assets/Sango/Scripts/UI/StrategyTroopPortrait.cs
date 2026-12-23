using System.Collections.Generic;
using Sango.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>同势力、同一小片屏幕内的可见部队共用一个头像。列表首项始终是代表。</summary>
    public sealed class StrategyTroopPortrait : MonoBehaviour
    {
        public Image trim, line, pin;
        public RawImage face;
        public Text fallback, number;
        public RectTransform badge;

        internal readonly struct Candidate : System.IComparable<Candidate>
        {
            public readonly Troop troop;
            public readonly Force force;
            public readonly Vector2 position;
            readonly int rank, command;

            public Candidate(Troop troop, Force force, Vector2 position)
            {
                this.troop = troop;
                this.force = force;
                this.position = position;
                var leader = troop.Leader;
                var office = leader?.Official;
                // 君主以爵位领兵。其余主将按官职品级从小到大排，0 号官职为无官职。
                rank = leader != null && leader == force?.mGovernor ? -1 :
                    office == null || office.Id == 0 ? int.MaxValue : office.level;
                command = leader?.Command ?? -1;
            }

            public int CompareTo(Candidate other)
            {
                int order = rank.CompareTo(other.rank);
                if (order == 0) order = other.command.CompareTo(command);
                if (order == 0) order = other.troop.troops.CompareTo(troop.troops);
                return order != 0 ? order : troop.Id.CompareTo(other.troop.Id);
            }
        }

        internal readonly List<Candidate> members = new List<Candidate>();
        internal Candidate Representative => members[0];
        internal Rect Bounds { get; private set; }
        int head = -1, count;

        internal void Hide()
        {
            members.Clear();
            face.texture = null;
            head = -1;
            gameObject.SetActive(false);
        }

        internal int IndexOf(SangoObject target)
        {
            if (target is Troop troop)
                for (int i = 0; i < members.Count; i++)
                    if (members[i].troop == troop) return i;
            return -1;
        }

        internal void Draw(Rect bounds, Color color, int index)
        {
            Bounds = bounds;
            var rect = (RectTransform)transform;
            rect.anchoredPosition = bounds.center;
            trim.color = color;
            var current = members[Mathf.Max(0, index)];
            var offset = current.position - bounds.center;
            pin.enabled = line.enabled = !bounds.Contains(current.position);
            if (line.enabled)
            {
                line.color = color;
                line.rectTransform.sizeDelta = new Vector2(offset.magnitude, 2);
                line.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg);
                pin.rectTransform.anchoredPosition = offset;
                pin.color = color;
            }

            int id = current.troop.Leader?.headIconID ?? -1;
            if (id != head)
            {
                head = id;
                face.texture = id >= 0 && Application.isPlaying ? GameRenderHelper.LoadHeadIcon(id) : null;
            }
            face.enabled = face.texture != null;
            fallback.enabled = !face.enabled;
            if (count != members.Count)
            {
                count = members.Count;
                badge.gameObject.SetActive(count > 1);
                if (count > 1)
                {
                    number.text = count.ToString();
                    badge.sizeDelta = new Vector2(count < 10 ? 20 : count < 100 ? 26 : 34, 18);
                }
            }
            if (!gameObject.activeSelf) gameObject.SetActive(true);
        }

        // 数字独立换队，避免连续切换时被识别为双击进入战场。
        internal bool Hit(Vector2 point, SangoObject selected, out Troop troop, out bool cycle)
        {
            troop = null;
            Vector2 local = point - Bounds.center;
            cycle = members.Count > 1 && badge.rect.Contains(local - badge.anchoredPosition);
            if (!cycle && !Bounds.Contains(point)) return false;
            int index = IndexOf(selected);
            if (cycle) index = (index + 1) % members.Count;
            var candidate = members[Mathf.Max(0, index)];
            if (candidate.troop.cell == null || !FogIntel.CanSeeTroop(candidate.troop) ||
                candidate.force != candidate.troop.BelongForce) return false;
            troop = candidate.troop;
            return true;
        }
    }
}
