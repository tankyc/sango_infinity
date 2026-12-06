using NUnit.Framework;

namespace Sango.Tests
{
    /// <summary>
    /// 固化分层约束：底层框架不允许反向依赖游戏层。
    /// 后续如果有人在 Framework 中直接引用 City/Troop 等游戏类型，这里会先失败。
    /// </summary>
    public class AssemblyBoundaryTests
    {
        [Test]
        public void Framework_AssemblyName_IsStable()
        {
            Assert.AreEqual("Sango.Framework", typeof(Sango.Log).Assembly.GetName().Name);
        }

        [Test]
        public void Framework_DoesNotReference_GameAssembly()
        {
            var referenced = typeof(Sango.Log).Assembly.GetReferencedAssemblies();
            foreach (var assembly in referenced)
            {
                Assert.AreNotEqual("Sango.Game", assembly.Name,
                    "Sango.Framework 不得反向依赖 Sango.Game，请把共享类型下沉到 Framework 或新建更底层的程序集。");
            }
        }

        [Test]
        public void GameAssembly_IsIsolatedFromPredefinedAssembly()
        {
            Assert.AreEqual("Sango.Game", typeof(Sango.Core.Scenario).Assembly.GetName().Name);
        }

        /// <summary>
        /// 逻辑层不得依赖具体渲染实现：Game 只能看到 Game 内的接口契约。
        /// </summary>
        [Test]
        public void RenderContract_LivesInGameAssembly()
        {
            Assert.AreEqual("Sango.Game", typeof(Sango.Render.IRender).Assembly.GetName().Name,
                "IRender/ITroopRender 等渲染契约必须留在 Sango.Game，否则逻辑层会反向依赖渲染实现。");
            Assert.AreEqual("Sango.Game", typeof(Sango.Render.ITroopRender).Assembly.GetName().Name);
        }

        /// <summary>
        /// Game 程序集不得引用 Sango.Render；渲染只能通过 RenderFactory 在运行时注入。
        /// </summary>
        [Test]
        public void Game_DoesNotReference_RenderAssembly()
        {
            var gameAssembly = typeof(Sango.Core.Scenario).Assembly;
            foreach (var assembly in gameAssembly.GetReferencedAssemblies())
            {
                Assert.AreNotEqual("Sango.Render", assembly.Name,
                    "Sango.Game 不得引用 Sango.Render，请通过 Sango.Core.RenderFactory 创建渲染器。");
            }
        }

        /// <summary>
        /// 具体渲染器必须位于独立的 Sango.Render 程序集，且依赖方向为 Render -> Game。
        /// </summary>
        [Test]
        public void ConcreteRenderers_LiveInRenderAssembly()
        {
            Assert.AreEqual("Sango.Render", typeof(Sango.Render.TroopRender).Assembly.GetName().Name);
            Assert.AreEqual("Sango.Render", typeof(Sango.Render.CityRender).Assembly.GetName().Name);
            Assert.AreEqual("Sango.Render", typeof(Sango.Render.ObjectRender).Assembly.GetName().Name);

            var renderAssembly = typeof(Sango.Render.TroopRender).Assembly;
            bool referencesGame = false;
            foreach (var assembly in renderAssembly.GetReferencedAssemblies())
            {
                if (assembly.Name == "Sango.Game")
                {
                    referencesGame = true;
                    break;
                }
            }
            Assert.IsTrue(referencesGame, "Sango.Render 应依赖 Sango.Game（Render -> Game 单向依赖）。");
        }

        /// <summary>
        /// 渲染工厂的注册逻辑必须完整：Game 侧所有创建入口都能拿到实现。
        /// </summary>
        [Test]
        public void RenderFactory_RegistersAllCreators()
        {
            Sango.Render.RenderFactoryRegistration.Register();

            Assert.IsNotNull(Sango.Core.RenderFactory.TroopCreator);
            Assert.IsNotNull(Sango.Core.RenderFactory.CityCreator);
            Assert.IsNotNull(Sango.Core.RenderFactory.BuildingCreator);
            Assert.IsNotNull(Sango.Core.RenderFactory.FireCreator);
            Assert.IsNotNull(Sango.Core.RenderFactory.GateCreator);
            Assert.IsNotNull(Sango.Core.RenderFactory.PortCreator);
            Assert.IsNotNull(Sango.Core.RenderFactory.EditorBuildingCreator);
            Assert.IsNotNull(Sango.Core.RenderFactory.StrategyBuildingCreator);
        }
    }
}
