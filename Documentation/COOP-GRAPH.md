# 一代 Steam 双人联机知识图谱（`srmp/38`，早期记录保留原版本号）

> 26 / 26b 批 **洞穴 `SABER_ROCK_LARGO` (`E21`) + 独立焦油转化 (`E09`) 验证**：
> - **26**（`Grotto26PairProbe.cs`，`-srmp-26-grotto-pair`，**45s PASS**）：同进程 7 阶段 + 独立 `E09` 对照（`PINK_PLORT` → `EatAndTransform`，`tarr=0->1`）。
> - **26b**（`Grotto26bReloadPairProbe.cs`，`-srmp-26b-grotto-reload`，**两轮四进程全 Exit=0**）：精确锁定 `plot0713110432`（`cellRanch_Grotto@(227.5,12.2,-144.7)`，`[515,516,517,518]`，未混入 E09），证实双离释放 `GuestRegions` 后真进入 `Hibernated=True Proxied=True rootActive=False`、远离态过夜 `32742->108049` 仍 `4/4`、落盘退出后**全新 `host2` 冷读档**（零重建栏/零补刷）保持 `CORRAL+WALLS` 与 `4/4` 同 ID 同品种、`liveTarr=0`，**全新 `guest2`** 实连收基线镜像+品种 `4/4 SABER_ROCK_LARGO`。
> - **26c**（初版，已由 26d 补正）：存在 `FastForwardTo` 仅推进 `7.2h` 与 `solo2` 未等 `Start()` 即浇水触发 `SetSterilized` NRE 两处测试缺口。
> - **26d**（[SlimeRancher-Duo-26d-Ecology.zip](../../SlimeRancher-Duo-26d-Ecology.zip)，`srmp/35`）：**生产实修** `SharedEcology.cs:AfterHostSlimeTransform(SlimeEat __instance, SlimeDiet.EatMapEntry __1)`（改读 `__1.becomesId`，与 `RanchEffects.TransformFX` 严格解耦不双播）；`Test.ps1` 全 PASS；三组对照全 **Exit=0 PASS**（`solo` `37791->124191 (24.00h)`、`together` `33696->120096 (24.00h)` `ecoSeq=2`、`guestalone` `33722->120122 (24.00h)` `ecoSeq=2`），三组水击均 `hits=3 destroyed=True` 且双端对齐，未复现联机倍增或客机独处只增不减。
> - **26e**（[SlimeRancher-Duo-26e-Transform.zip](../../SlimeRancher-Duo-26e-Transform.zip)，`srmp/35`）：**实锤并修复** `SharedEcology.cs:236` 原调 `GetComponent<SlimeFaceAnimator>()` 在客机镜像（脚本已剥离）上恒为 `null`；新增纯表情无音效 `EntityMirrors.FaceCue(id, ChompOpen)`。保留首轮失败日志（`v26e-20261229-083959-742`），修订补测 [v26e-pass-20261229-084505-151](../../playtest/v26e-pass-20261229-084505-151/pair-guest.log) **双端 `Exit=0` PASS**。
> - **27**（[SlimeRancher-Duo-27-Crops.zip](../../SlimeRancher-Duo-27-Crops.zip)，`srmp/36`）：初修 `C29` 古代遗迹 `PhaseSite` 同步（`5/8` 错位 → `8/8`），保留初测 NRE 记录（`v27-final` 因 `TestHostScene=true`）。
> - **27b**（[SlimeRancher-Duo-27b-Crops.zip](../../SlimeRancher-Duo-27b-Crops.zip)，`srmp/36`）：`ApplyPhaseSite` 幂等加固；真开 `GuestWorld` + `ReceiveHostState`，`v27b-clear` **`hostExit=0 guestExit=0` 零 NRE**（`tag=0/2/1` 全 `8/8`、`LEMON_FRUIT`/`POGO_FRUIT` 成熟实吸双端 `0->1`）。
> - **27c**（保留，已被 `28b` 取代：[SlimeRancher-Duo-27c-Crops.zip](../../SlimeRancher-Duo-27c-Crops.zip)，**`srmp/36`**）：实修 `SendPhaseSites` 不再在 15s 周期刷新时发 `State=2`（`clearSentOnRefresh=0 msgs=16`），客机 `PhaseableObject InstanceID` 全程 **`-183708 == -183708`** 零闪烁；真实 `Phase()` 切换后 `8/8`。
> - **27d**（沿用 `27c-Crops.zip`，纯验证零改生产）：[v27d-pass](../../playtest/v27d-pass-20261229-093527-346/pair-host.log) **`hostExit=0 guestExit=0` 零 NRE**：主客共享同一活跃遗迹野树 `phaseSite0497708842`（`dist=0.00`、`hasRipeJoint=True`），`WorldFrame` `Release(POGO_FRUIT, seq=10)` 并重放（不双扣）→ 真实射出体 `723` 穿入 `LemonPhasor` 消耗 → 新增 `LEMON_FRUIT(724)` → 客机实吸消失，双端严格账本 `POGO=1 (-1), LEMON=1 (+1)`（边界：未覆盖客机按键、`WeaponVacuum.Expel` 选中与镜像瞄准）。
> - **28**（沿用 `27c-Crops.zip`，纯核查）：[visual28.log](../../playtest/v28-20261229-093848-016/visual28.log) **`exitCode=0`**：`15/15` 结晶与 `8/8` 存在预制体的箱子（`SPECIAL_EXCHANGE_CRATE` 为 `NULL`）均 `copiedPrefab>=1`、`copiedLive>=1`。
> - **28b**（保留，已被 `31` 取代：[SlimeRancher-Duo-28b-Visuals.zip](../../SlimeRancher-Duo-28b-Visuals.zip)，**`srmp/36`**）：实修 `EntityMirrors.cs:1066` 漏拷 `lightProbeUsage` 等 4 项属性与空 `SetPropertyBlock`（`CRATE_REEF_01` 从 `0.1805` 发绿修复为 **`0.0000`**）。保留原 `v28b-verified` 日志因裸 `Object.Instantiate` 产生的 `KeyNotFound`/`ActorRegistry` NRE。
> - **28c**（沿用 `28b-Visuals.zip`，纯验证零改生产）：[render28c.log](../../playtest/v28c-20261229-095114-420/render28c.log) **`KeyNotFound=0 ActorRegistryErr=0 NullRef=0 MissingMethod=0 AnyException=0 FAIL=0`**：`CRATE_REEF_01` 与 `CRATE_PARTY_01` 首轮及重建均 **`IoU=1.000 meanRgbDiff=0.0000`**；`PINK_PLORT` 首轮 `IoU=0.938 diff=0.0154` / 重建 `IoU=0.887 diff=0.0279`。
> - **29**（沿用 `28b-Visuals.zip`，**仅宿主物理校验**）：[v29-ok](../../playtest/v29-ok-20261229-100552-848/pair-host.log) 直接调宿主 `entities.Pull` 与 `HandleGuestPlotTake`，仅作宿主物理校验（由 29b 补完真客机输入链）。
> - **30**（沿用 `28b-Visuals.zip`，保留）：修复 `RanchControls.cs` 非测试分支短路顺序并将 `LobbyPanel.cs` `-srmp-29*` 移入 `#if SRMP_PAIR_TEST`；`Test.ps1` 全 PASS；非 `PairTest` DLL 与 `28b` `dist` DLL 仅差 44B（PE 时间戳/GUID/MVID）；同源双进程回归 `29b`、`27c`、`26e` 全 `hostExit=0 guestExit=0 HOST_EXC=0 GUEST_EXC=0`（`D:\Temp\v30-reg-20261229-103051-186`）；32 项中文验收表见 [FINAL-ACCEPTANCE-30.md](FINAL-ACCEPTANCE-30.md)。
> - **31**（保留，已被 `33` 取代：[SlimeRancher-Duo-31-Mochi.zip](../../SlimeRancher-Duo-31-Mochi.zip)，**`srmp/36`**）：修复 `F12/Z11` 莫西庄园客机真射 `QUICKSILVER_PLORT` 脱离 `tempGuestBags` 缺陷（最小实修 `GuestBag.TryAcceptReleaseSequence` + `SharedValley09b.ReleaseGuestValleyPlort` + `RanchSession` 路由）。注：`v31-first-fail` 实际包为 `CARROT_VEGGIE`，已由 31b 补正。
> - **31b**（沿用 `31-Mochi.zip`，纯测试无生产改动）：`D:\Temp\v31b-pass-20261229-110010-585` **`hostExit=0 guestExit=0` 39s 零异常**：① `legacy tempBag.Release(QUICKSILVER_PLORT)` 在 `slot0=10` 直返 `False`；② `slot0=9` 非零库存重放 `seq=1` 仍 `9→9`；③ 零手造 `Currency` 包，纯靠房主 `Tick(true)` 原生广播 `250→450 (+200, rx=2)`；④ 客机 `deliveryFxRecv=10/10`、`slot0: 10→0`、`HOME DEFAULT` 双端不变。
> - **32A/32B**（沿用 `31-Mochi.zip`，纯测试无生产改动）：`D:\Temp\v32ab-20261229-111357-756` 双项 **`hostExit=0 guestExit=0`**（`32a-clean` 错峰复跑 `D:\Temp\v33-20261229-111812-646\32a-clean` 零 `srml.log` 写锁）。
> - **33**（保留，已被 `34` 取代：[SlimeRancher-Duo-33-Final.zip](../../SlimeRancher-Duo-33-Final.zip)，**`srmp/37`**）：实修 `F12` `Effect.DeliveryReward=14`（`ExchangeDirector.TryAccept` 同步 `delta>0`、`CoopFrame` 上限 `13→14`、客机 `CreateCoinsPopup` + 防重放）；`Test.ps1` 全 PASS；`v33-final-20261229-112558-299` **`hostExit=0 guestExit=0 HOST_EXC=0 GUEST_EXC=0`**：`deliveryFxRecv=10`、`rewardFxRecv=1 (amount=200)`、`currency: 250→450`。
> - **34**（保留：[SlimeRancher-Duo-34-Market.zip](../../SlimeRancher-Duo-34-Market.zip)，**`srmp/37`**）：实修 **`P31`**（[SharedWorld09.cs](../Players/SharedWorld09.cs) `GuardGuestEconomyUpdate()` 拦截客机 `EconomyDirector.Update()`；`baseline6` 17 种全漂移 → `fixed1` `diffs=0`）。**`V05` 实际枪速未过**（仅验 `ScorePlort.accelerationInput.Factor` `1.75==1.75`）。
> - **35**（保留结果，未扩展）：`Market35VacSpeedPairProbe.cs`（`v35-run1-20261229-172502-145`）未检出 `ScorePlort` 进 `tracker`。
> - **36**（[SlimeRancher-Duo-36-Valley.zip](../../SlimeRancher-Duo-36-Valley.zip)，**`srmp/37`**）：实修 `SharedValley09b.GuardValleyGeneratorActivate` 中 `__instance.id` NRE 保护（收回 `IsGuestSoloValley`）；`#if SRMP_PAIR_TEST` 补离线 `HasConnectedPeers`/`PlayerName`。
> - **36c**（保留：[SlimeRancher-Duo-36c-Valley.zip](../../SlimeRancher-Duo-36c-Valley.zip)，**`srmp/37`**）：`ValleyAmmoSwapTrigger` 挂 `ActivateOnProgressRange(UNLOCK_VALLEY, min=1)`；保留 `28f` 补给半径并补即时完整 `Pose`。
> - **37 / 37b**（历史版本 [SlimeRancher-Duo-37b-Z35.zip](../../SlimeRancher-Duo-37b-Z35.zip)，**`srmp/38`**）：实修 **`Z35`**（取消房主整槽覆盖，改独立 `guestValleyPlorts` + `claimedQuicksilverActors` 支持负 `actorId`；自动收取归最近且 `<250` 有效玩家；新增独立 `ValleyOpPersonalPlort=6` 不碰 `WorldFrame.Inventory<=100` 与 `DEFAULT`；客机 `VALLEY→HOME` 自动恢复 `DEFAULT`）。旧共享探针 `24e/24f/31/31b` 失效。保留 `37b-r5` 失败记录。
> - **37c**（沿用 `37b-Z35.zip`，**生产零改动，不新打包**）：`Valley37cStrictZ35PairProbe`（`v37c-r8-20261229-183844-583`，39.0s **`hostExit=0 guestExit=0`**）证生产零漏发：原生 `InstantiateActor` 结晶自动分配（`514`→客机、`515`→房主、去重 `False`）；物理 `5+5` 交付（零手调 `TryAccept`）半程 `host=0 guest=5 prog=5/10 del=5 rew=0`、非零重放 `4→4`、最终 `slot0=0 cur=450 deliveryFx=10 rewardFx=1 (amt=200)`、`DEFAULT` 不变。注：换区重进≠断线重连，冷重启持久化未落盘。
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
| **V05** | 卖结晶不加速 | `Players/CoopEvents.cs` 的 `BeforeSale`、`AfterSale` 和 `PlaySale` | `CoopAction.Sale` 和 `WorldMessage.Currency` | 房主 `ScorePlort.OnTriggerEnter` 结算，客机 `OnTriggered()` 更新加速系数 | `Market48V05PairProbe` 的 8 发全部成交，实际间隔变短，双方余额相等 | 仅限本地双进程，动画与跨网手感待验 |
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
4. **已完成补充（第 38 批 `V40`）**：`SiloCatcher` 连续吸取卡顿已查明为 `HandleGuestPlotTake`/`AllowLocalConsume` 遮挡射线未忽略 `Identifiable`（且 `EntityMirrors.Pull` 未忽略 `SiloCatcher`）+ 客机固定 `0.14s` 未对齐原版 `VacAccelerationHelper.CreateOutput()`（`0.25f / Factor`），已修并通过 `v40-fixed1-20261229-185659-057`（`SlimeRancher-Duo-38-Silo.zip`，`srmp/38`）。
5. **已完成补充（第 39 批 `F38/F39`）**：① **F38** `BoomSlimeExplode.Update` 不存在，改 hook `BoomSlimeExplode.Explode` Postfix 并发 `Effect.Boom`（客机实建 `FX BoomSlimeBoom(Clone) ps=6`）；② **F39** 拆出无偏差连续 `Effect.Rad` 脉冲（`>=1f` + `FloorToInt` 保留小数余量，严格 `5/s`）与 `KeepGuestRadAbsorbing`（`+0.35s`），双端实证 `RadMeter` 与绿遮罩 `alpha=1.000` 及撤离清零（`v39-fixed5-20261229-191026-182`，`SlimeRancher-Duo-39-Fx.zip`，`srmp/38`）。
6. **已完成补充（第 40/40b 批 `F36/F37`）**：① **F36** `CoopRethinkTarrMusic` 仅在联机下让主客双端均按本地玩家坐标到各自活跃焦油 `32m`（`30+2`）判定驱动原版 `MusicDirector.SetTarrMode(bool)`，单机完全不动；`v40t-b40fixed-20261229-192620-772` 严格 PASS：主机 `F,F,T,T,F`、客机 `F,T,F,T,F`（`SlimeRancher-Duo-40b-Tarr.zip`，`srmp/38`）；② **F37** 复测 `FX waterSplat(Clone)` (`ps=6`) ×3 → `FX TarrSlimeDeath(Clone)` (`ps=13`)，白闪/绝育贴图与 `Transform` 待后续补测。
7. **已完成补充（第 41 批 `F41`）**：Gordo（非 Largo/爆炸史莱姆）复用 `DoorFrame(Feeding=true, State=255)` 零升协议，`GordoEat.WillStartBurst` Postfix 仅给在线 `75m` 内客机播 `"Strain"`→`2.0s`→`destroyFX` + 重着色→隐藏（不发奖），晚入/已爆仅 `HideGordo`；`v41-r2-20261229-193226-113` 真实野生 `gordoQuantum`/`gordoMosaic` 全 PASS（`SlimeRancher-Duo-41-Gordo.zip`，`srmp/38`）。
8. **已完成补充（第 42/42b 批 `P42`）**：`MultiplayerProfile.cs` 新增 `FileStorageProvider.ToPath` Prefix，将 `slimerancher.prf`/`slimerancher.cfg` 固定在隔离根目录，`*.sav` 仍隔离在 `guest\<guid>\`（`p42-r1-20261229-193938-981`，`SlimeRancher-Duo-42-Settings.zip`，`srmp/38`）。**42b 边界**：旧 `p42-r1` 曾写入真实 `PlayerPrefs`，不计 F8 实证；已移除 `Profile42SettingsProbe.cs` 全部 `PlayerPrefs`/`LobbyLocale.Save` 调用，F8 仅做静态审查（独立于 `FileStorageProvider`）。
9. **已完成终验（第 43 批 `Z35`）**：三进程真断线重连 **`v43-r2-20261229-194819-335`**（`hostExit=0 g1Exit=0 g2Exit=0`）：单颗真实水银（`id1=504` 正数；订正：旧 `24e` 负数系 `gameObject.GetInstanceID()` 而非联网 ID）主动竞争 vs `QuicksilverPlortCollector.timer` 严格 `==1`；`guest1` 退出→同一房主真 `ForgetPeer(2UL)` 保留个人账 `3`（`otherId=999` 为 `0`）→全新 `guest2` 进程同 ID 发 `Ready` 恢复 `seq=4 -> slot0=3`，`HOME DEFAULT` 零串混。
10. **已完成补充（第 44 批 `F37`）**：`EntityMirrors.Mirror.ApplyTarrWaterHit` + `Mirror.Render` 对齐原版 `TarrSterilizeOnWater`（克隆材质、按 `ColorRampPropertyId` 切 `sterileRampTex`、`_HitFlash=1.0f` 按 `2.0/s` 衰减）；隐藏 `-force-d3d11` **`v44e-20261229-195753-235`**（`hostExit=0 guestExit=0`）验通 `ster=False->True`、`flash=1.00->0.00->1.00`、`mat=True`（`cnt=6`）、`waterSplat×3 -> TarrSlimeDeath`（`SlimeRancher-Duo-44-TarrFx.zip`，`srmp/38`）。`d3d11 zero-size buffer` 警告双端各 `471` 条（离屏固有）。
11. **收尾核验（第 45 批 `V05`/`P31`）**：`v45-r4-20261229-200742-043`（`hostExit=0 guestExit=0`，生产零改动）：`P31` 实读 `MarketUI.amountMap -> PriceEntry.amountText`，跨日后双端 **17/17 实际显示文本逐项一致**（`PINK=14`, `ROCK=32`, `GOLD=416`）；`V05` 诚实标为**未覆盖**（`inTracker=False saleRx=0`，仅 34 批已验 `Factor=1.75`）。
12. **最终落盘（第 46 批 `Z35`）**：SRML 独立字段 `guest_valley_plorts_v1`（不动 `guest_v1`）+ `CommitGuestValleyPlortsCache()`（记账点与 `Stop()` 前同步，回主菜单/换档清缓存）；`v46-r2-20261229-201350-693` 4 个全新独立 OS 进程全 `exit=0`（`125/42` 冷读回、真 `Stop()` 后归零存盘不复活、新档全 `0`；`SlimeRancher-Duo-46-Final.zip`，`srmp/38`）。
13. **原版设置页复测（第 47 批 `P42`）**：`Options47RealUiProbe.cs`（真 `PauseMenu.optionsUI` 预制体）实测 **`D:\Temp\o47-r2-20261229-202246-989`**（`same=0`/`reenter=0`，0 异常）：`GuestVacuumActive=true` 下 9 项非默认值（FOV/主/音/效/灵敏度/吸锁/冲刺/HUD/防晃）经同局 3 次打开与新进程冷重入均 `diff=` 零重置（`slimerancher.prf=102B` 落在隔离根）；未改生产、不重打包。缺口：分辨率/全屏/画质/键位重绑留待实机复核。
14. **市场连射（第 48 批 V05）**　客机用 `WeaponVacuum.tracker` 检测到 `ScorePlort` 后，`WeaponVacuum.Update` 才会将 `GetShootSpeedFactor` 用于发射。`v48-pair7-20261229-230244-073515` 模拟按住扳机，记录 8 次 `Expel`、8 次本地 `Sale`，加速峰值 1.91，停止后回到 1.00。房主 `Tick(true)` 另行广播余额，`Sale` 事件数本身不足以证明金币到账。
15. **同赛道（第 49 批 Z33、Z34）**　`Valley36cFullLoopPairProbe` 进图后定位在莫西庄园地面，等双方都在 `VALLEY` 再进入赛道。`UNLOCK_VALLEY` 控制 `ValleyAmmoSwapTrigger`，补给时上报 `Pose` 并由房主校验位置，客机 `AllowLocalExpel` 通过 `Release` 请求发射。`RanchSession.Tick` 处理 `VALLEY → HOME` 的背包恢复，测试直接传送后也需要持续运行。
16. **同赛道真输入链（第 50 批 Z11）**　`Valley50Z11PairProbe`（`-srmp-50-z11-pair`）在 49 的安全入场、自然切包、真实 `Tick` 同步与补给基础上，借 48 仅在 `WeaponVacuum.UpdateVacModeForInputs` 模拟按住扳机，经未改动 `WeaponVacuum.Update()` 连发 4 发 `VALLEY_AMMO_1`（`v50-z11-20261230-122604-010958`，`host=0 guest=0` 零异常）；房主逐发收 `RELEASE_RX #1–#4` 并与客机精确同步扣减（`30→26` / `invRx=5`），回牧场恢复 `DEFAULT`。生产零改动。
17. **客机主动吸水银结晶（第 51 批 Z35/Z11）**　原版 `QUICKSILVER_PLORT` 预制体支持主动吸（`vacSize=NORMAL`, `canCap=True`, `kin=False`）。`Valley51QsPullPairProbe`（`-srmp-51-qs-pull`，`v51-qspull-20261230-123025-622967`）复用 49/50 安全入场与 29b `SmokeInput`：房主距 `1.71m` 不吸、客机 `3.32m` 走正式 `Tick→FindPullTargets→UDP Pull`（`5/5`）于原生到期前（`33118.04 < 33258.53`）吸走 `actorId=514`，实体与镜像消失，客机 `0→1`、房主 `0→0`；跨过到期点（`33263.00`）无双计。生产零改动。
18. **同赛道槽 2 强化弹药（第 52 批 Z11）**　`qseg1697547952` 共 11 个真实补给站（5 个槽 1 `AMMO_1×30` + 6 个槽 2 等权重随机 `AMMO_2/3/4×3`）。`Valley52Slot2PairProbe`（`-srmp-52-slot2-pair`，`v52-slot2-20261230-123616-456459`）实证：保有 `a1=30` 下依次 `AMMO_4:3 → AMMO_3:3(a4=0) → AMMO_4:3(a3=0) → AMMO_4:3(上限3)`；经 `WeaponVacuum.Update()` 实发 `AMMO_4`（`3→2`）与槽 1 `AMMO_1`（`30→29`），双端个人账一致，回牧场 `0.02s` 恢复 `DEFAULT`。生产零改动。
19. **双向死亡隔离、对称修复与 `connEpoch`（第 53/53b/53c/53d/53e/53f 批）**　**53b/53c** 对齐原版 `VALLEY` 掉海清空规则（`def=0 val=[0,0,0]`）并消除 `guestValleyPlorts` 回弹。**53d/53e** 协议升 **`srmp/39`**：`Baseline` 下发每连接独立非零 `connEpoch`（`WorldFrame.Sequence`），`Knockout`/`Cleared` 用 `CoopFrame.Actor` 携带并先校验再改序号/库存；真 4 进程 `v53d-crossproc-20261230-131835-122524` 验通双向拦截与新连接首死清 `0`，交付 `SlimeRancher-Duo-53e-Epoch.zip`。**53f** `v53f-boundary-20261230-132814-150062`（`host=0 guest=0`）收尾验通旧 `Baseline`/`Cleared` 防回退、切区/刷新代号稳定、首包延迟前死亡不发 `epoch=0` 且放行后 `koRx=1` 精确清一次、以及 `LobbyProtocol.IsCompatible` `38/39` 互拒。
20. **真空柱扫荡对照与收尾（第 54–54e 批 V26）**　`54b`（`yaw=30°`）6 轮原版 `7/6/7/6/7/6`、客机 `7/8/8/8/8/8`；`54c`（`yaw=90°`，`0/~118/~216ms RTT`）全 `5–6/8` 守恒；`54d/54e` 三路同站位对照（`v54d-trace-20261230-134724-424175` / `v54e-vanilla-20261230-134950-112502`）：无遮挡 `yaw=30°` 原版 `7/8`｜客机直通 `8/8`（`vacPullsLeft=0`）；同木栏 `woodRailCorner01 (3)` `yaw=90°` 原版 `6/8`（漏 2）｜客机直通 `5/8`（漏 3，`occ==rx`, `leftInPull=False`）｜零延迟队列 `6/5/5/5`。原版同样被木栏拦截，不放行 L0，生产零改动，本项收尾。
21. **精炼炉与真实泵机特效、掉落同步及吸取守恒（第 55/55b/55c/55d 批 F19/F22）**　复用 `Effects55RefineryExtractorProbe`（`-srmp-55-fx`）：**55A**（`F19`）非炼金原料拒收，合法 `PINK_PLORT` 客机真实创建 `FX Stars`（`posErr=0.00m`），重放不误播。**55b**（`141557-581602`）确认 `EXTRACTOR_PUMP_NOVICE` 动画推进，但实验室 `site0090647357` 仅 `2/6` 镜像。**55c**（`v55-fx-20261230-142144-097186`，`host=0 guest=0`）农场三泵实证 **`6/6` 存活、`wireIds=6/6 mirrorsNow=6/6 dup=0`**、`animA` 推进且 `animB` 不动、`SmokeInput` 吸取 **`bagDelta=6 invDelta=6 groundRem=0`** 守恒、泵 C 房主对照 `5==5==5`。**55d** 回 `site0090647357` 联机（`142627-085331`）与单机对照（`v55d-vlab-20261230-142938-169207`，`active=null hib=False rc=0`）在**相同测试场景**均复现 **`spawned=7 destroyed=7`**：`id=540` 在 `0.51s` 内位移近 `90m`（`(206.21, 15.84, -291.68) → (268.01, 14.07, -354.83)`）并坠海触发 `KillOnTrigger.OnTriggerEnter`；仅凭 `active=null` 不足以断言纯原版物理根因（仍可能有探针/坐标影响）。生产零改动，沿用 `53e-Epoch.zip` 收尾。
22. **同赛道同一局端到端与交付/退场修复（第 56/56b 批 Z11/Z35/F12，`56b srmp/39`）**　**56**（`v56-valley-20261230-144230-765191`）验证同局开赛、补给 `30`、模拟扳机打原生水银史莱姆掉结晶、主动吸取记个人账、过检查点双端时钟同步延长（`H:2599.76→4191.92s`, `G:2562.79→4191.24s`）、自然 `69.9s` 进 `COOLDOWN`。**56b** 实修两处生产缺陷：① `RanchEffects.cs` `Effect.DeliveryReward` 改逐 `peerId` 全局下发（跳过 `75m` 距离过滤）；② `RanchSession.cs` 将 `VALLEY→HOME` 恢复 `DEFAULT` 移出 `!host` 分支（清镜像/丢基准仍仅限客机）。`v56-valley-20261230-150345-989472`（`host=0 guest=0`）实证客机射 `id=520` 命中 `triggerDeposit`、`prog=9→10/10`、`curr=250→450(+200)`、`rewardFx=1 rewardAmt=200`、双方经真 `TeleportSource(HOME)` 均恢复 `DEFAULT` 且普通包隔离完好（房主 `PINK_PLORT=3`、客机 `ROCK_PLORT=4`）。回归 `Test.ps1`、死亡隔离、冷读 4 进程全过，交付 `SlimeRancher-Duo-56b-Valley.zip`（`srmp/39`）。
