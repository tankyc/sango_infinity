namespace Sango.Core
{
    /// <summary>
    /// 选择窗口的命令与回调。
    /// </summary>
    [GameSystem]
    public class PlayerChoice : GameSystem
    {
        public struct ChoiceData
        {
            public string lab;
            public System.Action call;
        }

        public ChoiceData[] choiceDatas;
        string windowName = "window_choice";
        int selectIndex = 0;
        public void Start(ChoiceData[] choices)
        {
            choiceDatas = choices;
            Push();
        }

        public override void OnEnter()
        {
            base.OnEnter();
            selectIndex = 0;
            Window.Instance.Open(windowName, this);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            // 关闭或选择回调可能同步开启下一组选项。在回调前摘下本次状态。
            var choices = choiceDatas;
            int index = selectIndex;
            choiceDatas = null;
            selectIndex = 0;
            Window.Instance.Close(windowName);
            if (choices != null && index >= 0 && index < choices.Length)
                choices[index].call?.Invoke();
        }

        public void OnPlayerChoose(int index)
        {
            if (choiceDatas == null || index < 0 || index >= choiceDatas.Length) return;
            selectIndex = index;
            // Back 同步调用 OnDestroy，由它唯一消费本次回调。
            Back();
        }

        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {
            // 不能直接关闭

        }
    }
}
