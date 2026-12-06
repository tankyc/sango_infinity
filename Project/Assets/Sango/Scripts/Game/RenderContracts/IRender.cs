using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    /// <summary>
    /// 渲染器契约（逻辑侧只依赖本接口，不依赖具体渲染实现）。
    /// 具体实现位于 Sango.Render 程序集，Sango.Game 不得反向引用该程序集。
    /// </summary>
    public interface IRender
    {
        bool IsVisible();
        SangoObject Owener { get; set; }
        MapObject MapObject { get; set; }
        Vector3 GetPosition();
        void SetPosition(Vector3 pos);
        Vector3 GetForward();
        void SetForward(Vector3 forward);
        void Clear();
        Transform GetTransform();
        void CastArrow(Vector3 target);
        GameObject PlayEffect(string assets);
        GameObject PlayEffectAt(string assets, Vector3 worldPos, bool autoDestroy = true);
        void SetFlash(bool b);
        void UpdateRender();
        void ShowInfo(int damage, int damageType);
        void ShowInfo(int damage, int damageType, bool isCrit);
        void ShowSkill(SkillInstance skill, bool isFail, bool isCritical);
        void OnModelVisibleChange(MapObject obj);
    }

    /// <summary>
    /// 部队渲染器契约（在通用渲染契约之上追加部队专属表现接口）。
    /// </summary>
    public interface ITroopRender : IRender
    {
        void SetAniShow(int name, bool onlyRenderAni = false);
        void FaceTo(Vector3 dest);
        void SetSmokeShow(bool b);
        void UpdateModelByCell(Cell destCell);
        void UpdateInfo();
    }
}
