using Sango.Manager;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
using System.Collections;
using System;

namespace Sango.UI
{
    /// <summary>
    /// 游戏开始界面
    /// </summary>
    public class UIStart : UGUIWindow
    {
        public Text version;
        public GameObject mapEditorBtn;
        public GameObject thxNode;
        public Text thxText;
        internal bool RestoringDesigner { get; set; }

        const string thx_content = @"<color=#ff9330>手机仔,
komorebi,
zd同学,
冬之绿叶,
鲁迪,
小半,
在路上,
雨辰-测试员,
阿尔萨斯,
李十六,
刑部尚书,
殤,
七寻,
平步青云,
(wx)*倫,
(wx)*鬼,
温柔的强韧,
(wx).
(wx)岁
东,
此世乃無間,
</color>

        ";

        string thxTxtUrl = "https://gitcode.com/gametank/sango_infinity/releases/download/thanks/thx.txt";
        string thxTxtFilename = "thx.txt";

        protected override void Awake()
        {
            base.Awake();
            thxNode.SetActive(false);
            thxText.text = thx_content;
        }

        private void Start()
        {
            version.text = $"版本: {Application.version}";
            if (!RestoringDesigner) GameMedia.Instance.PlayBgm(9);
#if (UNITY_ANDROID || UNITY_IPHONE) && !UNITY_EDITOR
            mapEditorBtn.SetActive(false);
#endif
            string thxFile = $"{Sango.Path.PersistentDataPathPath}/Author/{thxTxtFilename}";
            Sango.Directory.Create(thxFile, false);
            if (!RestoringDesigner) GameMedia.Instance.PlaySfx(45);
            if (Sango.File.Exists(thxFile))
            {
                thxText.text = File.ReadAllText(thxFile);
            }
           
        }

        public void OnNewGame()
        {
            GameMedia.Instance.PlayButtonSfx();
            Game.Instance.StartNewGame();
        }
        public void QuitGame()
        {
            GameMedia.Instance.PlayButtonSfx();
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, "是否要退出游戏??", () =>
            {
                Application.Quit();
            });
        }

        public void OnGameSetting()
        {
            GameMedia.Instance.PlayButtonSfx();
            Window.Instance.Open("window_game_setting");
        }

        public void OnMapEditor()
        {
            GameMedia.Instance.PlayButtonSfx();
            Game.Instance.EnterMapEditor();
        }
        public void OpenThx()
        {
            thxNode.SetActive(true);
            string thxFile = $"{Sango.Path.PersistentDataPathPath}/Author/{thxTxtFilename}";
            App.Instance.StartCoroutine(GitDownloader.Get(thxTxtUrl, null, (content) =>
            {
                if (!string.IsNullOrEmpty(content))
                {
                    File.WriteAllText(thxFile, content);
                    if (thxText) thxText.text = content;
                }
            }));
            StartCoroutine(DelayActive());
        }

        public void OpenProject()
        {
            GameMedia.Instance.PlayButtonSfx();
            Window.Instance.Open("window_start_project");
        }

        IEnumerator DelayActive()
        {
            yield return new WaitForSeconds(0.05f);
            thxNode.SetActive(false);
            thxNode.SetActive(true);

        }

        public void OnLoadGame()
        {
            GameMedia.Instance.PlayButtonSfx();
            Window.Instance.Open("window_scenario_save", 2);
        }

        public void OnTest()
        {
            string path = Sango.Path.FindFile("Scenario/Scenario.json");
            Scenario scenario = new Scenario(path);
            scenario.View = new ScenarioView
            {
                cameraPosition = new UnityEngine.Vector3(1407, 0, 796),
                cameraRotation = new UnityEngine.Vector3(40f, -50f, 0f),
                cameraDistance = 400f
            };

            Scenario.StartScenario(scenario);
        }

        public void OnModManager()
        {
            GameMedia.Instance.PlayButtonSfx();
            Window.Instance.Open("window_mod_manager");
            Window.Instance.Close("window_start");
        }

        public void JumpBilibili()
        {
            Application.OpenURL("https://space.bilibili.com/3546816591170057");
        }

        public void OnLogin()
        {
            Window.Instance.Open("window_login");
        }

        /// <summary>
        /// 打开更新说明窗口（window_update）。
        ///
        /// 【为什么不做「有没有新版本」的判断】这是玩家主动点开"看看更新了什么"的入口，
        /// 既没有新版本也要能看到当前版本的说明；是否提示新版本由 GameVersion 在启动检查时
        /// 自行弹窗决定，与本按钮无关。
        ///
        /// 【数据没拿到怎么办】窗口内会显示"正在获取更新说明……"并自行补发一次版本检查，
        /// 拿到后由 GameEvent.OnVersionInfoUpdate 原地刷新（见 UIUpdate.OnOpen）。
        /// </summary>
        public void OpenUpdate()
        {
            GameMedia.Instance.PlayButtonSfx();
            Window.Instance.Open("window_update");
        }
    }
}
