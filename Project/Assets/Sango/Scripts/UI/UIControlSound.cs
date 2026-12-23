using Sango.Core;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>
    /// 只处理 UGUI 派发的点击和提交。列表重绑 onClick、代码设置 isOn 都不会影响音效。
    /// </summary>
    [DisallowMultipleComponent]
    internal sealed class UIControlSound : MonoBehaviour, IPointerUpHandler, IPointerClickHandler, ISubmitHandler
    {
        // MediaData 的编号，允许模组覆盖。对应原版确认 0、取消 1、切换 14。
        const int Confirm = 3, Cancel = 4, Switch = 1;

        Selectable control;
        int releaseFrame = -1;
        int releasePointer;
        int releaseSound;

        internal static void BindWindow(GameObject root)
        {
            // 包含尚未激活的列表模板，Instantiate 出的行会继承组件。
            foreach (var item in root.GetComponentsInChildren<Selectable>(true))
                if (item is Button || item is Toggle)
                    Bind(item);
        }

        internal static void Bind(Selectable item)
        {
            if (!item.TryGetComponent<UIControlSound>(out _))
                item.gameObject.AddComponent<UIControlSound>();
        }

        void Awake() => control = GetComponent<Selectable>();

        internal static int Resolve(Selectable item)
        {
            if (!item || !item.enabled || !item.IsInteractable()) return 0;
            if (item.TryGetComponent<UISFXPlay>(out var configured))
                return configured.enabled ? configured.sfxId : 0;
            if (item is Toggle) return Switch;
            if (!(item is Button button)) return 0;

            // 共用预制体常将确认和取消都命名为 button_N，优先按实际回调分辨。
            var click = button.onClick;
            for (int i = 0; i < click.GetPersistentEventCount(); i++)
            {
                // 部分复用按钮仍保留旧方法名，目标对象已经被清空。
                if (!click.GetPersistentTarget(i) || click.GetPersistentListenerState(i) == UnityEventCallState.Off)
                    continue;
                switch (click.GetPersistentMethodName(i))
                {
                    case "OnCancel": case "OnCancelClick": case "OnReturn": case "OnCreateBack":
                    case "Close": case "ClickClose": case "OnCloseClick": case "CloseDonatePanel":
                    case "OnCloseRecomand":
                        return Cancel;
                    case "OnSwitchMessageShow": case "OnSwitchPortShow": case "OnSwitchMiniMapShow":
                    case "OnSwitchCityInfoShow": case "OnBtnGirdShow": case "OnToggleRecomand":
                    case "SwitchSelectShow": case "OnSpeedChange":
                        return Switch;
                    case "OnSure": case "OnNext": case "OnBtnNextTurn": case "OnConsole":
                        return Confirm;
                }
            }

            string name = item.name;
            if (name.EndsWith("(Clone)", System.StringComparison.Ordinal))
                name = name.Substring(0, name.Length - "(Clone)".Length);
            switch (name)
            {
                case "button_cancel": case "cancelButton": case "btnClose": case "closeButton":
                case "menu_retunBtn": case "return": case "back": case "Close": case "stopBtn":
                    return Cancel;
                case "areaBorderButton": case "overlayButton": case "strategyViewMode":
                case "BtnPlayPauseSwitch": case "switch_show": case "gridswitch_2":
                    return Switch;
                default:
                    return Confirm;
            }
        }

        // Button.onClick 可能立即关闭窗口、禁用按钮或回收列表行。抬起时先记录状态，
        // 只有 EventSystem 最终判定为点击才播放，拖出控件松开不会发声。
        public void OnPointerUp(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left) return;
            releaseFrame = Time.frameCount;
            releasePointer = data.pointerId;
            releaseSound = Resolve(control);
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (data.button != PointerEventData.InputButton.Left) return;
            int id = releaseFrame == Time.frameCount && releasePointer == data.pointerId
                ? releaseSound : Resolve(control);
            releaseFrame = -1;
            GameMedia.Instance.PlayControlSfx(id);
        }

        public void OnSubmit(BaseEventData data) => GameMedia.Instance.PlayControlSfx(Resolve(control));
    }
}
