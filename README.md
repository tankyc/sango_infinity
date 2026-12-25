# 无限三国

## 关于停止维护开源版本的公告

致每一位关心《无限三国》的朋友：

很遗憾地告诉大家，**我决定停止维护《无限三国》的开源版本，今后将以闭源方式继续开发这款游戏。**

AI 给游戏开发带来的冲击远远超出了我的预期。如今，借助 AI，任何人都有机会在这份代码的基础上，创作出比《无限三国》更出色的作品。

大家一起写剧本、绘制地图、分享作品，才有了《无限三国》原版的模组生态。让我最痛心的是，在这场变化中，这个生态逐渐瓦解，玩家、创作者和我之间来之不易的信任也在一点点消散。

做出这个决定并不容易。感谢每一位为《无限三国》贡献代码、制作模组、提出建议的朋友，也谢谢每一位陪我走到今天的玩家。

—— tank

已发布的开源版本仍沿用各自发布时的许可协议。

## 项目简介

《无限三国》是一个基于《三国志11》的重制项目。

- GitHub 仓库 <https://github.com/tankyc/sango_infinity>
- Gitee 仓库 <https://gitee.com/flyingtank/sango_infinity>
- GitCode 国内镜像 <https://gitcode.com/gametank/sango_infinity>
- [原作者 tank 的个人主页](https://space.bilibili.com/3546816591170057)（哔哩哔哩）

## 授权协议

本项目的原创代码采用 [GNU 通用公共许可证第 3 版](LICENSE)（GPL-3.0-only）授权。第三方代码和资源仍适用各自的许可或权利声明。改版发布前请阅读[第三方资源版权与免责声明](DISCLAIMER.md)。

### 项目来源与作者署名

欢迎在《无限三国》的基础上继续创作。发布原版或改版时，须在游戏开始界面完整展示《无限三国》的项目名称，并保留原作者 tank 的署名和个人主页链接。发布改版时，还须清楚说明作品与原项目的关系。

改版作品可采用以下署名方式。

> 本作基于开源项目《无限三国》改版而成，原作者为 [tank](https://space.bilibili.com/3546816591170057)。

上方三个仓库地址仅供参考，改版作品可自行选择是否展示。详见[附加署名条款](NOTICE.md)。

## 原版生态保护

《无限三国》的模组生态凝聚着玩家与创作者的心血。为了让大家持续分享兼容的作品，维护原版模组生态的价值与健康发展，我们希望所有直接或间接基于《无限三国》修改的项目都遵循两项原则。

- **模组与创意工坊留在原版。** 改版不得建立、沿用、改造、接入或使用模组及创意工坊功能，包括本地模组、原版服务、自建系统和第三方平台。
- **改版仅以独立全量包发布。** 首次发布及后续更新均须能独立安装、运行，不得以模组、工坊条目或增量补丁等形式分发。

官方渠道以这两项原则作为收录条件。独立渠道自愿遵循，GPL-3.0 授予的权利不变。详见[原版模组生态保护规则](ECOSYSTEM.md)。

## Unity3D版本以及依赖包
需要使用**Unity3D 2021.3.40f1**以上版本打开Project文件夹项目，需要导入**2DSprite**, **Universal RP**, **Burst**包。  

增加对HybridCLR支持
## 安装HybridCLR参考[https://www.hybridclr.cn/docs/basic/install](https://www.hybridclr.cn/docs/basic/install)

## 第一次启动
初始启动会有一个弹窗需要选择到Build文件夹，打包直接生成在Build文件夹即可。如果当时未选中,游戏启动会报错找不到Mods文件夹，此时可通过菜单<Sango->工具->重设项目文件夹>重新选中Build文件夹即可  

打包前需要选择菜单Sango->模组->资源包导出 会在Build/Package下生成资源包  

安卓打包生成资源包后需要Sango->打包->压缩资源包至StreamingAssets

## 第三方资源版权与免责声明

《无限三国》原项目出于学习和研究目的，使用了部分从《三国志11》中导出的资源，游戏地图也参考了该作的设计。相关权利归各自权利人所有，项目代码的开源许可不包含这些第三方素材的再分发授权。

**无论免费或收费，改版发布者均须在首次发布及每次更新前，自行清除仅供学习、研究的第三方版权资源及授权不明的素材。** 所需素材请使用原创或依法可再分发的内容替换。发布者须对自己的使用和传播行为依法承担相应责任。详见[清理要求与免责声明](DISCLAIMER.md)。

## 游戏截图

![截图1](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOt5BoE4*yXdmezA*Xx9*VKJqJWkgjHfasBs3OskyAOslZUqcpftu*8l6C*r7b1*JBhaQmFyPb1kKS.5.IPI9LXM!/b&bo=YAk4BGAJOAQBJwA!&rf=viewer_4&t=5)

![截图2](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOgIIJyRIILo8J7L7Qzt9lVYKWX7UCoUCarrTCGz1ogNNxKn*q6L07pUTCmoskgHDrfbxeSDpQUUBkP2DjlPC00U!/b&bo=YAk4BGAJOAQBJwA!&rf=viewer_4&t=5)

![截图3](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOogpLdnK2Jk0kBuvl30irz5nj2T3dYKFvuFliBhbD6zXs1KUg7SLTymAk*Pmf*X.KOe22LWWpT.cPOW0UJGuVkc!/b&bo=YAk4BGAJOAQBNxA!&rf=viewer_4&t=5)

![截图4](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOmCFzsIsLhQvESXHNTbjxHr3OJb6OoWDzC28Wj1zNsbncxr5GksV0qsLAcqprTILbn66BN9bduR0fP1.nbUUcUo!/b&bo=YAk4BGAJOAQBNxA!&rf=viewer_4&t=5)

![截图5](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOiHH6w.vo3f6Quo3lg8W.GoaUarE1nq3ogbqEMV5vO96v7Zq8y72fJunAkKlEDnIAfbB5BSFQnO2Yhv5U.OknXI!/b&bo=YAk4BGAJOAQBNxA!&rf=viewer_4&t=5)

![截图6](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOp*RCoGaT1Z8EUoSSOd2m556tmIABVS2JkZnp9IOrmNx39osw*nThstIHShIvTCANHqow3WcfthrSDWzjadeV0k!/b&bo=YAk4BGAJOAQBNxA!&rf=viewer_4&t=5)

![截图7](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOihQM*dAntK8p2t0YKzgF*UcoIySyFabAkj1bMwJ7ttOzeggJdCNPpYo7jUmUDCzK3Sw*LoK4VZT7MGSHWLT0ss!/b&bo=YAk4BGAJOAQBJwA!&rf=viewer_4&t=5)

![截图8](http://photonjmaz.photo.store.qq.com/psc?/V53pqxsJ0cBjNo2E9XnT21E6GB2SflsR/u1t9cOvsyVOSjfy1UV.fOojxFpn.9WZows5a3inn87OffpMX3yIxEjOPyof1ZPTKQoA9aytvYpCpzjWI6xNbK9E5eYpeFTUyKpRfqeVIgro!/b&bo=YAk4BGAJOAQBNxA!&rf=viewer_4&t=5)

## Mail:1052058@qq.com
