using UnityEngine;
using Step = Sango.Tools.MapEditorGesture.Action;

namespace Sango.Tools
{

    public class BrushBase
    {
        protected MapEditor editor;
        bool pressed, dragging, sampling;
        // 取样和绘制在按下时二选一。松开 Alt、超过拖动阈值都不能改变本次操作。
        protected bool SampleAtPress => pressed ? sampling : editor != null && editor.SampleHeld;
        Vector3 start, last;

        public BrushBase(MapEditor e)
        {
            editor = e;
        }

        public virtual void Modify(Vector3 center, MapEditor map)
        {

        }
        public virtual void OnSeasonChanged(int curSeason)
        {

        }
        public virtual void DrawGizmos(Vector3 center)
        {
        }
        public virtual void OnEnter()
        {

        }
        public virtual void SuckValue(Vector3 center, MapEditor editor)
        {
        }

        public virtual bool IsPointerOverUI() => editor.IsPointerOverUI();

        // MapEditor performs the terrain pick once and owns the pointer until release.
        public virtual void Update()
        {
            if (!editor.TryGetTerrainPoint(out var point)) return;
            DispatchPointer(editor.PointerAction, point, editor.Dragged, editor.SampleHeld);
        }

        internal void DispatchPointer(Step step, Vector3 point, bool dragged, bool sampleHeld)
        {
            if (step == Step.Interrupt)
            {
                FinishStroke();
                return;
            }
            if (step == Step.Begin)
            {
                if (pressed) FinishStroke();
                pressed = true;
                sampling = sampleHeld;
                start = last = point;
            }
            DrawGizmos(point);
            if (!pressed || step != Step.Stroke && step != Step.Release) return;
            if (sampling)
            {
                if (step == Step.Release)
                {
                    sampling = pressed = false;
                    editor?.EndSingleSample();
                    SuckValue(point, editor);
                }
                return;
            }
            if (!dragged)
            {
                if (step == Step.Release)
                {
                    Modify(point, editor);
                    pressed = false;
                }
                return;
            }
            if (!dragging)
            {
                dragging = true;
                OnDragStart(start);
            }
            if (point != last) OnDrag(point);
            last = point;
        }

        internal void FinishStroke()
        {
            // 手势中断只提交已经画出的内容，不在上一个有效位置补取样。
            if (sampling) editor?.EndSingleSample();
            pressed = sampling = false;
            if (!dragging) return;
            dragging = false;
            OnDragEnd(last);
        }

        public virtual void OnDragStart(Vector3 center)
        {

        }

        /// <summary>
        /// 拖拽过程
        /// </summary>
        /// <param name="center">中心点</param>
        public virtual void OnDrag(Vector3 center)
        {

        }

        /// <summary>
        /// 拖拽结束
        /// </summary>
        /// <param name="center">中心点</param>
        public virtual void OnDragEnd(Vector3 center)
        {

        }

        public virtual void OnBrushTypeChange() { }
        public virtual void OnBrushSizeChange() { }
        public virtual void OnBrushOpacityChange() { }
        public virtual void Clear()
        {

        }
        internal StudioForm form => editor.form;
        internal virtual void BindPanel()
        {

        }

    }
}
