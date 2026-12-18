using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    public interface IRender
    {
        bool IsVisible();
        bool IsEffectVisible();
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
}
