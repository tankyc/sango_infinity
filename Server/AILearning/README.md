# 三国游戏编队学习服务

**当前版本为 V2，保留 V1 接口和数据库。** 已经部署过 V1 的服务器请先阅读 [V2 升级与管理台](UPGRADE.md)。下方基础协议和线上接口示例描述 V1。

## 运行与接入

客户端启动时请求 `http://139.155.98.66/ai-learning/v1/model`。服务只绑定本机回环地址，使用原站点的独立路径接入。安装不会替换已有站点、模组市场、云存档和调试上报服务。

使用 Node.js 24，依赖随 Node 提供的 SQLite，无需安装 npm 包。进入本目录执行以下命令。

```sh
node --test server.test.cjs learning-v2.test.cjs
node server.cjs
```

默认端口为 3018。可用 `PORT` 改端口，用 `AI_DATA` 指定可写数据目录。手动启动默认使用当前用户目录下的 `.sango-ai-learning`。单实例运行。请勿把数据库放在站点静态资源目录。

### Linux 部署示例

主机使用 systemd 和 Nginx 时，在解压目录中执行以下命令。先检查 `command -v node` 和 `node -v`，确保服务文件的 `ExecStart` 指向实际的 Node 24 可执行文件。示例使用 `/usr/bin/node`。

```sh
node --test server.test.cjs
sudo install -d -m 0755 /opt/sango-ai
sudo install -m 0644 server.cjs learning-v2.cjs admin.html admin.js admin.css ai-learning.nginx.conf /opt/sango-ai/
sudo install -m 0644 ai-learning.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now ai-learning
sudo systemctl restart ai-learning
curl -i http://127.0.0.1:3018/ai-learning/v1/model
```

确认本地响应为 HTTP 200 且内容类型为 `application/json`。将下面一行加到 139.155.98.66 现有站点的 `server { ... }` 内。该片段包含 `location`，请勿直接放入顶层 `http` 块。若现有反代并非 Nginx，按同样的路径转发到本机 3018，保留路径并覆盖来自客户端的 X-Real-IP。

```nginx
include /opt/sango-ai/ai-learning.nginx.conf;
```

```sh
sudo nginx -t && sudo systemctl reload nginx
curl -i http://139.155.98.66/ai-learning/v1/model
```

新库的 `rows` 为空数组。若返回首页 HTML、跳转或错误页，先检查路径和虚拟主机。首次发布只读验证即可，避免往正式库写入模拟战果。排错使用 `journalctl -u ai-learning`。撤回时删除上述 include，检查配置并重载 Nginx，再执行 `sudo systemctl disable --now ai-learning`。数据库保留在 `/var/lib/sango-ai`，停服后备份整个目录，包括 SQLite 的辅助文件。

## 数据协议 v1

- `POST /ai-learning/v1/samples` 要求 JSON。请求只有 `schema=1` 和 `rows` 两个字段。每次 1–16 条、总长至多 4096 字节。不接收额外字段。批次通过校验后在单个事务内插入。重复 ID 不重复学习，返回 `accepted` 计本次新增数。
- 每条记录仅含 `id`、`kind`、`role`、`score`、`moved`。ID 是本次出阵随机生成的 32 位小写十六进制字符串。兵种类别 1–5。岗位 1 为单将，2 为双人补智，3 为双人补武，4 为其他双人，5 为三人补智，6 为其他三人。补强标准为相对主将提升至少 15 点。战果为 0–1000 的实际交战兵损交换占比。调动标记 1 表示已获授权且成员到达后两轮内首次参战，其他为 0。
- `GET /ai-learning/v1/model` 返回 `schema=1`、`generated`（Unix 秒）和 `rows`。每项仅含 `kind`、`role`、`bias`、`moveBias`。保留近 30 天样本，按兵种和岗位分别累积全体与调动子集的交换结果。每个分组至少 12 条，用 5 个中性样本作先验。偏差为 `(分数总和 − 500 × 数量) / (数量 + 5)`，向零取整，绝对值不足 80 记零。每分钟刷新一次。部署子集包含成功与失败，数据只反映相关性。
- 新服务不接收设备号、玩家名、账号、武将名、势力、城池、路线或存档。反向代理和网络仍可见请求地址。限流按源地址每分钟至多 6 批，进程合计每分钟 600 批，最多存 50 万行。达到容量后拒绝新增批次。只在内存保留当前分钟的限流计数。保留期过后旧 ID 不再去重。

## 游戏侧验证

1. 新版客户端默认使用「针对与学习」（`Adaptive`），离线也能运行。启动下载、匿名战果分享和 V2 扩展分享默认开启，已保存的手动设置优先。关闭匿名分享后两种上传都会停止。学习直辖调动默认关闭，既有调试遥测不受这些开关管理。
2. 启动后异步拉取 V1，超时 5 秒，最大 8 KiB。V2 按剧本规则组单独保存。本机权重不按时间过期。关闭自动下载仍保留并使用已有模型，异常响应或空权重不会覆盖有效数据。新权重在下一次全局回合首次决策时生效。V1 允许 30 种类别组合，每项对分数的调整上限为正负 4 分。测试驱动不使用下载的模型、不发样本。
3. 开启分享后，用玩家直辖部队实际交战。仅采集双方初始兵力比在 0.8–1.25 的直接交战，按首轮起三轮的有效伤害结算。无可验证伤害、自动委任、未交战即撤回和过期样本不会进入上传队列。每 30 秒起批量发送，失败退避，最多 4 次，内存队列上限 64，退出游戏后未上传的队列不保留。关闭分享会取消上传并清空待发队列。
4. 玩家对手画像只用本势力实际接触记录。用于局内的战区频率与服务端跨局的岗位偏好独立。网络模型不会指定武将、城市或下达调动。样本不足或模型为空时继续比较预设队与普通队。

当前地址使用明文 HTTP，模型未签名，限流和去重无法证明战果真实性。公开运营前建议启用域名 HTTPS，将客户端 `FormationSync.Endpoint` 切换到相应地址，并做异常流量监控和独立对局验证。客户端目前禁止跳转。
