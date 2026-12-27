# 《史莱姆牧场》一代 Steam 双人版 · 实玩反馈

08 包新增 32 条实玩反馈已登记于 [Tibo 双人实玩反馈（08 包）](Documentation/PLAYTEST-08.md)（索引：[COOP-GRAPH.md](Documentation/COOP-GRAPH.md)）。

2026-12-20，共 13 条，按玩家反馈顺序编号。未注明主客机的现象，后续在两端分别核对。实玩时的附加模组组合未确认。

## 09b 第二批排查新增记录（迅捷峡谷双人，`srmp/27`）

**实修并验证（专用组件单/双进程探针通过）。**
- **Z11（迅捷峡谷双人同区玩法）**：新增 `SharedValley09b.cs` 与 `CoopAction.ValleyAction`/`ValleyState`（`srmp/27`）。
  - 客机触发 `QuicksilverEnergyGenerator.Activate()` 改为发申请给房主；房主校验同区、距离（`<= 18m`）、`INACTIVE`、按客机独立序号防重（断线在 `ForgetPeer` 清理），启动一次后广播权威状态与 `model.timer`（中途加入保留剩余时间），`COOLDOWN`/`INACTIVE` 清理状态与音乐。
  - 客机拾取补给站经 `Ammo.ReplaceWithQuicksilverAmmo` 申请入账，房主校验真实附近 `QuicksilverAmmoReplacer`（距离 `<= 14m`、发电机 `ACTIVE`、冷却、弹种表与数量上限），写入独立 `tempGuestBags`；`GuestBag.ClaimTempAmmo` 对冲突弹种替换防无限累积；`GuestBag.Apply` 放行 `VALLEY_AMMO_1..4`，实测 `5` 发补给→`2` 发真实 `GuestBag.Release` 连发→房主临时包与客机 `NIMBLE_VALLEY` 弹药均剩 `3`，普通 `GuestBag` 不变。
  - 客机触发检查点经 `ExtendActiveDuration` 申请，房主按真实附近 `QuicksilverEnergyCheckpoint` 自身 `extensionHours` 与冷却结算（忽略客机自填加时值）；客机屏蔽 `QuicksilverPlortCollector.Update` 防重复本地销毁/收结晶。
- **E21 按需诊断入口**：`DescribeActor` 已接到 `Settings -> Entity diagnostic (local log)` 按钮（只输出非隐私的 `zone/total/nearby/largos` 及实体可见性状态到本机日志）。双进程探针仅确认房主/客机镜像匹配同一 `long largoId`，未复现洞穴大型消失。
- **P31 诚实口径**：`World09` 双进程验证的是 `currValue` 数值同步及源码路径 `MarketUI.EconUpdate`（`component.amountText.text`）；无头探针中 `MarketUI count=1` 未做人眼面板文本核验。
- **未覆盖范围（待实玩）**：尚未在真实 `VALLEY` 地图场景实地双人跑完整场竞速、真实跨网络 Steam 联机与长时通关。

## 09 第一批排查新增记录（世界与进度，`srmp/26`）

**实修并验证（单/双进程探针通过）。**
- **P13（客机重连重播开场 `IntroUI`）**：根因为 `SwitchToGuest()` 新建空目录且原 `GuestVacuumActive` 在 `RanchSession.cs:344` 才置位，晚于 `IntroUI.OnEnable`。新增 `IsGuestJoiningOrActive`（涵盖 `Join()` 时已置位的 `guestProfile = true`）并在 `SharedWorld09.cs` 拦截 `IntroUI.OnEnable` / 配对守卫 `OnDisable`，仅作用于联机客机，不影响单机与房主首次开档。
- **P10（客机 `MARKET` 教程重复）**：在 `ZoneStatePayload.Flags` 新增 `FlagMarketTutorialDone`（`8`），直传房主存档真实的 `TutorialDirector.IsCompleted(MARKET)` 状态；不同牧场不再互相串扰，新存档保留初次引导，已卖过结晶的牧场不再重弹。
- **P31（结晶市场报价不一致）**：在 `EconomyDirector.ResetPrices` 挂载 Postfix，触发即刻重置 `nextCurrencyRefresh` 并广播完整 `Balance(scene, currency, session)`，避免 5 秒刷新窗口内或货币未变时漏推报价。
- **Z23 / Z28（遗迹开关与拼图槽失步）**：反编译确认原版 `MasterSwitchModel.NotifyParticipants()` 不调用 `switchables`/`slaves` 的 `SetStateForAll`；且 `pendingSwitches`/`pendingSlots` 预置 `model` 后二次重试会命中早退分支。`ApplySwitch`/`ApplySlot` 已补齐 `RefreshSwitchComponents` 与 `RefreshSlotComponents`，并实测开关子组件状态、槽位解锁与 `activateOnFill` 门激活。

**复测未复现 / 待实玩 / 明确边界。**
- **E21（洞穴岩石剑齿虎大型消失）**：首次单进程探针失败系探针未设 `guestMirrors.TestHostScene = true` 导致同场景 `BeginGuestWorld` 藏掉房主实体；修正后单进程（生成→分离→丢包返回→销毁不复活）与双进程（传真实 `long largoId=515` 核 `HasActor(id)`）均通过，未复现房主实体误消失。已补 `EntityMirrors.DescribeActor` 按需诊断入口。
- **Z11（迅银山谷竞速）**：反编译确认 `QuicksilverEnergyGenerator.Activate()` 绑定本地 `VacDisplayTimer`/`HUDCountdownUI` 与 `VALLEY` 区域计时器，而原版 `RegionRegistry` 无法同时激活 `HOME` 与 `VALLEY`；维持 `GuardGuestGeneratorActivate` 客机禁启动边界，`SharedTempAmmo` 隔离临时弹药并保留 `QUICKSILVER_PLORT` 可携带。
- **E14 / E20（粉红结晶绿方块 / 箱子错模）与 E09（焦油过多）**：`batchmode` 跳过 `CopyRenderers`；源码排查未发现确定性材质回退 bug，未盲改，保留为待非无头实机复现。

## 08 版排查新增记录

**玩家安全与水箱。** `SharedPlayerSafety` 补齐客机辐射、接触、尖刺等环境伤害转发与冷却，并修复环境伤害物无 `Identifiable` 时调 `GetActorId` 抛异常的问题；另查出原版 `Ammo.GetAmountFilledPerVac(WATER_LIQUID) == 5` 导致的 5 倍虚增 Bug，改用 `MaybeAddToSpecificSlot` 精确写入并支持魔力水乱序替换普通水。

**装饰器、探险、生态、特殊任务与跨区。** 新增 `SharedDecorizer`（对齐原版 `DecorizerUI` 只选不取、吸枪取出防重放/满包）、`SharedAdventure`（房主防重开宝藏球、客机拦截机关/绿洲/发电机、移除重复 `SendStoryMail`）、`SharedEcology`（去除与 `CoopEvents` 重复的金币特效及 `DayNightState` 时钟双写）、`SharedSpecialQuests`（拒绝废弃远程 `OpDeliver`/`OpStart`，单向同步状态）、`SharedZoneControl`（C3 接入 `regions.Begin`/`Commit` 并实证原版 `HOME`/`DESERT` 不可共存）及 `SharedTempAmmo`（独立 `tempGuestBags` 不污染 `GuestBag.All`，保留 `QUICKSILVER_PLORT` 可携带）。详见[玩法对照](PARITY.md)。

## 07 版排查新增记录

**科技设备与牧场消费（`srmp/24`）。** 06 之前抽取器、传送仓、诱捕器仅同步站点外观与旋转角，玩具商店与牧场配色/外观无联机权威链路。07 新增 `ExtractorFrame`、`DepotSnareFrame`、`ToyFrame` 与对应房主权威同步模块，在隔离副本中通过单进程与双进程验证（零 `FAIL`/异常）。具体覆盖与缺口见[玩法对照](PARITY.md)。

**E2E 验收加固（第二轮）。** 新增 `CoopAction.ExtractorInteract` 使客机真实 `Extractor.OnInteract()` 走房主结算，并将 `lastExtractorInteractSeq` 提前到成熟度检查之前以防旧包成熟后重放；移除传送仓/诱捕器伪存入远程指令（`OpDeposit`/`SnareAction` 强制拒绝），改为单一物理进仓上饵 + 真实 `TryTakeFromCatcher` 取出；移除 `SharedToys.ResolveToySpawn` 的 payload 坐标后门并改为确认 `InstantiateActor` 成功后再扣款发回执；修复 `SteamPeerConnections.SendWorld` 在 `#if SRMP_PAIR_TEST` 下缺失的 `probeSend` 转发；`Test-07.ps1` 增加 `-RequiredLogPatterns` 守卫以防空壳假通过。具体分类证据与缺口见[玩法对照](PARITY.md)。

**探针与工具修正。** `Test-07.ps1` 初版存在空 `$trackedProcesses` 参数绑定错误与 `[SRMP SMOKE] PASS` 正则漏匹配 `]` 的问题，均已修复并重跑通过。`ToyFrame.cs` 移除不可达常量分支；`SharedToys.cs` 修正 `SlimeAppearanceDirector` 归属为 `SceneContext`。

## 06 版排查新增记录

**扩建门重复扣款。** 在 05 测试副本里，客机先购买，房主再按已打开菜单里的确认键，余额会再次减少。06 从房主和客机两边复核当前门状态。两边都能免费打开已解锁但尚未打开的关联门。单纯重发同一扇已经打开的门的请求，在 05 就会被拦截。

**无人机任务与站台电量。** 05 只同步装置种类和角度。06 由房主处理工作指令，客机只显示结果。具体测试和未覆盖项见[玩法对照](PARITY.md)。

## 14　客机无法升级 7Zee，或升级后无效

**[第 05 包 · 共同经营](../SlimeRancher-Duo-05-Economy.zip)** 使用 `srmp/22`，两人都需要更新。04 已有的装备商店同步没有覆盖宅邸的 7Zee 奖励俱乐部，客机本地购买的等级也无法进入房主存档。

05 将[购买请求与结算](Players/RanchEconomy.cs)和[等级、库存同步](Players/RanchLedger.cs)接到房主上。双进程测试中，客机连点两次购买，双方只消费一次，客机打开的界面显示 1 级。另用独立游戏存档测试了 1 到 28 级、重复购买、未解锁和余额不足。退游戏重新读档后是 28 级，色彩和玩具图鉴仍然解锁。每一级奖励的实际用途还需分项检查。

[原版玩法对照与本轮测试记录](PARITY.md)另列了地块、科技、过夜、倒下和存档的结果。

## 01–13 历史处理记录

[第 04 包 · 双人协作](../SlimeRancher-Duo-04-Coop.zip)于 2026-12-21 使用协议 `srmp/21`。以下保留当时的测试结论和玩家上报的现象。

| 反馈 | 04 包的处理和测试 |
| --- | --- |
| 01 跳跃 | 在同一角色上直接驱动原版跳跃，开关联机输入逻辑，短按两次均为 1.4645，长按均为 2.1117。未改弹跳参数。尚未用两只实体手柄比较。 |
| 03、04、09 交互 | [菜单输入](Players/RanchControls.cs)让打开窗口的人切到菜单操作，世界继续运行。实测 H 留言不会叠开，留言、空地设施都能取消并恢复角色操作。地图解锁和恢复时同步检查了全息标志、特效和碰撞体。 |
| 05、06 吸枪 | 拉动物品和装入背包分开判断。四格装着不同物品时能吸动第五种，但不会收走。大史莱姆由房主确认持有人，只有持有人可锁定，遵循原版吸附设置。检查了发射后的解除和房主摄像机隔离。 |
| 07、11、13 世界 | 保留第 03 包的生成与移除规则。同步范围上限从每人 192 个对象增加到 384 个，密集区域每秒可靠补发完整名单。双进程测过丢包后的持续存在、成长和采摘。 |
| 10 玩家识别 | [行为与伤害](Players/RanchTargets.cs)在追踪、凝视、扑击、逃跑和受击环节识别同地图组的客机。实测凶暴大型史莱姆追客机、被吸住后咬持有人，黄金和招财猫会因客机靠近逃跑。普通史莱姆的食性和饥饿规则保持原样。 |
| 12 任务 | [交易所](Players/SharedExchange.cs)由房主生成委托、处理交付并结算。同步候选人、当前任务、需求、已交数、奖励和截止时间。客机选择任务时校验位置与委托版本。H 留言涉及剧情时，房主按附近实际留言更新进度。操作教程仍跟随各自角色。 |
| 02、08 表现 | [事件](Players/CoopEvents.cs)和[特效](Players/RanchEffects.cs)覆盖售卖、张嘴、进食、偏爱食物、变身、产出、黄金结晶、招财猫金币、砸地和交货。客机的金币移除原版入账组件后才显示。双进程验过事件接收与重复消息，未逐项肉眼核对画面与音效。 |

### 04 包验证记录

最后一次回归的独立日志包括[远处刷新](../playtest/all-20261221-174532-386/host.log)、[按键、跳跃和史莱姆行为](../playtest/all-20261221-174604-621/host.log)、[委托房主](../playtest/all-20261221-174642-597/host.log)、[委托客机](../playtest/all-20261221-174642-597/guest.log)、[丢包房主](../playtest/all-20261221-174718-893/host.log)和[丢包客机](../playtest/all-20261221-174718-893/guest.log)。最后一轮漏发 136 个对象包中的 27 个，客机持续观察 10.19 秒，果实大小随房主变化，最终收到一次入包确认。以下保留开发过程中更长的一轮记录。

- [系统测试](Tests/SystemsProbe.cs)在单个游戏进程中调用原版角色、交易所、史莱姆、吸枪和 UI。新生成凶暴史莱姆有原版咬人冷却，测试为观察一次咬合而推进冷却，正式版保留原冷却。
- [双进程房主](../playtest/all-20261221-174227-679/host.log)和[客机](../playtest/all-20261221-174227-679/guest.log)通过本机回环传输新版消息，接收端刻意重复投递。客机选择委托、房主调用原版交付接口，客机收到进度与完成状态，测试奖励回调只触发一次。17 点伤害只让客机从 100 变为 83。该测试刻意隔离了共享余额消息以检查效果本身不会发钱，房主原版市场余额从 100 增到 109。
- [采摘与剧情](../playtest/all-20261221-174812-221/guest.log)省略 21 次吸取请求中的 5 次，[房主](../playtest/all-20261221-174812-221/host.log)确认收到胡萝卜和饱饱果，客机也收到入包确认，12 封剧情信和结尾界面通过。
- [持续存在](../playtest/all-20261221-172956-577/guest.log)省略 379 个对象包中的 75 个，史莱姆和果实连续 45 秒可见，果实大小有变化，重复拾取被拒绝。
- 这些测试均使用独立存档，无窗口运行。仍需在两个 Steam 账号间验证好友邀请、真实手柄、自然遇到招财猫、完整委托奖励掉落和隔天续档。房主退出后结束本次会话。不同地图组仍需会合。

## 历次处理计划与原始反馈

1. **史莱姆表情（第 10 条的显示部分）已出测试包，待双人确认。** [第一阶段测试包](../SlimeRancher-Duo-01-Faces.zip) 保留原有存档路径和网络格式。原版换脸时直接更新材质，`SlimeAppearanceApplicator.SlimeExpression` 没有随之更新。[SlimeExpressions](Players/SlimeExpressions.cs) 按对象记录实际调用的表情，房主发送和客机判断是否重复时共用这份记录。未改饥饿值、进食或攻击目标。
2. **刷新（第 11 条）已出[第二阶段测试包](../SlimeRancher-Duo-02-Spawns.zip)，包含第一阶段。** [GuestSpawns](Players/GuestSpawns.cs) 在房主端检查同地图组内客机进入的史莱姆刷新点，清理过量生物时采用最近玩家距离。保留原版触发概率、时段、数量、冷却和定时刷新逻辑。待双人确认。
3. **史莱姆行为（第 10 条的行为部分）。** 分开验证寻路、凝视、扑击、逃跑和伤害归属。尤其核对客机吸住凶暴史莱姆时，`AttackPlayer.RegistryUpdate` 是否误咬房主。
4. **交互与任务（第 03、04、09、12 条）。** 先查菜单输入、地图点外观，再分开处理个人教程和团队委托。原版 `MapDataEntry.UpdateHologramState` 同时更新图标、特效和碰撞体，单独同步地图列表无法触发这些更新。
5. **事件与表现（第 02、08 条）。** 先对照售卖特效和教程回调，再看招财猫吐钱。客机播放表现时避免重复发钱。第 01、05、06、07 条仍单独跟踪。

第一阶段用独立测试档在单个无窗口 Unity 进程中创建两只粉红史莱姆，依次测试饥饿、极饿、开心、张嘴、开心。[测试](Tests/PairProbe.cs) 检查了快照编码与解码、不同对象互不影响、重复表情跳过和眼嘴材质。[测试日志](../playtest/faces-20261220-161649-731/test.log) 和协议测试均通过。还需在两台电脑上观察自然饥饿、喂食和重连后的画面。

## 01　跳跃疑似失去蓄力

玩家记得以前跳跃可以蓄力，现在感觉没有了。04 包保留原版长按起跳加力。若手柄仍感觉不同，留意喷气背包是否已解锁、手柄绑定和按键持续时间。

## 02　客机缺少售卖动画和特效

出售物品时，客机看不到售卖动画和特效。分别记录房主卖、客机卖时双方的画面和余额变化。玩家反馈的是表现缺失，金额是否正确待核对。

## 03　H 留言点反复弹出，关不掉，仍能移动和吸吐

与场景中标有「H」的点交互，窗口反复弹出，无法正常关闭。窗口打开期间仍可走动、吸入和发射物品。复现时分别试单次点击、按住交互键、松手后关闭，观察关闭后是否立即重开。关联第 09 条。

## 04　地图已经共享解锁，数据点仍显示可以激活

一人激活新区域的地图数据点后，**两个人都能看到新地图**，但场景中的数据点仍显示可以激活。分别由两人触发，核对两端的节点外观、交互提示，以及离开区域再回来后的状态。是否真的能重复激活待确认。

## 05　客机物品栏满时失去吸力

客机物品栏满后，吸枪无法把目标吸过来。分别测四格都占用但同类还能叠加、目标那格已满、四格数量全满。分开记录目标有没有被拉动、能否收入背包，以及大型史莱姆能否吸到枪口。

## 06　客机需要持续按住吸取，大史莱姆无法固定在枪口

玩家描述为「客机无法吸大史莱姆固定在枪口，需要长按吸起」。对比房主和客机吸取同类大型史莱姆时，靠近枪口、持续按住、松开吸取键和按发射键四个阶段的表现。核对是否与第 05 条的背包容量有关。

## 07　两端看到的作物成长进度不同

第 03 包将房主端作物的实际大小传给客机。作物用原有数据包中仅用于同类对象的一个字节表示大小，单位为 1/64，采摘仍由房主判定。已通过大小变化和采摘测试。未验证所有作物的材质、腐烂和季节表现。

两张图里树上饱饱果的大小有明显差异。复现时对准同一棵树，同一游戏时刻比较果实大小、成熟状态和实际可采摘性。两张原图未标明哪张来自房主，图 A 也没有显示游戏时间。

| [图 A · 正在吸取，果实较大](Documentation/images/2026-12-20/fruit-tree-a.png) | [图 B · 第 2 天 17:05，果实较小](Documentation/images/2026-12-20/fruit-tree-b.png) |
|---|---|
| ![图 A，吸枪对准较大的果实](Documentation/images/2026-12-20/fruit-tree-a.png) | ![图 B，树上的果实较小](Documentation/images/2026-12-20/fruit-tree-b.png) |

## 08　客机缺少多种史莱姆动画

典型例子是招财猫史莱姆吃鸡后吐钱的动画消失。复现时对照双方看到的吃鸡、吐钱、特效和余额变化。与第 02 条分开记录，便于区分生物行为和售卖反馈。

## 09　「空牧场设施」菜单中左摇杆控制人物，无法选择设施

用手柄打开空地的「空牧场设施」界面，初始选中「牧栏」。拨动左摇杆，人物仍在场景里移动，选项没有切换到「园地」「鸡圈」等条目。预期左摇杆在菜单内切换选项，退出后再控制人物。截图中右侧同时显示「获得地图数据！」提示，复现时对比有无提示两种情况。

两个界面都会要求暂停。原联机模组恢复世界时间后，原版输入管理器也跟着退出了菜单模式。04 包让输入管理器在窗口关闭前保持菜单模式。

[查看手柄界面原图（第 2 天 19:08）](Documentation/images/2026-12-20/empty-plot-controller.png)

![空牧场设施界面，当前选中牧栏，右侧显示获得地图数据](Documentation/images/2026-12-20/empty-plot-controller.png)

## 10　饥饿史莱姆只对房主生效，面部表情也有差异

玩家原话「饥饿史莱姆只对主机生效，包括展示面相也是」。把行为和画面分开核对。让两人同时看同一只史莱姆，轮流靠近、远离和投喂，记录它对谁有反应、是否进食，以及两边看到的脸是否同时变化。区分普通饥饿、极度饥饿和凶暴状态，暂不把玩家描述限定为其中一种。关联第 08 条。

## 11　新史莱姆的刷新只跟随房主

玩家观察到新史莱姆跟着房主刷新。优先在同一地图组内分头探索，区分房主端没有生成、房主已经生成但客机没看到、以及已有史莱姆进入显示范围三种情况。与跨地图组时暂停同步的问题分开记录。

**第二阶段实测。** [初次测试](../playtest/spawns-20261220-162813-393/test.log)发现客机和距房主约 130 米的刷新点均为第 0 层，游戏设置忽略这一层之间的碰撞。仅调整进入回调中的身份判断无法触发刷新。现在房主在区域唤醒后查询客机身体范围内的史莱姆刷新点，首次进入时只向该点的原版处理函数提供玩家碰撞体。没有改全局碰撞设置或当前玩家。

[复测](../playtest/spawns-20261220-163115-998/test.log)在独立测试档中模拟客机，单个原版刷新点的触发概率临时设为 100%，基础数量设为 1。这些设置只在测试代码中生效。房主保持原位，新生成的粉红史莱姆 608 出现在客机快照中。验证了冷却共享、原地不重复、离开重进、过期位置和不同地图组排除、清理权重变化。仍待两台电脑按原版随机概率游玩，未覆盖所有地形和稀有刷新。

## 12　两人任务进度不同步

原先的 [ProgressSet](Players/RanchWorldSync.cs) 只同步部分进度计数。04 包补了完整交易所委托以及开枪者的售卖教程回调。实玩时还要确认具体是哪类任务，在同一委托中轮流交付，并观察重连和跨天换单。

## 13　客机看到史莱姆和物品刚生成就消失

**玩家反馈为最高优先级。** 两端原本都会生成本地对象。客机每隔 0.16 秒扫描自己周围 50 米并隐藏本地副本，走远后又恢复。这样可能先看到客机自行生成的一批，再看到房主发来的另一批。第二阶段只验证了远处生成和第一份快照。本轮把验证延伸到持续存在、拾取、移除和恢复。未直接取得玩家实玩时的逐帧记录，不能断定所有消失都由同一原因导致。

- [GuestWorld](Players/GuestWorld.cs) 在同一地图组内接管客机的本地生成和显示。野外种群、史莱姆与动物触发点、已支持的作物刷新交由房主。开始时按区域登记一次，之后处理新启用且确实注册在本地世界里的对象。客机不再通过走出半径重新显示自己的副本。退出联机时解除接管。
- [EntityMirrors](Players/EntityMirrors.cs) 在收齐一轮房主清单后再决定新建、替换、删除。零散位置包只能更新已有对象。拾取确认优先，等房主清单确认移除后才解除对旧数据的过滤。暂时没有数据时保留画面，重新请求同步。
- [ReplicationWindow](Networking/Replication.cs) 按每位玩家分别记录范围，50 米内进入，已在列表的对象最远保留到 55 米。密集区域优先保留距离接近的已有对象。04 包每人的上限为 384 个对象，超量时远处对象可能不显示。

**测试记录**

- [独立测试档](../playtest/stay-20261220-202209-424/test.log) 里，模拟客机在约 130 米外触发刷新。连续 18 次采样均有同一只史莱姆和同一根胡萝卜，人工改变的大小均匹配。还验证了本地重复对象拦截、断流、恢复、乱序、拾取和删除。
- 两个本机 Unity 进程通过回环 UDP 同步。[房主](../playtest/lifepair-20261220-202630-658/host.log) 主动略去 142 个实体包中的 28 个，[客机](../playtest/lifepair-20261220-202630-658/guest.log) 连续 10.2 秒检测到同一只史莱姆和同一个变大变小的果实，拾取只入账一次。首次测试两个进程抢写 SRML 日志，错开结束时间后复测通过。
- [双进程采摘](../playtest/croppair-20261220-202721-831/guest.log) 主动略去 21 次请求中的 5 次，[房主](../playtest/croppair-20261220-202721-831/host.log) 确认成功拾取胡萝卜和饱饱果。
- 以上均为无窗口测试，检查对象活动状态和同步数据。待两台电脑通过 Steam 验证画面。优先在同一地图组分头走、往返同一路段、两人同时吸同一个物品。如果再消失，区分房主那边该对象是否仍在，以及客机靠近后能否吸取。

## 初次排查笔记（保留修复前的假设，第 10、11 条）

**优先查原版逻辑能否识别客机这个玩家。** [RanchSession.Tick](Players/RanchSession.cs) 会按同一地图组内的客机位置调用 [GuestRegions](Players/GuestRegions.cs)，让附近区域保持运行，并按客机位置发送实体。区域在运行，里面的刷新点和史莱姆仍可能只认房主。

- **部分刷新点有明确的玩家检查。** 原版 `SpawnerTrigger.OnTriggerEnter` 从碰撞体自身或父级找 `Identifiable`，要求其为 `Identifiable.Id.PLAYER`，另有冷却和概率条件。[RemoteAvatar](Players/RemoteAvatar.cs) 的根对象由 [Contact.Rancher](Players/GuestRegions.cs) 添加碰撞体和 `RemoteBody`，这条创建路径中没看到对应的玩家标识。普通区域定时刷新另走 `CellDirector.UpdateToTime`，也受休眠和现有数量影响，不能由一个触发点推断所有刷新方式。
- **行为与表情有不同的检查路径。** 原版 `GotoPlayer.GetSearchIds` 查找玩家标识，`GlareAtPlayer` 会读取当前场景玩家。它们是有关玩家识别的线索，具体是哪种史莱姆行为仍需复现。[EntityMirrors.BuildSnapshot](Players/EntityMirrors.cs) 已发送表情编号，`Hungry`（16）和 `Starving`（19）都在 [EntityFrame](Networking/EntityFrame.cs) 接收范围内。还要对照房主实际表情、客机收到的编号和 [SlimeReplicaRig.SetExpression](Players/SlimeReplicaRig.cs) 最终显示的脸。

**下次优先做同一地图组的对照测试。** 房主留在牧场，客机单独进入刷新点。先记录房主端该区域是否活跃、触发器识别到谁、有没有创建新实体，再让房主走到同一位置作对照。用同一测试档起点重复几轮，排除冷却、概率和数量上限的影响。若房主端已经生成，再查客机收到的实体列表。以上为静态线索，尚未实机确认共同原因。

## 源码排查线索

以下均为静态阅读结果，尚未在游戏内验证原因。

| 编号 | 下次从哪里查 |
|---|---|
| 03、09 | [LobbyPanel.SetVisible](UI/LobbyPanel.cs) 处理 F8 面板的输入模式。[GameplayMenus](UI/GameplayMenus.cs) 处理地图和交互提示，[SharedProgress.KeepTime](Players/SharedProgress.cs) 让联机时钟继续运行。对照原生窗口的焦点、交互键和 [SyncGuestInput](SaveSystem/MultiplayerProfile.cs) 的吸枪输入。 |
| 04 | [GuestUnlockMap](Players/RanchSession.cs) → [RequestMapUnlock](Players/RanchWorldSync.cs) → [ApplyTeam](Players/SharedProgress.cs)。已看到地图列表更新，需另查场景数据点的状态和提示刷新。 |
| 05、06 | [EntityMirrors.FindPullTargets](Players/EntityMirrors.cs) 在普通目标无法入包时跳过该目标，大型目标另走持握逻辑。[RanchSession.Tick](Players/RanchSession.cs) 在松开吸取键时调用 `EndLocalHold` 并发送 `DropHeld`。 |
| 07 | [EntityMirrors.CanHarvest](Players/EntityMirrors.cs) 判断成熟和可采摘性。[EntityState](Networking/EntityFrame.cs) 已同步大小和能否拉动，应同时检查野外果树和牧场园地。 |
| 02、08 | [ApplyBalance](Players/RanchSession.cs) 负责余额和市场价格，[WorldMessage](Networking/WorldFrame.cs) 与 [EntityState](Networking/EntityFrame.cs) 可用于核对售卖事件、史莱姆表情和动作是否传给客机。 |
