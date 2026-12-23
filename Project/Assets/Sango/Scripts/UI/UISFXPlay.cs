using Sango.Core;
using UnityEngine.UI;

namespace Sango.UI
{
    public class UISFXPlay : UGUIWindow
    {
        public int sfxId;
        private void Start()
        {
            if (TryGetComponent<Selectable>(out var item) && (item is Button || item is Toggle))
                UIControlSound.Bind(item);
            else
                GameMedia.Instance.PlaySfx(sfxId);
        }
    }
}
