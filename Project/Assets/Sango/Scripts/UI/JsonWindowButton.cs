using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // 只允许声明式操作。字段随模板一起复制，监听器每个实例只安装一次。
    [RequireComponent(typeof(Button))]
    public sealed class JsonWindowButton : MonoBehaviour
    {
        public string target, luaAction;

        void Awake() => GetComponent<Button>().onClick.AddListener(Click);

        void Click()
        {
            if (!string.IsNullOrEmpty(luaAction))
                GetComponentInParent<ModLuaWindow>()?.InvokeAction(luaAction, name);
            else if (string.IsNullOrEmpty(target))
                GetComponentInParent<UGUIWindow>()?.Close();
            else
                Window.Instance.Open(target);
        }
    }
}
