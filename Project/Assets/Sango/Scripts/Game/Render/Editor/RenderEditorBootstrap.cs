using UnityEditor;

namespace Sango.Render.Editor
{
    /// <summary>
    /// 编辑期注册渲染工厂：地形/城市等编辑器工具在非播放模式下也会创建渲染器，
    /// 若只依赖 RuntimeInitializeOnLoadMethod，编辑期会拿到空渲染器。
    /// </summary>
    internal static class RenderEditorBootstrap
    {
        [InitializeOnLoadMethod]
        static void Initialize()
        {
            RenderFactoryRegistration.Register();
        }
    }
}
