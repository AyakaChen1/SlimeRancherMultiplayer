# 一代 Steam 双人联机知识图谱（24f 真实迅捷峡谷双向扣减与防重版 · `srmp/35` · 基于 08 基线 `d68b9d3`）

> 24f 批真实 `VALLEY` `QUICKSILVER_PLORT` 交付与双向扣减防重（`Z11`）：查明原版交付对象为 `ExchangeAcceptor` + `ExchangeDirector.TryAccept(MOCHI_RECUR)`（非普通市场），当前构建门槛为 `10`（类默认 `5`）。实修 `SharedValley09b.cs` 允许 `hostTotal=0` 并双向对齐 `NIMBLE_VALLEY` 槽 `0` + 新增 `SyncHostValleyPlortLedger`。双进程 `Valley24fDeliveryPair` **37s PASS**（`9->10->0` 双向同步、拒旧包重放 `seq=1`、客机重复 `TryAccept` 被拦、退 `HOME` 再进 `VALLEY` 保持 `0`）；仍待实机验证莫西庄园场景 `Awarder` 发奖胶囊与非无头画面/音效/Steam。最新推荐包：[SlimeRancher-Duo-24f-Valley.zip](../../SlimeRancher-Duo-24f-Valley.zip)（`srmp/35`）。
> 09–18 状态汇总：**18 实修** F22（`Extractor.SpawnItem` → `Effect.ExtractorEject`）、F19（`SiloCatcher(REFINERY)` → `Effect.RefineryStore`）；**15b/15c/16 实修** F03 / F17 / F32（非致死 `TarrWater` 与致死 `TarrDissipate` 分离）/ Z30 / V01 / V02 / V24；**此前已修/验** P13 / P10 / P31 / Z23 / Z28 / Z11（组件级）/ V04 / V05 / V26 / C07 / C08 & C29。详见 [DUO-STATUS.md](DUO-STATUS.md)。

> 用途：面向后续小步增量修复与复核的静态索引。仅基于本地源码静态查证，**不宣称已复现任何实玩问题**。
> 标记：`已证事实` = 源码直接看到；`假设` = 由源码路径推断的可能根因；`未知` = 本轮未反编译或未核实。

## 总览架构

```mermaid
flowchart LR
    GuestUI["客机输入 / UI / 吸枪"] -->|"WorldFrame (Pull/Release/TakeLiquid/WaterSpray)"| HostSession["房主 RanchSession"]
    GuestUI -->|"CoopFrame (Order/Drone/Extractor/Depot/Decorizer/Toy)"| HostCoop["房主 CoopEvents / Shared*"]
    GuestUI -->|"WorldSyncFrame (Door/Pod/Switch/Map/PlotTake)"| HostWS["房主 RanchWorldSync"]
    HostSession -->|"EntityFrame 快照 / Remove"| GuestMirror["客机 EntityMirrors / CreateVisual"]
    HostSession -->|"WorldFrame (Balance/Inventory/WaterSpray/Tutorial)"| GuestLocal["客机 PlayerState / MarketUI / GuestWaterEffect"]
    HostCoop -->|"CoopFrame (Sale/Coins/Effect/EcologyEvent/Appearance)"| GuestFX["客机 RanchEffects / SharedEcology / SharedToys"]
    HostWS -->|"WorldSyncFrame (Switch/Slot/Oasis/Pedia/Mail/Plot)"| GuestWS["客机 RanchWorldSync (pending*)"]
```

## 编号索引表（6 组 32 项）

### V 真空枪（Vacuum）

| 编号 | 现象 | 文件与方法 | 消息 / 通道 | 房主权威 / 客机表现 | 现有测试覆盖 | 结论类型 |
|---|---|---|---|---|---|---|
| **V01** | 客机抓大型后房主看不到 | `Players/GuestLargoGrip.cs` (`TryPull`, `BeginHold`, `FixedUpdate`)、`Players/EntityMirrors.cs:542-578`、`Players/RemoteAvatar.cs:98` (`CreateRemoteVacCone`) | `WorldMessage.Pull` | 房主挂 `GuestLargoGrip` 调 `vac.hold()` 持有实体；`RemoteAvatar` 无独立的“正在握持某大型物体”光束状态同步 | `PairProbe` / `SystemsProbe` 有锁定基础测试，未核验房主侧第三人称抓持视觉 | `已证事实`（无握持光束同步字段）；`假设`（因此房主看不到客机抓持表现） |
| **V02** | 枪口特效残留且还能吸物 | `Players/RanchControls.cs:77` (`GateVacuum`)、`Players/RanchSession.cs:1077` (`AllowLocalConsume`) | `WorldMessage.Pull` | 仅当 `InputBlocked` 时 `GateVacuum` 关 `vacFX`；`AllowLocalConsume` 接管客机吸取并 `return false` | `SystemsProbe` 测菜单拦截与锁定 | `已证事实`（`GateVacuum` 条件局限）；`假设`（非阻断态退出吸取可能残留 `vacFX`） |
| **V04** | 收集器超距瞬入 | `Players/RanchSession.cs:1118-1135` (`AllowLocalConsume`, `TryTakeFromCatcher`) | `WorldSyncAction.RequestPlotTake` | 客机用 `Physics.RaycastAll(..., 5.5f, QueryTriggerInteraction.Collide)` 命中 `SiloCatcher` 即发包 | `EconomyProbe` / `DepotSnareE2E` 测存取，未测隔墙/超距边界 | `已证事实`（5.5m 射线穿过 trigger）；`假设`（可能绕过近距预期） |
| **V05** | 卖结晶不加速 | `Players/CoopEvents.cs:166-199` (`BeforeSale`, `AfterSale`, `PlaySale`) | `CoopAction.Sale` | 房主 `ScorePlort.OnTriggerEnter` 结算并播 `ExplosionFX` | `EconomyProbe` / `CoopPair` 测售卖与弹窗，未测吸枪加速物理 | `未知`（未反编译 `ScorePlort` 加速逻辑） |
| **V18** | 满仓无撞枪口 | `Players/RanchSession.cs:1077` (`AllowLocalConsume`)、`Players/EntityMirrors.cs:409` (`FindPullTargets`) | `WorldMessage.Pull` | 客机满包仍走拉动逻辑，未见撞击枪口反弹表现事件 | 未覆盖 | `假设`（客机镜像无撞枪口反弹反馈） |
| **V24** | 隔栏无吸力 | `Players/RanchSession.cs:1118`、`Players/EntityMirrors.cs:409` (`FindPullTargets`) | `WorldMessage.Pull` | 射线与目标筛选依赖碰撞层与 `QueryTriggerInteraction` | 未覆盖隔栏场景 | `未知`（需核对 `FindPullTargets` 遮挡层） |
| **V25** | 满仓不能从收集器吸出 | `Players/RanchSession.cs:1132-1135` (`TryTakeFromCatcher`) | `WorldSyncAction.RequestPlotTake` | 客机先判 `!scene.PlayerState.Ammo.CouldAddToSlot(itemId)` 即 `return false` | `DepotSnareE2E` 断言满包拒取（不扣仓） | `已证事实`（有意拦截防丢货）；若与原版“满包仍能拉出/弹出”不同属设计分歧 |
| **V26** | 无法扫荡 | `Players/RanchControls.cs:77`、`Players/EntityMirrors.cs:402` (`PullLimit = 3`) | `WorldMessage.Pull` | 客机 `EntityMirrors` 每次拉动最多 `PullLimit = 3` 个目标 | 未覆盖批量扫荡 | `已证事实`（`PullLimit = 3`）；`假设`（限制扫荡手感） |
| **V27** | 吸金史莱姆掉金结晶 | `Players/RanchEffects.cs:17` (`GoldSlimeProducePlorts.ProducePlort`)、`Players/EntityMirrors.cs:503` (`Pull`) | `CoopAction.Effect` (`Effect.Gold`) | 房主权威结算掉落，客机播放 `plortFX` | 未测“客机吸金史莱姆”单独用例 | `未知`（需核实 `GoldSlime` 原版与 `GuestLargoGrip` 触发条件） |

### E 实体（Entities）

| 编号 | 现象 | 文件与方法 | 消息 / 通道 | 房主权威 / 客机表现 | 现有测试覆盖 | 结论类型 |
|---|---|---|---|---|---|---|
| **E09** | 焦油异常多 | `Players/SharedEcology.cs`、`Players/GuestSpawns.cs`、`Players/EntityMirrors.cs` | `EntityFrame` / `CoopAction.EcologyEvent` | 房主推进刷怪与转化，客机屏蔽 `BeforeGuestEcologySim` | `Ecology08` 为单进程事件校验，未做长时间野外生态数量统计 | `未知`（需排查野外昼夜刷怪与 `GuestRegions` 激活数量） |
| **E14** | 粉红结晶绿立方体 | `Players/EntityMirrors.cs:910-920` (`CreateVisual`, `CopyRenderers`) | `EntityFrame` | 当 `CopyRenderers` 返回 `0`（`visible == 0`）时创建 `PrimitiveType.Cube`（结晶）或 `Sphere` 的 `"SRMP 3D placeholder"` 占位几何体 | 批量无头模式（`Application.isBatchMode`）跳过渲染复制，**测试无法发现此视觉回退** | `已证事实`（兜底立方体源码位置已证实）；`假设`（具体物种 `CopyRenderers` 返回 0 触发） |
| **E20** | 箱子错模 | `Players/EntityMirrors.cs:379` (`IsCrate`)、`858-920` (`CreateVisual`, `CopyRenderers`) | `EntityFrame` | 同 **E14**：非动物/史莱姆走 `prefab` 的 `CopyRenderers`，失败或无子渲染器则落入占位几何体 | 同 E14，`batchmode` 盲区 | `已证事实`（共享 `CreateVisual` 路径）；`假设`（箱子 `prefab` 模型选取或层级错） |
| **E21** | 洞穴岩石剑齿虎大型消失 | `Players/EntityMirrors.cs:639` (`BuildSnapshot`)、`Players/SharedZoneControl.cs` (`UpdatePeerInterestRegions`)、`Players/GuestRegions.cs` | `EntityFrame` | 房主按客机兴趣区与 `BuildSnapshot` 裁剪上限下发快照，未命中则客机移除镜像 | `Zone08-C3` 仅测 1 个 `HOME` 远方 `PINK_SLIME`，未测洞穴/荒野多大型拥挤裁剪 | `假设`（可能因兴趣区未命中、快照容量/优先级裁剪或区域卸载） |

### C 生态（Crop / World Ecology）

| 编号 | 现象 | 文件与方法 | 消息 / 通道 | 房主权威 / 客机表现 | 现有测试覆盖 | 结论类型 |
|---|---|---|---|---|---|---|
| **C06** | 库卡多巴悬空 | `Players/EntityMirrors.cs:324` (`CanHarvest`)、`691` (`ResourceCycle`) | `EntityFrame` | 客机仅镜像位置与缩放，无物理重力 | 未覆盖荒野库卡多巴 | `未知`（需核实 `Kookadoba` 球/果在 `EntityMirrors` 的坐标源） |
| **C07** | 摘作物缺声效和特效 | `Players/EntityMirrors.cs:1192` (`Collect`)、`Players/RanchSession.cs:880` (`ApplyGuestCapture`) | `WorldMessage.Pull` / `Inventory` | 客机收到确认后调用 `mirrors.Collect` 移除镜像并 `TutorialDirector.OnVac`，无独立采摘粒子/音效转发 | `HarvestPair` 测数量与入包，未测声效/粒子 | `已证事实`（`ApplyGuestCapture` 未播独立采摘 FX）；`假设`（解释缺声效特效） |
| **C08** | 荒野缺核桃状物 | `Players/EntityMirrors.cs:393` (`Supports`)、`Players/GuestSpawns.cs` | `EntityFrame` | 受 `Supports(id)` 白名单与 `GuestRegions` 激活影响 | 未覆盖荒野采集物专项 | `未知`（需核实对应 `Identifiable.Id` 是否被 `Supports` 放行） |
| **C29** | 相位柠檬假成熟 | `Players/EntityMirrors.cs:324` (`CanHarvest`)、`691` | `EntityFrame` | `CanHarvest` 只看 `crop.vacuumableWhenRipe` / `ResourceCycle` 状态 | 未测相位柠檬虚实切换 | `未知`（需核实相位柠檬原版 `PhaseSite` 特殊状态机） |

### P 进度与经济（Progress / Economy）

| 编号 | 现象 | 文件与方法 | 消息 / 通道 | 房主权威 / 客机表现 | 现有测试覆盖 | 结论类型 |
|---|---|---|---|---|---|---|
| **P10** | 市场教程反复提示 | `Players/CoopEvents.cs:183` (`PlaySale`)、`Players/GuestTutorial.cs` (`ApplyGuestTutorial`) | `CoopAction.Sale` / `WorldMessage.TutorialCorral` | 仅当 `f.Actor == LocalPlayerId` 才在客机调 `TutorialDirector.OnPlortSold()`；`TutorialDirector` 进度未见单独持久化字段 | `EconomyProbe` 未测跨重连教程提示 | `已证事实`（仅 `Sale` 时局部推进，且无 `TutorialDirector` 单独同步）；`假设`（重连或未匹配 `Actor` 时反复提示） |
| **P13** | 重连开场过场重播 | `UI/LobbyPanel.cs:378`（仅判 `FindObjectOfType<IntroUI>() != null`）；`Players\*.cs` 零引用 `IntroUI`/`ShowIntro` | 无 | 未对客机重连屏蔽原版开场过场 `IntroUI` | 无头测试跳过开场 UI | `已证事实`（`Players\*.cs` 无 `IntroUI` 拦截或同步） |
| **P31** | 两端价格不同 | `Players/RanchSession.cs:85-134` (`Balance`, `ApplyBalance`)、`513-518` | `WorldMessage.Currency` | 房主仅在 `currency != lastCurrency` 或每 `nextCurrencyRefresh`（5s）发一次 `Balance`；未挂钩 `EconomyDirector` 价格刷新事件 | `EconomyProbe` 未断言双方 `MarketUI` 显示价格一致 | `已证事实`（无价格变更即时触发、无 `MarketUI` 价格双端断言）；`假设`（跨天/滞后窗口出现价格差） |

### Z 区域与机关（Zones / Puzzles）

| 编号 | 现象 | 文件与方法 | 消息 / 通道 | 房主权威 / 客机表现 | 现有测试覆盖 | 结论类型 |
|---|---|---|---|---|---|---|
| **Z11** | 迅捷峡谷赛跑不可玩 | `Players/SharedZoneControl.cs`、`Players/SharedTempAmmo.cs`、`Players/SharedAdventure.cs` (`GuardGuestGeneratorActivate`) | `ZoneState` | 客机 `QuicksilverEnergyGenerator.Activate` 被拦；原版 `RegionRegistry` 不支持 `HOME` 与 `VALLEY` 同时激活 | `TempAmmo08` 为单进程隔离测试，无真实峡谷双人赛跑 | `已证事实`（设计上保持隔离与客机拦截）；`假设`（导致赛跑流程不可由客机发起/完成） |
| **Z23** | 遗迹机关可动门没开 | `Players/RanchWorldSync.cs:487-500` (`ApplySwitch`)、`374` (`FlushMap`)、`Players/SharedDoors.cs` | `WorldSyncAction.SwitchState` / `DoorState` | 开关通过 `model.state = desired; model.NotifyParticipants();` 同步，未激活则入 `pendingSwitches` | `Adventure08` 为单进程模型测试，未测遗迹真实联动门场景 | `已证事实`（有 `pendingSwitches` 与 `NotifyParticipants`）；`假设`（门与开关未同时激活或未联动刷新） |
| **Z28** | 遗迹结晶槽不同步 | `Players/RanchWorldSync.cs:503-516` (`ApplySlot`)、`Players/SharedAdventure.cs` (`GuardGuestPuzzleSlotTrigger`) | `WorldSyncAction.PuzzleSlot` | 客机拦截本地 `PuzzleSlot.OnTriggerEnter`，等待房主 `PuzzleSlot` 同步入 `pendingSlots` | `Adventure08` 单进程验证拦截与 `ApplySlot` | `已证事实`（客机拦截 + 房主下发）；`假设`（未激活/切区丢序或 `NotifyParticipants` 时机问题） |
| **Z30** | 琉璃沙漠火雨有火柱没氛围与音乐切换 | `Players/SharedEcology.cs`、`Players/RanchWorldSync.cs` | 无专属火雨氛围/音乐消息 | 未检索到火雨氛围或音乐状态同步字段 | 未覆盖玻璃沙漠火雨 | `已证事实`（源码无火雨氛围/音乐同步）；`未知`（火柱来源是否为房主 FX 或本地天气） |

### F 表现与特效（FX / Feedback）

| 编号 | 现象 | 文件与方法 | 消息 / 通道 | 房主权威 / 客机表现 | 现有测试覆盖 | 结论类型 |
|---|---|---|---|---|---|---|
| **F03** | 爆炸无特效 | `Players/RanchTargets.cs` (`RouteExplosion`)、`Players/CoopEvents.cs` | `CoopAction.Burst` | 转发爆炸伤害/冲量，无单独爆炸粒子 FX 核验 | `SystemsProbe` 测受击伤害，不验粒子 | `假设`（客机仅处理受击/冲量，缺爆炸粒子表现） |
| **F12** | 峡谷交任务无金币特效 | `Players/RanchEffects.cs:19,63` (`ExchangeAcceptor.OnTriggerEnter` → `Effect.Delivery`) | `CoopAction.Effect` | `PlayEffect` 只播 `terminal.storeFX` 与音效，未见额外金币弹出特效 | `SpecialQuest08` 单进程测进度，无峡谷 FX 实测 | `已证事实`（`Effect.Delivery` 仅播 `storeFX`） |
| **F15** | 焦油转化动画（新生/转化） | `Players/RanchEffects.cs:15,49,95` (`SlimeEat.EatAndTransform` → `Effect.Transform`)、`Players/SharedEcology.cs` (`TarrTransform`) | `CoopAction.Effect` / `EcologyEvent` | 房主拦截 `SpawnAndPlayFX` 转发 `TransformFX` | `Ecology08` 单进程验证事件，无实际动画画面校验 | `已证事实`（有 `Effect.Transform` 与 `TarrTransform` 两条路径）；需与 **F32** 区分 |
| **F16** | 大型生成特效 | `Players/EntityMirrors.cs:858` (`CreateVisual`) | `EntityFrame` | 新镜像出现时直接创建，无专门生成粒子事件 | 无头模式不验粒子 | `假设`（无专门 `SpawnFX` 转发） |
| **F17** | 辐射值不显示 | `Players/SharedPlayerSafety.cs:157` (`ApplyRadExposureForGuest`) | `CoopAction.Bite` | 房主累积辐射阈值后只发 `CoopAction.Bite` 扣血，**不同步辐射 HUD 数值** | `PlayerSafety08` 测扣血与冷却，未测辐射 UI 条 | `已证事实`（源码仅转发 `Bite` 伤害，无辐射值字段同步） |
| **F19** | 精炼输入无动画 | `Players/RanchWorldSync.cs`、`Players/RanchEffects.cs` | 无专属精炼 FX | `InstallEffects` 未 patch `Refinery` / `SiloCatcher(REFINERY)` | 未覆盖 | `已证事实`（`RanchEffects.cs` 无精炼输入挂钩） |
| **F22** | 泵出货无动画 | `Players/SharedExtractors.cs` | `CoopAction.ExtractorState` | 只同步 `CyclesRemaining`/`ProducesRemaining`/`CycleEndTime`/`NextProduceTime` 与 `extracted` 动画，无单次 `ejectAnimId` 触发转发 | `ExtractorE2E` 验证房主 `SpawnItem` 计数与客机终态 | `已证事实`（`ExtractorState` 无单次弹出触发器） |
| **F32** | 客机给焦油怪浇水直接隐藏，缺动效（受击/消散） | `Players/GuestWaterEffect.cs`、`Players/RanchSession.cs:756,1177`、`Players/EntityMirrors.cs` | `WorldMessage.WaterSpray` / `EntityFrame` 移除 | 客机只播水滴溅射；房主端水命中焦油怪并销毁实体后，客机在下一帧 `EntityFrame` 快照中直接移除该镜像，**无“焦油受击/缩水/消散”专属事件**（与 **F15** 新生/转化完全不同） | 未覆盖焦油浇水动效 | `已证事实`（无焦油受击/消散专属同步消息）；`假设`（先销毁/快照移除导致直接隐藏） |

## 优先复查顺序（下轮开工建议）

1. **视觉与同步硬缺口（低风险高收益）**：**E14/E20**（查 `CopyRenderers` 为何返回 0 落入 `"SRMP 3D placeholder"`）、**P31**（`Balance` 在价格变化时即时下发 + 双端 `MarketUI` 断言）、**F17**（辐射值单独字段同步而非仅发 `Bite`）。
2. **体验与引导（独立小修）**：**P13**（联机重连跳过 `IntroUI`）、**P10**（`TutorialDirector` 市场教程完成态）、**F32**（补焦油受击/消散 FX，与 **F15** 转化分开）。
3. **复杂物理与跨区（需实机复现后定方案）**：**V01/V02/V04/V25/V26**、**Z11/Z23/Z28/Z30**、**E09/E21**。
