using UnityEngine;

namespace Sango.UI
{
    // The debug launcher is a scene object on a separate canvas, above the editor's Save controls.
    internal sealed class StudioConsoleGuard : MonoBehaviour
    {
        GameObject launcher;

        void OnEnable()
        {
            var console = FindObjectOfType<UIMobileConsole>();
            if (!console || console.mobileConsole && console.mobileConsole.Visible) return;
            launcher = console.gameObject;
            launcher.SetActive(false);
        }

        void OnDisable()
        {
            if (launcher) launcher.SetActive(true);
            launcher = null;
        }
    }
}
