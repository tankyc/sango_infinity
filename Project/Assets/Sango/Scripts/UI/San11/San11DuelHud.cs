using System.Collections.Generic;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Core.Duel
{
    public sealed partial class San11DuelView
    {
        RectTransform overlay;
        Image fade, ribbon;
        Text caption;
        Font font;
        string defaultHint;
        readonly List<GameObject> hintBars = new();
        GameObject loading;
        float lineTime, lineDeadline, fadeTime;
        readonly Queue<(int side, string text)> lines = new();
        readonly int[] chosen = {-1, -1};
        readonly List<(int side, int rank, int member, Button button, GameObject highlight)> plates = new();
        bool arranging;

        protected override void ApplyHead(Transform slot, Person person, int headIconType = 0)
        {
            if (stage == null || GetHeadTexture != null || person == null)
            {
                base.ApplyHead(slot, person, headIconType);
                return;
            }
            if (headIconType != 0) return; // hidden 2D card
            var head = FindComponent<RawImage>(FindDeep(slot, "head"));
            if (!head) return;
            string file = GameRenderHelper.HeadIconPath + "/" + person.headIconID;
            head.texture = Loader.ObjectLoader.LoadObject<Texture>(file + "_2", "Face") ??
                Loader.ObjectLoader.LoadObject<Texture>(file + "_1", "Face") ??
                GameRenderHelper.LoadHeadIcon(person.headIconID);
            head.color = Color.white;
        }

        static T Node<T>(Transform parent, string name) where T : Graphic
        {
            var graphic = new GameObject(name, typeof(RectTransform), typeof(T)).GetComponent<T>();
            var rect = graphic.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;
            graphic.raycastTarget = false;
            return graphic;
        }

        Text Label(Image background, int size)
        {
            var label = Node<Text>(background.transform, "Label");
            label.rectTransform.sizeDelta = new Vector2(-10, -4);
            label.font = font;
            label.fontSize = size;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 14;
            label.resizeTextMaxSize = size;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = new Color(1,.95f,.78f);
            return label;
        }

        void ShowLoading()
        {
            if (!loading)
            {
                // Own a local instance so another system's loading window stays intact.
                var prefab = Loader.ObjectLoader.LoadObject<GameObject>("Assets/UI/Prefab/window_loading.prefab");
                if (prefab)
                {
                    loading = Instantiate(prefab, transform, false);
                    var label = loading.GetComponentInChildren<Text>(true);
                    if (label) label.text = "单挑加载中…";
                    loading.SetActive(true);
                }
                else
                {
                    var cover = Node<Image>(transform, "Loading");
                    cover.color = Color.black;
                    cover.raycastTarget = true;
                    loading = cover.gameObject;
                }
                loading.name = "San11 duel loading";
            }
            loading.transform.SetAsLastSibling();
        }

        void HideLoading()
        {
            if (!loading) return;
            loading.SetActive(false);
            San11Renderer.Free(loading);
            loading = null;
        }

        void BuildOverlay()
        {
            overlay = new GameObject("San11 duel HUD", typeof(RectTransform)).GetComponent<RectTransform>();
            overlay.SetParent(transform, false);
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.sizeDelta = Vector2.zero;
            if (skipHint) defaultHint = skipHint.text;
            foreach (string path in new[] {"down/bg_2", "down/bg_3"})
            {
                var bar = transform.Find(path);
                if (bar && bar.gameObject.activeSelf) hintBars.Add(bar.gameObject);
            }
            font = cardLeft.root.Find("face/detail")?.GetComponent<Text>()?.font;
            if (!font) font = GetComponentInChildren<Text>(true)?.font;
            fade = Node<Image>(overlay, "Transition");
            fade.enabled = false;
            ribbon = Node<Image>(overlay, "Speech");
            ribbon.color = new Color(.065f,.045f,.022f,.88f);
            ribbon.rectTransform.anchorMin = new Vector2(.19f,.20f);
            ribbon.rectTransform.anchorMax = new Vector2(.81f,.20f);
            ribbon.rectTransform.sizeDelta = new Vector2(0,52);
            caption = Label(ribbon,24);
            ribbon.gameObject.SetActive(false);
        }

        void FadeIn()
        {
            fadeTime = .19f;
            fade.color = Color.black;
            fade.enabled = true;
        }

        protected override int PlayOpeningLines()
        {
            if (stage == null) return base.PlayOpeningLines();
            m_IntroPlaying = true;
            for (int side = 0; side < 2; side++)
                EnqueueLine(side, m_Duel.GetCurrentPerson(side), openingLines ? OpeningLine(side) : "");
            return m_LineCount;
        }

        public override void PlayLine(Person person, string text)
        {
            if (stage == null) { base.PlayLine(person, text); return; }
            if (person != null && !string.IsNullOrEmpty(text)) EnqueueLine(-1, person, text);
        }

        void EnqueueLine(int side, Person person, string text)
        {
            string message = string.IsNullOrEmpty(text) ? "" : person?.Name + "　" + text;
            lines.Enqueue((side, message));
            m_LineCount++;
            if (message.Length > 0) AppendLog(message);
            lineDeadline = Time.unscaledTime + m_LineCount * 2 + (loading ? LoadTimeout : 0);
        }

        void AdvanceLines(float dt)
        {
            if (m_LineCount == 0) return;
            if (lineTime > 0)
            {
                lineTime -= dt;
                if (lineTime > 0) return;
                ribbon.gameObject.SetActive(false);
                if (--m_LineCount == 0)
                {
                    CheckIntroFinished();
                    CheckResultFinished();
                    return;
                }
            }
            var line = lines.Dequeue();
            lineTime = line.side >= 0 ? 1.6f : 1.15f;
            if (line.side >= 0) stage.Challenge(line.side, lineTime);
            caption.text = line.text;
            ribbon.gameObject.SetActive(line.text.Length > 0);
        }

        public override bool DuelIsMessageBoxVisible(Duel duel)
        {
            if (stage == null) return base.DuelIsMessageBoxVisible(duel);
            if (m_LineCount > 0 && Time.unscaledTime >= lineDeadline)
            {
                lines.Clear();
                lineTime = m_LineCount = 0;
                ribbon.gameObject.SetActive(false);
                CheckIntroFinished();
                CheckResultFinished();
            }
            return m_LineCount > 0;
        }

        public override bool DuelIsAnimating(Duel duel) =>
            base.DuelIsAnimating(duel) || (stage != null && DuelIsMessageBoxVisible(duel));

        protected override void TickResultStamp(float dt)
        {
            base.TickResultStamp(dt);
            if (stage == null || m_StampShown?.node == null) return;
            // Leave the winner's face and the bottom subtitle unobscured at 4:3 as well.
            var node = m_StampShown.node;
            float side = m_Duel.WinnerTeam == 0 ? 1 : -1;
            node.anchoredPosition += new Vector2(side * overlay.rect.width * .29f, -145);
            node.localScale *= .42f;
        }

        protected override void RefreshSide(DuelCommandSide side)
        {
            base.RefreshSide(side);
            if (stage == null || side == null) return;
            if (side.switchButtons != null)
                foreach (var button in side.switchButtons)
                    if (button) button.gameObject.SetActive(false);
            if (arranging && side.root) side.root.SetActive(false);
            if (m_ReplaceSelecting && side.btnSpecial) side.btnSpecial.interactable = false;
        }

        protected override void RefreshCommandPanel()
        {
            if (stage != null && m_Duel != null)
            {
                bool select = m_ReplaceSelecting && m_Paused && !m_ResultPending;
                if (select && !arranging) BeginSelection();
                else if (!select && arranging) EndSelection();
            }
            busy = SwitchBusy;
            base.RefreshCommandPanel();
            if (stage != null && m_PlayPushed && !m_ResultReady && btnPlay) btnPlay.interactable = false;
            if (stage == null) return;
            foreach (var bar in hintBars) bar.SetActive(arranging);
            if (skipHint)
            {
                skipHint.gameObject.SetActive(arranging);
                skipHint.text = arranging ? "点选武将名字板，按「决定」出战" : defaultHint;
            }
            if (arranging)
            {
                // During selection these same officers are identified above the horses.
                foreach (var slots in new[] {leftCharaSlots, rightCharaSlots})
                    for (int i = 1; i < slots.Length; i++)
                        if (slots[i]) slots[i].gameObject.SetActive(false);
            }
        }

        // Preserve the reserve prefab's child transforms, text styles and health bar.
        // The outer image is only a touch target, including the space between labels.
        Image RiderPlate(int side, int rank, int member, Person person)
        {
            var slots = side == 0 ? leftCharaSlots : rightCharaSlots;
            var template = slots[Mathf.Max(1, rank)];
            if (!template) template = slots[1] ? slots[1] : slots[2];
            var plate = Node<Image>(overlay, $"Rider {side}-{rank}");
            // Measure against the fixed touch target before the first camera projection.
            plate.rectTransform.anchorMin = plate.rectTransform.anchorMax = new Vector2(.5f,.5f);
            plate.color = Color.clear;
            if (!template)
            {
                // Custom windows may omit the reserve slots altogether.
                plate.rectTransform.sizeDelta = new Vector2(180,64);
                var fallback = Label(plate,18);
                fallback.text = person.Name + "  武力 " + GetDisplayStrength(side,member,person);
                return plate;
            }

            plate.rectTransform.sizeDelta = template.rect.size;
            var panel = Instantiate(template, plate.transform, false);
            panel.anchorMin = panel.anchorMax = panel.pivot;
            panel.anchoredPosition = Vector2.zero;
            panel.gameObject.SetActive(true);
            foreach (var graphic in panel.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;

            bool injured = m_Duel.TeamGetInjuryLevel(m_Duel.GetTeam(side), member) > (int)InjuryLevel.Healthy;
            void BindText(string field, string value)
            {
                var label = FindText(panel, field);
                if (!label) return;
                label.text = value;
                if (injured) label.color = InjuredTint;
                else if (m_TextDefaultColors.TryGetValue(FindText(template, field), out var original))
                    label.color = original;
            }
            BindText("name",person.Name);
            BindText("Strength","武力 " + GetDisplayStrength(side,member,person));
            ApplyHead(panel,person);
            SetBar(panel,"hp",m_Duel.GetHp(side,member),Duel.MaxHP);
            var hpText = panel.Find("hp/txt");
            if (hpText) hpText.gameObject.SetActive(false);

            return plate;
        }

        // The head frame's sprite has transparent margins. Draw the selection
        // outside the cloned panel so it also works with custom portraits.
        GameObject SelectionFrame(RectTransform plate)
        {
            Color gold = new Color(1,.82f,.32f);
            var marker = Node<Image>(plate, "Selected");
            marker.color = new Color(1,.68f,.1f,.09f);
            var border = marker.rectTransform;
            border.sizeDelta = new Vector2(4,4);
            // The hit target has extra padding on the outside and below the bar.
            // Fit the visible content of either mirrored reserve panel.
            var panel = plate.GetChild(0);
            var head = panel.Find("headbg");
            var hp = panel.Find("hp");
            if (head && hp)
            {
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(plate,head);
                bounds.Encapsulate(RectTransformUtility.CalculateRelativeRectTransformBounds(plate,hp));
                border.anchorMin = border.anchorMax = plate.pivot;
                border.anchoredPosition = (Vector2)bounds.center + Vector2.up;
                border.sizeDelta = (Vector2)bounds.size + new Vector2(12,12);
            }
            void Edge(Vector2 from, Vector2 to, Vector2 size)
            {
                var edge = Node<Image>(border, "Border");
                edge.color = gold;
                edge.rectTransform.anchorMin = from;
                edge.rectTransform.anchorMax = to;
                edge.rectTransform.sizeDelta = size;
            }
            Edge(Vector2.zero, Vector2.right, new Vector2(2,2));
            Edge(Vector2.up, Vector2.one, new Vector2(2,2));
            Edge(Vector2.zero, Vector2.up, new Vector2(2,0));
            Edge(Vector2.right, Vector2.one, new Vector2(2,0));
            var pointer = Node<Image>(border, "Pointer");
            pointer.color = gold;
            pointer.rectTransform.anchorMin = pointer.rectTransform.anchorMax = new Vector2(.5f,0);
            pointer.rectTransform.sizeDelta = new Vector2(13,13);
            pointer.rectTransform.localRotation = Quaternion.Euler(0,0,45);
            marker.gameObject.SetActive(false);
            return marker.gameObject;
        }

        void BeginSelection()
        {
            arranging = true;
            int[][] order = {new int[3], new int[3]};
            int[] counts = {FillOrderedChara(0,order[0]), FillOrderedChara(1,order[1])};
            stage.Arrange(Mathf.Max(counts[0],counts[1]));
            for (int team = 0; team < 2; team++)
            {
                chosen[team] = -1;
                for (int rank = 0; rank < counts[team]; rank++)
                {
                    int side = team, member = order[side][rank];
                    Person person = m_Duel.GetPerson(side, member);
                    if (rank > 0) stage.AddReserve(side, rank, person);
                    Image plate = RiderPlate(side, rank, member, person);
                    var button = plate.gameObject.AddComponent<Button>();
                    Sango.UI.UIControlSound.Bind(button);
                    button.targetGraphic = plate;
                    button.transition = Selectable.Transition.None;
                    button.interactable = m_Duel.IsManual(side) && (rank == 0 || CanSwitchTo(side,rank-1));
                    plate.raycastTarget = button.interactable;
                    button.onClick.AddListener(() =>
                    {
                        if (!arranging || !button.interactable || !button.gameObject.activeSelf) return;
                        chosen[side] = member == m_Duel.GetCurrentChara(side) ? -1 : member;
                        PositionPlates();
                    });
                    var highlight = button.interactable ? SelectionFrame(plate.rectTransform) : null;
                    plates.Add((side,rank,member,button,highlight));
                    plate.gameObject.SetActive(false);
                }
            }
        }

        void PositionPlates()
        {
            foreach (var plate in plates)
            {
                var button = plate.button;
                bool visible = stage.ProjectRank(plate.side, plate.rank, out var point);
                if (button.gameObject.activeSelf != visible) button.gameObject.SetActive(visible);
                if (!visible) continue;
                var rect = button.image.rectTransform;
                float inset = (rect.rect.width * .5f + 6) / Mathf.Max(1,overlay.rect.width);
                point.x = Mathf.Clamp(point.x,inset,1-inset);
                point.y = Mathf.Clamp(point.y,.15f,.80f);
                rect.anchorMin = rect.anchorMax = point;
                rect.anchoredPosition = Vector2.zero;
                bool selected = chosen[plate.side] < 0 ? plate.rank == 0 : chosen[plate.side] == plate.member;
                if (plate.highlight && plate.highlight.activeSelf != selected) plate.highlight.SetActive(selected);
            }
        }

        void EndSelection()
        {
            arranging = false;
            stage.Depart();
            foreach (var plate in plates)
            {
                plate.button.gameObject.SetActive(false);
                San11Renderer.Free(plate.button.gameObject);
            }
            plates.Clear();
        }

        public override void OnSwitchClick(DuelCommandSide side, int index)
        {
            if (stage == null) base.OnSwitchClick(side, index);
        }

        public override int DuelGetSwitchingChara(Duel duel, int team)
        {
            if (stage == null) return base.DuelGetSwitchingChara(duel, team);
            if (arranging || (uint)team >= 2) return -1;
            int id = chosen[team];
            chosen[team] = -1;
            return id >= 0 && duel.IsManual(team) && duel.IsJoined(team,id) && duel.GetHp(team,id) > 0 ? id : -1;
        }

        public override void DuelSwitch(Duel duel, int team, int oldChara)
        {
            if (stage == null) { base.DuelSwitch(duel,team,oldChara); return; }
            if (m_StanceChoice[team] >= 0)
                duel.SetStance(team,duel.GetCurrentChara(team),m_StanceChoice[team]);
            AppendLog(duel.GetCurrentPerson(team).Name + " 交替上场。");
            RefreshAll();
        }
    }
}
