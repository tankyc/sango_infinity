using Sango.Core;
using UnityEngine.UI;

namespace Sango.UI
{
    public class UICityDiplomacyPlayerCheckDialog : UGUIWindow
    {
        public Text windowTitle;
        public UITextField who;
        public UITextField target;
        public UITextField gold;
        public UITextField relationship;

        public System.Action sureAction;
        public System.Action cancelAction;
        DiplomacyActionType actionType;
        Person person;
        Force receiverForce;
        int resourceValue;
        /// <summary>目标栏自定义说明（如俘虏交换时列出具体武将名），为空则显示行动名</summary>
        string actionDesc;


        public override void OnOpen(params object[] objects)
        {
            actionType = (DiplomacyActionType)objects[0];
            windowTitle.text = GameSystem.GetSystem<DiplomacyManager>().GetActionName(actionType);
            person = objects[1] as Person;
            receiverForce = objects[2] as Force;
            resourceValue = (int)objects[3];
            sureAction = (System.Action)objects[4];
            if (objects.Length > 5)
                cancelAction = (System.Action)objects[5];
            actionDesc = objects.Length > 6 ? objects[6] as string : null;
            UpdateContent();
        }

        public void UpdateContent()
        {
            who.text = $"{person.BelongForce.Name}";
            target.text = string.IsNullOrEmpty(actionDesc)
                ? $"{GameSystem.GetSystem<DiplomacyManager>().GetActionName(actionType)}"
                : actionDesc;
            relationship.text = DiplomacyRules.FormatLike(person.BelongForce.GetLike(receiverForce));
            gold.text = $"{resourceValue}";
        }
        
        public void OnSure()
        {
            Close();
            sureAction?.Invoke();
        }
        
        public void OnCancel()
        {
            Close();
            cancelAction?.Invoke();
        }
    }
}