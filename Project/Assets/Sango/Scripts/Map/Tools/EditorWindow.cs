using System.Collections.Generic;
using UnityEngine;

namespace Sango.Tools
{
    public class EditorWindow : MonoBehaviour
    {
        // 顶部菜单高度常量
        protected const float MENU_BAR_HEIGHT = 30f;
        
        public delegate void WindowFunction(int winId, EditorWindow window);

        public bool visible;
        public UnityEngine.Rect windowRect;
        public UnityEngine.Rect saved_windowRect;
        public WindowFunction windowFunc;
        public WindowFunction windowMinFunc;
        public string windowName;
        public int windowId;
        public bool canClose = true;
        public bool dragable = true;
        public bool minmaxable = true;
        public GUISkin skin;
        bool isMax = true;

        static UnityEngine.Rect CloseRect = new UnityEngine.Rect(8, 4, 18, 14);
        static UnityEngine.Rect MinRect = new UnityEngine.Rect(24, 4, 18, 14);
        static GUIStyle CloseStyle;
        static GUIStyle MinStyle;
        static GUIStyle MaxStyle;

        internal static void InitGUIStyle()
        {
            if (CloseStyle == null)
            {
                CloseStyle = new GUIStyle(GUI.skin.button);
                CloseStyle.fontSize = 12;
                MinStyle = new GUIStyle(CloseStyle);
                MaxStyle = new GUIStyle(CloseStyle);
            }
        }
        Color lastColor;
        internal void OnDraw(int winId)
        {
            float beginX = windowRect.width - 4;
            if (canClose)
            {
                lastColor = GUI.color;
                GUI.color = Color.red;
                beginX -= 20;
                CloseRect = MapEditor.TouchMode ? new UnityEngine.Rect(windowRect.width - 46, 2, 44, 36) : new UnityEngine.Rect(beginX, 4, 18, 14);
                if (GUI.Button(CloseRect, "x", CloseStyle))
                {
                    visible = false;
                }
                GUI.color = lastColor;
            }

            if (minmaxable && !MapEditor.TouchMode)
            {
                if (isMax)
                {
                    beginX -= 20;
                    MinRect.x = beginX;
                    if (GUI.Button(MinRect, "-", MinStyle))
                    {
                        isMax = false;
                        saved_windowRect = windowRect;
                        Vector2 xs = windowRect.size;
                        xs.y = 30;
                        windowRect.size = xs;
                        return;
                    }

                    if (windowFunc != null)
                        windowFunc(winId, this);
                }
                else
                {

                    beginX -= 20;
                    MinRect.x = beginX;
                    if (GUI.Button(MinRect, "□", MaxStyle))
                    {
                        isMax = true;
                        windowRect = saved_windowRect;
                    }

                    if (windowMinFunc != null)
                        windowMinFunc(winId, this);
                    else
                    {
                        GUILayout.BeginHorizontal();
                        GUILayout.Space(90);
                        GUILayout.EndHorizontal();
                    }
                }
            }
            else
            {
                if (windowFunc != null)
                    windowFunc(winId, this);
            }

            if (dragable)
                GUI.DragWindow();
        }

        static List<EditorWindow> window_list = new List<EditorWindow>();
        public void Awake()
        {
            window_list.Add(this);
        }

        public void OnDestroy()
        {
            window_list.Remove(this);
        }
        public void OnGUI()
        {
            if (visible) DrawAuxiliary(OnDraw);
        }

        // Shared safe-area transform for history, city and scenario inspectors.
        protected void DrawAuxiliary(GUI.WindowFunction content)
        {
            if (!visible || (MapEditor.Active && MapEditor.Active.windows.IsModalOpen)) return;
            var oldSkin = GUI.skin;
            var matrix = GUI.matrix;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -10;
                if (skin || MapEditor.WorkspaceSkin) GUI.skin = skin ? skin : MapEditor.WorkspaceSkin;
                InitGUIStyle();
                var safe = MapEditor.GuiBounds;
                float scale = Mathf.Min(1, Mathf.Min(safe.width / windowRect.width, safe.height / windowRect.height));
                float factor = scale * MapEditor.GuiScale;
                GUI.matrix = Matrix4x4.Scale(new Vector3(factor, factor, 1));
                float x = Mathf.Clamp(windowRect.x, safe.x / scale, safe.xMax / scale - windowRect.width);
                float y = Mathf.Clamp(windowRect.y, safe.y / scale, safe.yMax / scale - windowRect.height);
                windowRect.position = new Vector2(x, y);
                windowRect = GUILayout.Window(windowId, windowRect, content, windowName);
                hitRect = new UnityEngine.Rect(windowRect.position * factor, windowRect.size * factor);
            }
            finally { GUI.skin = oldSkin; GUI.matrix = matrix; GUI.depth = depth; }
        }

        UnityEngine.Rect hitRect;
        protected bool ContainsGuiPoint(Vector2 point) => hitRect.width == 0 || hitRect.Contains(point);
        public static bool IsPointOverUI() => IsPointOverUI(Input.mousePosition);
        internal static bool IsPointOverUI(Vector2 point)
        {
            point.y = Screen.height - point.y;
            foreach (var win in window_list)
                if (win && win.visible && win.ContainsGuiPoint(point)) return true;
            return false;
        }

        public static EditorWindow AddWindow(int id, UnityEngine.Rect rect, WindowFunction func, string windowName)
        {
            return AddWindow(id, rect, func, null, windowName);
        }
        public static EditorWindow AddWindow(int id, UnityEngine.Rect rect, WindowFunction func, WindowFunction minfunc, string windowName)
        {
            EditorWindow win = new GameObject(windowName).AddComponent<EditorWindow>();
            win.visible = true;
            win.windowRect = rect;
            win.windowFunc = func;
            win.windowMinFunc = minfunc;
            win.windowName = windowName;
            win.windowId = id;
            win.isMax = true;
            return win;
        }

        public static EditorWindow AddWindow<T>(int id, UnityEngine.Rect rect, WindowFunction func, string windowName) where T : EditorWindow
        {
            return AddWindow<T>(id, rect, func, null, windowName);
        }
        public static EditorWindow AddWindow<T>(int id, UnityEngine.Rect rect, WindowFunction func, string windowName, GUISkin skin) where T : EditorWindow
        {
            return AddWindow<T>(id, rect, func, null, windowName, skin);
        }
        public static EditorWindow AddWindow<T>(int id, UnityEngine.Rect rect, WindowFunction func, WindowFunction minfunc, string windowName) where T : EditorWindow
        {
            return AddWindow<T>(id, rect, func, minfunc, windowName, null);
        }
        public static EditorWindow AddWindow<T>(int id, UnityEngine.Rect rect, WindowFunction func, WindowFunction minfunc, string windowName, GUISkin skin) where T : EditorWindow
        {
            EditorWindow win = new GameObject(windowName).AddComponent<T>();
            win.visible = true;
            win.windowRect = rect;
            win.windowFunc = func;
            win.windowMinFunc = minfunc;
            win.windowName = windowName;
            win.windowId = id;
            win.isMax = true;
            win.skin = skin;
            return win;
        }

        public static void RemoveWindow(EditorWindow w)
        {
            if (w != null)
                Destroy(w.gameObject);
        }
        
        /// <summary>
        /// 将窗口限制在屏幕范围内
        /// </summary>
        protected void ConstrainWindowToScreen()
        {
            // 获取屏幕尺寸
            float screenWidth = Screen.width;
            float screenHeight = Screen.height;
            
            // 限制窗口位置，确保不超出屏幕边界，且不与顶部菜单重叠
            float x = Mathf.Clamp(windowRect.x, 0, screenWidth - windowRect.width);
            float y = Mathf.Clamp(windowRect.y, MENU_BAR_HEIGHT, screenHeight - windowRect.height);
            
            windowRect = new UnityEngine.Rect(x, y, windowRect.width, windowRect.height);
        }

        

    }


}