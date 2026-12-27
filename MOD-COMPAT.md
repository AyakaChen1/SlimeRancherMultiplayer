# 《史莱姆牧场》一代双人版 · 五个模组的兼容进度

记录于 2026-12-20。**已完成兼容性检查，尚未开始改代码。** 两名玩家都用 Windows 和 Steam，希望直接邀请好友，沿用现有双人版。当前游玩包没有加入这五个模组。

**下次先测 Kookadoba 果树。** 在 [Tests/LobbyProtocolTests.cs](Tests/LobbyProtocolTests.cs) 里给普通和高级果树各写一个测试，复现作物编号 23、24 发出去后客人读不出来的问题。用黄金姜的 11、22 做对照。先跑通这一小步，再处理 14 种牧场升级。

## 这次实际测到了什么

五个模组一起放进独立游戏副本，使用当前双人版 DLL 和专用新档。SRML 识别了全部五个模组，Steam 私人大厅、本机收发、进入牧场、基础吸取和保存测试通过。**还没用两个 Steam 账号验证这些模组的玩法。**

| 模组 | 已知结果 | 下次验收 |
|---|---|---|
| InfiniDrone 1.0 | DLL 与上游推荐版的哈希相同，通过加载检查。 | 不浇水跨一天，检查无人机工作、收集和出售是否只结算一次。 |
| Kookadoba & Ginger Grower 1.1 | 黄金姜 11、22 能编解码。Kookadoba 果树 23、24 在接收端被拒绝。 | 房主和客人分别播种、收获、移除作物，升级花园后重进检查。 |
| Ultimate Ranch Upgrades 1.0.3 | 动态注册的 14 种升级在这次组合下编号为 18～31，全部超出现有同步范围。 | 双方分别购买，核对共同余额、升级效果、离开重进及重启读档。 |
| Smart Vacpack 1.1.2 | 默认允许同一种物品占多个格子。客人背包按物品种类记总数，没记录每格位置。 | 同种物品装满一格再吸进第二格，切格、吐出、存仓、重连，逐格核对数量。 |
| Instant Vacpack 1.0.0 | 默认按左 Ctrl。会直接操作背包、市场和精炼器，可能绕过房主的结算流程。 | 客人快速转移到仓库、市场和精炼器，核对扣货和到账。再测重复操作和掉线。 |

后两个模组的风险来自代码检查，还没实测出丢失或复制物品。作物编号通过编解码也只代表消息能传过去，生长、产物和存档仍要单独验证。

## 分两轮做

### 第一轮 · 无人机、种植、牧场升级

- [ ] 先跑 `./Test.ps1` 留下基准。用 [Networking/PlotFrame.cs](Networking/PlotFrame.cs) 的真实编解码复现果树失败。当前 `Crop > 22` 会拒绝整个地块消息。放行已注册的作物，同时保留未知编号和非花园地块的拒绝测试。
- [ ] 核对两端的模组注册名称和编号。18～31、23～24 是本次加载组合的观测值，增减模组后可能改变。优先按名称核对，避免同一编号在两台电脑上代表不同升级。
- [ ] 从客人购买到房主处理，依次检查 [RanchSession.GuestUpgradePlot](Players/RanchSession.cs)、[WorldSyncFrame](Networking/WorldSyncFrame.cs) 的 1～17 校验，以及 [RanchWorldSync.HandleGuestRequest](Players/RanchWorldSync.cs) 的上限。由房主核对价格、余额和是否已买，重复请求只扣一次。
- [ ] 房主发地块和客人重建地块时，同时检查 [RanchPlots.UpgradesOf 和 Apply](Players/RanchPlots.cs) 的 `DELUXE_COOP` 上限、[PlotFrame](Networking/PlotFrame.cs) 的 `0x3fffe` 掩码。当前 32 位掩码最高只能表示编号 31。另测保护器电量、容量、缩小效果等附加状态，确认已购标记与实际效果一致。
- [ ] 用测试档检查无人机，再一起开这三个模组做回归。保留原双人包供回退。

### 第二轮 · 两个背包模组

- [ ] 对照 [GuestBag](Players/GuestBag.cs) 的 `CanTake / Snapshot / Apply / Save / Load`。当前普通背包最多四种物品，每种上限随升级为 20～100。先确认能否只开启 Smart Vacpack 的显示和高亮，再决定是否扩展到按格同步，保留旧档读取。
- [ ] 对照 [RanchSession](Players/RanchSession.cs) 和 [RanchWorldSync](Players/RanchWorldSync.cs) 的客人请求。验证 Instant Vacpack 快捷操作是否经过房主，重点检查同一批结晶只扣一次、公共钱包只加一次。两个背包模组都修改吸枪逻辑，先各自测试，再一起启用。
- [ ] 最后用两台电脑测试 Steam 邀请、客人断线重连、房主保存重启。两边使用同一份构建、相同模组和配置，保留一轮不装额外模组的对照结果。

## 本机资料

- 基准为 Crunchik 0.9.30，Steam 构建 20421381，SRML 0.2.1c。构建方法、原版双开测试和存档路径见 [DUO.md](DUO.md)。当前双人版改动还在本地工作区，更新上游前先保留这些改动。
- 原始五模组压缩包位于 `D:\doc\qq\qqdownload\InfiniMod-148-1-0-1624751467 - 副本.zip`。SHA-256 为 `E40E768596BDFFAA69E799EEFEBB8E4FECFEB79F06C42B20F0AF534104C97E5E`。
- [兼容检查日志](../playtest/compat-1506/all-five.log) 中搜索 `[CHECK]` 可查看实际编号、配置与编解码结果。[探针源码](../playtest/compat-1506/Probe.cs) 与 [SRML 日志](../playtest/compat-1506/all-five-srml.log) 在同一目录。`additions` 含五个 DLL 和测试专用的 `TestProbe.dll`，发布时排除探针。
- 测试副本为 `D:\project\slime\playtest\game`，这次的测试档为 `playtest\compat-1506\all-five-profile`。测试结束后已撤下额外模组并恢复测试副本的原 DLL。继续开发时使用独立测试档。正式联机档由房主保存，备份时保留配套的 `.sav` 和 `.mod`。
- [当前可玩的压缩包](../SlimeRancher-Duo.zip) 保持原样。[启动器](Launcher/Launcher.cs) 的双人版分支设置了 `library.Safe = true`，会跳过启动器模组库里的附加项。[Library.Apply](Launcher/Library.cs) 仍会统计实际安装的 DLL 指纹。下次打包要验证两端确实加载了预期组合。

## 工作量参考

优先做第一轮。无人机以验证为主，果树的失败位置已确定，牧场升级的主要工时在逐项验证效果。第二轮最费时间的是背包存档和交易一致性。

上次讨论暂估第一轮约占五小时额度的 20%～35%，第二轮约 25%～50%。这些数字只用于安排顺序，无法据此预测实际扣量。之前看到的 46% 包含选型、搭环境、开发和测试。建议每轮做完一个可验证的小目标就看一次实际余量。

跨世界同时模拟和房主迁移留作独立任务。
