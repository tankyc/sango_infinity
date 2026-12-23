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
        // 俘虏确认窗口使用本窗口的预制体变体，普通外交没有武将卡。
        public DiplomacyPersonCard returning, releasing;
        DiplomacyActionExchange exchange;


        public override void OnOpen(params object[] objects)
        {
            actionType = (DiplomacyActionType)objects[0];
            person = objects[1] as Person;
            receiverForce = objects[2] as Force;
            resourceValue = (int)objects[3];
            sureAction = (System.Action)objects[4];
            cancelAction = objects.Length > 5 ? (System.Action)objects[5] : null;
            exchange = objects.Length > 6 ? objects[6] as DiplomacyActionExchange : null;
            UpdateContent();
        }

        public void UpdateContent()
        {
            who.text = $"{person.BelongForce.Name}";
            relationship.text = DiplomacyRules.FormatLike(person.BelongForce.GetLike(receiverForce));
            if (exchange == null)
            {
                windowTitle.text = target.text = DiplomacyActionBase.GetActionName(actionType);
                gold.text = $"{resourceValue}";
                return;
            }

            // 对方交出的是我方收回的武将，对方索要的是我方交还的武将。
            Person receive = exchange.OfferCaptive;
            Person release = exchange.RequestCaptive;
            windowTitle.text = DiplomacyActionExchange.GetExchangeModeName(receive, release);
            returning.Show(receive, "对方未交还武将");
            releasing.Show(release, "无需交还武将");
            target.text = receive == null ? $"我方交还{release.Name}"
                : release == null ? $"我方收回{receive.Name}" : $"我方收回{receive.Name}，交还{release.Name}";
            gold.text = resourceValue > 0 ? $"+{resourceValue} 金" : "无";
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
