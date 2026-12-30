# 双人版验收总表（测试至第 56b 批，协议 `srmp/39`）

- **当前推荐 `SlimeRancher-Duo-56b-Valley.zip`**（`srmp/39`，修复 56b 两处生产问题）。两端请安装同一版本，**`srmp/38` 及更早版本无法与 `srmp/39` 混连**。
  - ZIP SHA-256 `C3C55237A53EB407AC524DD33911BB9FB93856C3D63E75C5EDBAE80B51FF5F44`（`2,006,766 bytes`）
  - EXE SHA-256 `0479FCBE357DDBEF9723DCD1C1735B646C7F7089DCCC9859D99C051E1A5D8A49`（`2,025,984 bytes`）
  - EXE 内嵌模组 DLL SHA-256 `E9040CDF24FF2BE82B530DF980D784B98F1AF8769BDC19A78EB0C25C588F1FA7`（`434,176 bytes`，`PROTO_SRMP39=True HAS_SRMP38=False LEAKS=[]`）
- 历史保留：`SlimeRancher-Duo-53e-Epoch.zip`（`srmp/39`）· ZIP `40282AF71D68C0FCEECD4C04868BF04B6E4678781989AEDED192BFF33DC8C0F6` · EXE `7CD8DABA2168F43DC059F749502A538C83CCBAB39C54C0F6A8436F3641CEB6C1` · DLL `34A1DF140385B2E451499BA88B08826D8368E8EBF63EF7CE14672595EB4593F3`
- **近期已保留历史包（`srmp/38`，不可与 `srmp/39` 混连）**：
  - `SlimeRancher-Duo-53c-DeathSym.zip` · ZIP `493ED9B5266D106FDFCADA5278FC13177A50BF01EDC9756BB5919EC90AA019A0` · EXE `4750552A736614B312F16778695E157433FB82E57DD017F32A46AD35B1363A8F` · DLL `CC7B9CD22A3060BD7C20E5EDC3745ECD4051E2F271E3A2BF453771371C620B28`
  - `SlimeRancher-Duo-53b-DeathIso.zip` · ZIP `699B6C1A70C8BBFF15B82FC04B9E1E32D941E6A1E5088EDD882A135B4CE47002` · EXE `DDED0AE29ADF533808E476B011A9159BAB10CE5BAAC888307721333DD1664A6D` · DLL `593A5F83B398E1729B9014365ED224AABF9FA82BA89C1434DE672C9F5C0E77F4`
  - `SlimeRancher-Duo-46-Final.zip` · ZIP `BF84548471674B60639FA539E4892742CA47D5DD8D885D07B03E53AC1C071F93` · EXE `B6A1287442ECC2FF1170F295308687176B2A81ADD781F9B94874A1BDBD8EBDBA` · DLL `A8AFE29DEC6C07D2CA71E65079048AD03E9C3461681FFF2E285F373AB3C740DE`
  - `SlimeRancher-Duo-41-Gordo.zip` · ZIP `78228BC14928959832575A90873D09A17B4A6FFB82AD9613DFE37C6CF48CA08C` · EXE `BDAF947752D142E20AB5DFBF6FD85650F10413CD6E96C252E9332BFC25CA683D` · DLL `F026C7C279D3ABB69F14915C0D37096FE1FB51D9E2597F8A8E5D29643FFE97DA`
  - `SlimeRancher-Duo-40b-Tarr.zip` · ZIP `7AAA1B5FDA44B64DC8D713826C05741E0BEA2895309F45C519B707DC39D3CB44` · EXE `C1F44E3385C0F4C1B7A4A8E51F2FFEEE7C2612E4E7B06FB23C889A22B69A7B65` · DLL `AEBEEA6CB3FCFA3ED6B331606298AD138DB09EF80453CB4A77DFB90DF1887F0D`
  - `SlimeRancher-Duo-39-Fx.zip` · ZIP `67163D0BDBF7C4FC37320B08B06342848240E6552B063EBD82E2F2EAC0DA86AF` · EXE `3BC68EAC8EE382A44FC1169D4BBFBA4E29D35C7A0FA01E0F1AEC149B35AB1809` · DLL `229F128CCF2DF980A13986C91CAD048D7AB9EDC3ADA912E511B896D9F74D6071`
  - `SlimeRancher-Duo-38-Silo.zip` · ZIP `83CDEC6BB8C32CC068470B02967B04F8F4F6C64F1A3A50FD60E812E8C49070A3` · EXE `FF1B41CBA4305FBB83BC05430154700EFB043A17B3FD5E81C1F63746E4F8C3F1` · DLL `6B1598BAC9F593964B4D2CD71EAAE31621714572696F574C82E23F9D6B7BB04F`
  - `SlimeRancher-Duo-37b-Z35.zip`（历史保留，已被 `38–42` 取代）· ZIP `81591C6E3E22FE351317CA9323DAABD059032B4A4E249B2313583498F50616CE` · EXE `DD89AB488090E9A044C60D29BBB94FC8BC7DC4E65E97513FCB56B9927B45FADA` · DLL `8CA810135EE526629C5B0408277FDA8F031A2135698C8981C942A1E322CAE61F`
  - **水银结晶归属**　谁先收走归谁，每人最多 250 颗。原版计时到期还未被收走时，优先分给附近最近且有空位的玩家。普通背包独立，交任务时全队共享进度和奖励。旧测试 `24e/24f/31/31b` 预期共享整个槽位，已不适用。旧日志中的负 `GetInstanceID()` 并非网络实体编号，`Pull` 和 `EntityFrame` 仍要求编号至少为 2。
  - **`Z35` 严格补证通过（`37c`）**：`v37c-r8-20261229-183844-583`（39.0s **`hostExit=0 guestExit=0`**，生产零改动不新打包）证 `37b-r5` 的 `FX=0` 仅系旧探针问题：原生 `InstantiateActor` 自动分配 `514`→客机/`515`→房主（去重）；物理 `5+5` 交付半程 `host=0 guest=5 prog=5/10 del=5 rew=0`、非零重放 `4→4`、最终 `cur=450 deliveryFx=10 rewardFx=1 (amt=200)`、`DEFAULT` 不变。断线重连和关档重开分别见第 43、46 批的 Z35 记录。
- **第 36c 批包记录**（`SlimeRancher-Duo-36c-Valley.zip`，保留，`srmp/37`）
  - ZIP SHA-256 `9682BDEC6949DD10A07877CFA8AEBADAE5674D87F04DE18333FBB9DB8627C378`
  - EXE SHA-256 `FACF2D95900ABE093506DB4C774D6794B43689BE3A93F49CA66FEFBE27E5040B`
  - EXE 内嵌模组 DLL SHA-256 `B8EB6FC3E9541C7E87F832DBA5DF308B34E89477FCE3F9D94572543BEF7391FF`（`PROTO_SRMP37=True LEAK_36C=False`）
- **第 36 批包记录**（`SlimeRancher-Duo-36-Valley.zip`，保留，`srmp/37`）
  - ZIP SHA-256 `E1AE6A15782C05D23E43B73E4F177861DA2E806241F76DC770F0F7BCD4B31A74`
  - EXE SHA-256 `2C676B372C83067C33E0499EFC1120A5C0E6FCACEF06DFF2FC48B97C687E2A5B`
  - EXE 内嵌模组 DLL SHA-256 `4C9D63E07FC3F7895C67F24284C83D4DFD4C57956B2ECC0DD9C1244669DEF916`（`PROTO_SRMP37=True LEAK_36=False`）
  - **第 36 批调查**　同赛道客机能同步位置和倒计时，早期测试未解锁莫西，进场时未切换弹药。已解锁条件下的复测见下方 Z11，个人结晶归属见 Z35。
- **第 34 批包记录**（`SlimeRancher-Duo-34-Market.zip`，保留，`srmp/37`）
  - ZIP SHA-256 `94250557B2FDA4600361B2B5250E3896A1658480F756B766F1D6D113DCE32CD8`
  - EXE SHA-256 `7896EA991EE4B7E3AC3D4CE0B211B98C0C943DA373498F92D690F5B01511EFFD`
  - EXE 内嵌模组 DLL SHA-256 `73FE61B92A407DDAAF9EC2FE149BF4611C865729920C4BD5F663773549FC9BCE`（`PROTO_SRMP37=True LEAK_34=False`）
  - **`P31` 已实修**：`GuardGuestEconomyUpdate()` 拦截客机 `EconomyDirector.Update()`，双进程跨天复测 `GUEST_LOCAL_MIDNIGHT_DRIFT diffs=0`、`FINAL_COMPARE diffs=0`（17/17 结晶价格与涨跌一致）。
  - **第 34 批 V05 的范围**　只测到了加速系数同步，站位未让真空枪检测到市场。第 48 批已补测实际发射间隔，见下表。
- **第 33 批历史记录**（`SlimeRancher-Duo-33-Final.zip`，保留）：
  - ZIP SHA-256 `1C6620866C5373F06AEB32B31F9419F69DBD2F233B44B71077434BF5BBA31C4E`
  - EXE SHA-256 `DBB0ADCECE2E2685B1677E587C71F7A3CD470484F45289D83DA1349F83A7D0A5`
  - EXE 内嵌模组 DLL SHA-256 `A8969E583CE1877359DC07C47969E852EED2BB733DF6CC66960117ECCE65EDEB`
  - 莫西交付双进程复测中，客机收到 10 次入货反馈和 1 次金额为 200 的奖励事件，两端余额均从 250 变为 450。金币弹字的实际画面与音效仍待双机实玩确认。
  - 遗迹实测覆盖一扇滑动门和一个辐射结晶槽，其他门和全部填槽后的解锁仍待验证。

## 历史基线（第 30 批，适用于 28b 安装包）

- **第 30 批源码核验**：
  - `Players/RanchControls.cs` `GuestVacHeld` 非测试分支已严格还原为 `28b` 原表达式与短路顺序（先 `!InputBlocked && (GuestLocked || ...)`），`SmokeInput` 仅 `#if SRMP_PAIR_TEST` 生效且有值时不先读 `SRInput.Actions.vac.IsPressed`。
  - `UI/LobbyPanel.cs` 中 `-srmp-29-vacuum-pair` / `-srmp-29b-vacuum-chain` 已移入 `#if SRMP_PAIR_TEST`。
  - `Test.ps1` 全 PASS；隔离目录重建非 `PairTest` DLL（`420,352B`）与 `28b` `dist` DLL 逐字节仅差 **44 字节**（PE `TimeDateStamp` 2B + 编译器生成 GUID 串 26B + `MVID` 16B），其余 **420,308B 完全一致**，测试入口零泄漏，故**不重复打包**。
- **第 30 批同源双进程回归**（`D:\Temp\v30-reg-20261229-103051-186`，三组均 `hostExit=0 guestExit=0`，`HOST_EXC=0 GUEST_EXC=0`）：
  - `29b-vacuum-chain`（36.8s）· `27c-phase-pair`（34.7s）· `26e-transform-pair`（37.3s）
- **测试副本 DLL 还原核验**：`FC1882CA80836391159FC94C6A17F3D78A5B609BED5734313D6A4EE8834198B3` (`MATCH=True`)。

> **诚实性边界**：无头 / 离线双进程**不能**替代真实 Steam 大厅/P2P 延迟、实际声音播放、枪口满包反弹视觉手感与全场景非无头目视体验。下表严格区分 `已修复`、`仅验证`、`未复现/待实玩`。

---

## 原始 32 项与追加实测

> [客机反馈与复查记录](PLAYTEST-GUEST-20261229.md)保留了后续 10 条实玩反馈。Z33、Z34 对应本表 Z11。有关收集器、爆炸、辐射与焦油怪的追加测试分别见 V40、F38、F39、F36 和 F37。

| 编号 | 问题简述 | 分类 | 关键证据（源码 / 日志） | 最短实机复核步骤 |
|---|---|---|---|---|
| **V01** | 客机抓大型后房主看不到 | 已修复（待画面） | 15c/16 补齐 `GuestLargoGrip` 同步与状态，单/双进程通过；无头未验第三人称光束观感 | 双人同场，客机吸住大型史莱姆，房主观察是否同步可见 |
| **V02** | 枪口特效残留且还能吸物 | 已修复（待画面） | 16 批 `SyncGuestInput` 加 `&& !GuestLocked` | 客机锁住大型史莱姆后再进/出菜单，观察吸枪锥形 FX 是否熄灭 |
| **V04** | 收集器超距瞬入 | 已修复 + 真链验证 | 20/21b 严格距离/遮挡 fail-closed；**29b/30** `AllowLocalConsume → TryTakeFromCatcher → RequestPlotTake` 双端 PASS | 站收集器前/超距外各按右键，确认超距拒取、近距正常出仓 |
| **V05** | 卖结晶不加速 | 第 48 批确认客机连射加速，未改生产逻辑 | 原版对照 `v48-vanilla2-20261229-224353-297` 和双进程 `v48-pair7-20261229-230244-073515` 各售出 8 颗。测试模拟按住扳机，实际由 `WeaponVacuum.Update` 决定发射时机。客机前三个间隔平均 0.228 秒，末三个平均 0.173 秒，8 颗每颗 10 金币，双方余额增量均为 80，库存归零。 | 跨电脑确认持续按住射击时的手感、枪身动画与音效。 |
| **V18** | 满仓无撞枪口 | 仅验证（**视觉待实玩**） | **29b/30** 真客机链证明满 4 格拉取悬停枪口（`4.62→0.82m`）、`pink==0`、松手掉落 `8.83→7.67`；**无头未验撞枪口反弹视觉动画与音效** | 客机装满 4 格不同物品持续吸粉红结晶，观察枪口悬停/反弹手感 |
| **V24** | 隔栏无吸力 | 已修复 + 真链验证 | 16 批改原版掩码 `-536887557`；**29b/30** 全层+触发器射线实锤穿过 **`corralBarrier(L29,S,d=1.16)`**，Layer 0 实墙仍拦截 | 在装墙牧栏外隔栏吸栏内结晶，应能吸入；隔石墙不可吸 |
| **V25** | 满仓不能从收集器吸出 | 已修复 + 真链验证 | 20/21b 改为允许物理出仓；**29b/30** `slot=1→0 spawnedWorldRocks=1`，满包不吞货 | 满包状态下对有货收集器右键，应弹出到地面且不扣丢 |
| **V26** | 无法扫荡 | **已收尾（54–54e 对照一致，生产零改动）** | **54b** `yaw=30°` 6 轮落地起扫：原版 `7/6/7/6/7/6`、客机 `7/8/8/8/8/8`。**54c/54d/54e** 三路同条件对照：① 无遮挡 `yaw=30°` 原版 `sw=5 ob=7 dr=7/8`（`v54e-vanilla-20261230-134950-112502`）、客机直通 `7/8/8`（`vacPullsLeft=0`）；② 同木栏 `woodRailCorner01 (3)` `yaw=90°` 原版 `sw=3 ob=5 dr=6/8`（漏 2 颗）、客机直通 `5/5/5`（漏 3 颗，`occ==rx`, `leftInPull=False`）、零延迟队列 `6/5/5/5`。**54c** `0/~118/~216ms RTT` 全 `5–6/8` 守恒。不放行 L0，不盲调参数，本项收尾。 | 54A `2/8` 原因未定；木栏边缘客机因枪口估计点差多挡 1 颗；高丢包/真实 Steam 跨网与史莱姆扫荡待实玩。 |
| **V27** | 吸金史莱姆掉金结晶 | 仅验证（未复现） | 反编译确认 `GoldSlimeProducePlorts` 为碰撞掉落；非无头未复现 | 野外遇金史莱姆时用蔬菜/碰撞触发掉落，核对双方可见 |
| **E09** | 焦油异常多 | 已修复钩子 + **未复现倍增** | **26d** 修正 `SharedEcology.AfterHostSlimeTransform` 签名；三组自然对照 + `24.00h` 休眠跳时全 PASS（未复现倍增/只增不减；仍未覆盖 24h 连续活跃实玩） | 双人野外长时间探索并过夜，观察焦油密度是否与单机接近 |
| **E14** | 粉红结晶绿立方体 | 已修复 + 离屏渲染验证（**待实玩**） | **24h** `canonical` 纳入 `IsPlort`；**28c** 离屏 D3D11 实证 `PINK_PLORT` 真粉红结晶（`IoU=0.938 diff=0.0154`）；**非无头实玩待终验** | 双人联机看地面与牧栏粉红结晶，确认无绿方块占位 |
| **E20** | 箱子错模 | 已修复 + 离屏渲染验证（**待实玩**） | **28b** 实修 `CopyRenderers` 漏拷 `lightProbeUsage` 等 4 属性与空 `PropertyBlock`；**28c** `CRATE_REEF_01`/`CRATE_PARTY_01` 首轮及重建均 **`IoU=1.000 diff=0.0000`**（`SPECIAL_EXCHANGE_CRATE` 原版为 `NULL`） | 珊瑚礁/派对区域观察箱子颜色，确认不发绿不缺失 |
| **E21** | 洞穴岩石剑齿虎大型消失 | **未复现（已闭环冷读档，待实玩）** | **26b** 两轮四进程全 `Exit=0`：真休眠（`rootActive=False`）→ 过夜 → 落盘 → 全新 `host2` 冷读档 → 全新 `guest2` 重连，`[515..518]` `4/4` 完整保留 | 洞穴牧栏养 `SABER_ROCK_LARGO`，双离过夜+存盘重开确认不丢 |
| **C06** | 库卡多巴悬空 | 已修复（待实玩） | **25** 实修 `SyncGuestKookadobaBed` 随果实开关草丛 `bed`，双进程 PASS | 进荒野采摘库卡多巴果，观察草丛是否随果消失 |
| **C07** | 摘作物缺声效和特效 | 已修复（**音频/视觉待实玩**） | 12 批补 `captureFX`、24h 去重重复特效；无头不验声画 | 客机摘取成熟果蔬，确认音效与粒子无缺失、无双播 |
| **C08** | 荒野缺核桃状物 | 仅验证（**已查明原版规则**） | **25b/25c/25d** 查明 `KOOKADOBA_BALL` 需访问荒野后睡觉跨 5:00 `ResetAuxItems()`；过夜刷 `8` 颗 → 破壳 `5` 果 → 实吸入包严格守恒 `4+1==5` | 首次进荒野后回牧场睡觉至次日 5:00 后再进荒野找泥球 |
| **C29** | 相位柠檬假成熟 | 已修复 + 第 30 批回归 | **27/27b/27c** 协议升至 `srmp/36` 修 `PhaseSite` 同步并消除 15s 清场闪烁；**27d** `POGO→LEMON` 换果守恒；**30 批 `27c` 回归 `hostExit=0 guestExit=0`**（`clearSentOnRefresh=0`, `8/8`）；遗迹实机按键射树待终验 | 去古代遗迹观察相位树虚实与主客一致，射饱和果换柠檬 |
| **P10** | 市场教程反复提示 | 已修复（待实玩） | 16/20 批同步与守卫已合入 | 客机重连后卖一次结晶，确认不再重复弹市场教学 |
| **P13** | 重连开场过场重播 | 已修复（待实玩） | 已对客机重连屏蔽 `IntroUI` 重复播放 | 客机断开重连同一存档，确认不重播开场动画 |
| **P31** | 两端价格不同 | **已修复 + 34/45 批跨天 `MarketUI` 显示文本实证** | **34** `GuardGuestEconomyUpdate()`；**45** `v45-r4-20261229-200742-043` 实读 `PriceEntry.amountText`，严格整数断言双端 **17/17 显示文本逐项一致**（`PINK=14`, `ROCK=32`, `GOLD=416`）；该轮 `inTracker=False saleRx=0`，另见第 48 批 V05 补测 | 跨天 0:00 后双端同时打开市场面板比对显示数字与涨跌，并连投 5+ 颗测射速手感 |
| **Z11** | 峡谷弹药/计分不同步 | **已修复（53e/56b `srmp/39`）** + **56/56b 同局端到端与交付退场全过** | **56**（`v56-valley-20261230-144230-765191`）验证同局开赛、槽 1 补给、模拟扳机打中原生水银史莱姆掉结晶、主动吸取记个人账、过检查点双端时钟同步延长（`H:2599.76→4191.92s`, `G:2562.79→4191.24s`）、自然 `69.9s` 进 `COOLDOWN`。**56b** 复用 [Valley56FullRunPairProbe.cs](../Tests/Valley56FullRunPairProbe.cs)（`v56-valley-20261230-150345-989472`，`host=0 guest=0` 零异常）实修两处生产缺陷：① [RanchEffects.cs](../Players/RanchEffects.cs) `Effect.DeliveryReward` 改为逐 `peerId` 全局下发（跳过 `75m` 距离过滤），客机距房主 `400m` 交货亦收到 `+200` 弹窗；② [RanchSession.cs](../Players/RanchSession.cs) 将 `VALLEY→HOME` 的 `DEFAULT` 恢复移出 `!host` 分支（清镜像/丢基准仍仅限客机）。客机以本局真打出的水银结晶正面射入 `triggerDeposit`（`id=520`）：`prog=9→10/10`、`curr=250→450(+200)`、`gvp=0`、`hostQs=0`，客机 `qs=1→0`、`delFx=1`、`rewardFx=1 rewardAmt=200`；经真 `TeleportSource(HOME)` 回家后房主 `NIMBLE_VALLEY→DEFAULT`（`PINK_PLORT=3`）、客机 `DEFAULT`（`ROCK_PLORT=4 qs=0`）。回归：`Test.ps1` (`3006 ms`)、死亡隔离 `v53-death-20261230-150543-516772`、冷读 4 进程 `v53b-save46-20261230-150659-530258` 全过。 | 定位用传送且任务基线设为合法 `9/10`；待双机通过真实 Steam 邀请用键鼠/手柄连贯体验（含音效与弹窗视觉）。 |
| **Z23** | 遗迹机关可动门没开 | 仅验证（**32A 严格端点对齐 PASS，待实玩**） | **32A** `v32ab-20261229-111357-756/32a-gate` 客机真 `Activate()` 往返 `UP→DOWN→UP`，双端各自等 `slide=1.000/0.000`，`BarrierDoor1` 终点 `(36.49,6.83,583.10)` / `(36.49,21.98,583.10)` 零误差对齐 | 古代遗迹客机按开关，双端确认同一扇滑动门同步升降并穿行 |
| **Z28** | 遗迹结晶槽不同步 | 仅验证（**32B 真投结晶 PASS，待画面**） | **32B** `v32ab-20261229-111357-756/32b-slot` 客机真 `AllowLocalExpel(RAD_PLORT)` 进房主 `PlortSwitch_rad.OnTriggerEnter`，双端 `bag=1→0`、`Activate Toggle: 0→1`、`FX RadLock: 0→1` (`act=0→2`) | 遗迹向结晶槽射入对应结晶，确认双端槽位同步亮起 |
| **Z30** | 琉璃沙漠火雨缺氛围/音乐 | 已修复（**视觉/音频待实玩**） | 15b 批已补同步；无头不验天气画面与 BGM 切换 | 进琉璃沙漠等火雨，确认双方氛围光影和音乐同步 |
| **F03** | 爆炸无特效 | 已修复（**视觉/音频待实玩**） | 15b 批已补爆炸 FX 转发 | 触发爆裂史莱姆爆炸，双方观察粒子和音效 |
| **F12** | 峡谷交任务无金币特效 | **已修复（`Effect.DeliveryReward=14`，视觉/音频待实玩）** | **33** `v33-final-20261229-112558-299` **`hostExit=0 guestExit=0 HOST_EXC=0 GUEST_EXC=0`**：客机 `deliveryFxRecv=10`、**`rewardFxRecv=1 (amount=200 seq=10)`**（调 `CreateCoinsPopup` + 防重放）、`currency: 250→450 (+200)`；协议升 `srmp/37` | 在莫西庄园客机亲手射入第 10 颗水银结晶，观察 `+200` 弹字与音效 |
| **F15** | 焦油转化动画 | 已修复 + 第 30 批回归（**视觉待实玩**） | **26e** `EntityMirrors.FaceCue`；**30 批 `26e` 回归 `hostExit=0 guestExit=0`**（零异常）；无头未验最终动画帧 | 野外喂异种结晶看大型变焦油，观察张嘴与转化特效 |
| **F16** | 大型生成特效 | 仅验证（已有 `FaceCue` 与 `TransformFX`，视觉待实玩） | 镜像路径已有 `FaceCue`（26e）与 `TransformFX` 转发；无头未验最终粒子帧 | 观察新生成大型史莱姆的出现观感 |
| **F17** | 辐射值不显示 | 已修复（**UI 待实玩**） | 15b/15c 批已补辐射 HUD 同步 | 客机靠近辐射史莱姆，观察辐射条是否上涨 |
| **F19** | 精炼输入无动画 | 已修复 + **55A 实测创建 `FX Stars` 通过**（待实玩音效） | **18** 批 `SiloCatcher(REFINERY) → Effect.RefineryStore(13)`。**55A** [Effects55RefineryExtractorProbe.cs](../Tests/Effects55RefineryExtractorProbe.cs)（`v55-fx-20261230-135555-574450` / `140107-988609`）：非炼金原料（`PINK_SLIME`）拒收（`refTx=0`）；合法 `PINK_PLORT` 房主 `refCount=0→1 refTx=1`，客机 `refFxRx=1`、**`spawnFxCalls=1 createdObj=True posErr=0.00m`**（真实创建 `FX Stars`）；重放旧包不误播（`count=1`）。 | 无声无头未实听音效；待双机实玩射入精炼炉观察粒子与声音。 |
| **F22** | 泵出货无动画 | 已修复 + **55b/55c/55d 收尾全通（实验室掉海系原版物理）** | **18** 批 `Extractor.SpawnItem → Effect.ExtractorEject(12)`。**55b**（`141557-581602`）确认 `EXTRACTOR_PUMP_NOVICE` 动画推进，但掉落镜像仅 **`2/6`**（实验室 `site0090647357`）。**55c**（`142144-097186`，`host=0 guest=0`）于农场实地面三泵 `A=site1012617072`、`B=site0983903313`（`9.8m`）、`C=site1670322427` 实证 `6/6` 存活、`wireIds=6/6`、`mirrorsNow=6/6 dup=0`、`animA` 推进且 `animB` 不动、主动吸取 **`bagDelta=6 invDelta=6 groundRem=0`** 守恒、泵 C 房主对照 `5==5==5`。**55d** 回原实验室 `site0090647357`：联机复测（`142627-085331`）`544..547` 出生 `@(206.18, 16.01, -291.65)` 后 `2.61s` 在 `(266..270, -10.0, -357)` 触发 `KillOnTrigger.OnTriggerEnter` 销毁（`alive=1/4`、`mirrorsNow=0/1`）；**单机对照**（`v55d-vlab-20261230-142938-169207`，`active=null GuestVacuumActive=false hib=False rc=0`）在**相同测试场景**同样复现 **`spawned=7 destroyed=7`**，`id=540` 在 `0.51s` 内位移近 `90m`（`(206.21, 15.84, -291.68) → (268.01, 14.07, -354.83)`，`vel=(1.19,-4.79,-1.67)`）后触发 `KillOnTrigger.OnTriggerEnter` 销毁。仅能说明相同测试场景单人亦复现，`active=null` 不足以断言纯原版物理根因（仍可能有探针/坐标影响）；55c 农场 `6/6` 有效，生产零改动。 | 无声无头未实听音效；实验室 `site0090647357` 弹射掉海原因待定（相同测试场景单人亦复现）。 |
| **F32** | 焦油浇水直接隐藏缺动效 | 已修复（**视觉/音频待实玩**） | 15b/15c 分离 `TarrWater` 与致死 `TarrDissipate(11)`；26d 验 `hits=3 destroyed=True` | 客机用水枪连击焦油 3 次，观察受击与消散动效 |
| **V40** | `SiloCatcher` 客机持续吸取断断续续 | **已修复 + 38 批双进程实证** | **38** 三处射线补齐忽略 `Identifiable`/`SiloCatcher`，`TryTakeFromCatcher` 接入原版 `VacAccelerationHelper.CreateOutput()`（`0.25f / Factor`）；`v40-fixed1-20261229-185659-057` `hostExit=0 guestExit=0`，原版 `avg=0.179` vs 客机喷出 `0.177`/入包 `0.175`（`otherDrop=0`, `rateDrop=0`, 守恒 `15/15`），C1-C5 全过，包 `SlimeRancher-Duo-38-Silo.zip` (`srmp/38`) | 双人联机对准装满结晶的收集器/筒仓长按右键连续吸取，验证流畅加速且满包不吞货、实墙仍遮挡 |
| **F38** | 爆炸史莱姆客机看不到爆炸但受伤 | **已修复 + 39 批双进程实证** | **39** 原 `BoomSlimeExplode.Update` 不存在，改 Postfix `Explode()` + `explodeFX` 兜底；`v39-fixed5-20261229-191026-182` `hostExit=0 guestExit=0`，真自爆 `health=150->114`、`boomRx=1`、客机实创 `FX BoomSlimeBoom(Clone) ps=6` | 客机站爆炸史莱姆旁观察爆炸粒子与受击扣血同步（**无声音/D3D11 离屏待实玩目视**） |
| **F39** | 辐射无进度条与绿色遮罩 | **已修复 + 39 批双进程实证** | **39** 拆出无偏差脉冲（`pulseAcc>=1f` + `FloorToInt` 保留小数）与 `KeepGuestRadAbsorbing`（`+0.35s`）；`v39-fixed5-20261229-191026-182` B1 主 `6.0`/客 `0`，B2 客 `radRx=8`/`currRad=8.0`/`meterActive=True`/`alpha=1.000`，B3 主 `11.0`/客 `13.0`，B4 撤离 `extra=0`/`alpha=0.000` | 客机靠近辐射史莱姆观察进度条与绿遮罩稳定亮起，离开后自然消退（**无双扣血**） |
| **F36** | 客机遇焦油无战斗音乐/房主误响 | **已修复 + 40b 批双端严格实证** | **40b** `CoopRethinkTarrMusic` 仅联机生效（单机不动），双端各自按本地玩家到活跃焦油 `32m` 判定驱动原版 `SetTarrMode`；`v40t-b40fixed-20261229-192620-772` `hostExit=0 guestExit=0`：主机 **`F,F,T,T,F`**、客机 **`F,T,F,T,F`**（无头不验实听） | 双人联机分别与共同靠近/击杀焦油怪，确认各自按距离进退原版战斗音乐且互不串台 |
| **F37** | 客机焦油动画不全 | 已验证浇水、受击和消散 | **44** 对齐原版 `TarrSterilizeOnWater`（克隆材质、按 `ColorRampPropertyId` 切 `sterileRampTex`、`_HitFlash=1.0f` 按 `2.0/s` 衰减，纯视觉零致死逻辑）；`v44e-20261229-195753-235` `hostExit=0 guestExit=0`：`ster=False->True`、`flash=1.00->0.00->1.00`、`mat=True`（`cnt=6`）、`waterSplat×3 -> TarrSlimeDeath`。离屏 D3D11 日志两端各有 471 条零尺寸缓冲区警告，未验收最终画面 | 客机用水枪击打并消灭焦油，确认绝育浅色贴图、受击白闪衰减与水花/消散粒子同步 |
| **F41** | 巨型史莱姆吃饱爆开动画客机不显示 | **已修复 + 41 批真实野生 Gordo 实证** | **41** 零升协议复用 `DoorFrame(Feeding,255)`，`WillStartBurst`→客机 `"Strain"`/`2.0s`/`FX Gordo Splat(Clone) ps=13`+重着色→隐藏（不调 `GiveRewards`）；晚入仅 `HideGordo`；`v41-r2-20261229-193226-113` `hostExit=0 guestExit=0`，真野生 `gordoQuantum` 全绿、`gordoMosaic` 晚入 `lateFx=0` | 双人联机喂饱一只巨型史莱姆，确认客机同步看到 2s 膨胀爆开与音效且不重复掉落奖励（**无头不验实听/终帧**） |
| **P42** | 客机打开原版设置页时初始化 | 已修复跨会话设置丢失，9 项复查通过 | **42** `.prf` 和 `.cfg` 使用双人版固定目录，牧场仍在客机临时目录。**47** `D:\Temp\o47-r2-20261229-202246-989` 的 `same.log` 和 `reenter.log` 都无异常。模拟客机状态，直接实例化 `PauseMenu.optionsUI`。同局三次开关并冷启动重进，视野 90、音量 0.35/0.42/0.58、灵敏度 0.77 与四项开关均保留，界面与 `OptionsDirector` 一致。 | 通过正常暂停菜单复核分辨率、全屏、画质与改键。旧测试写过 F8 偏好，42b 已移除写入，详见[记录](PLAYTEST-GUEST-20261229.md)。 |
| **Z35** | 水银结晶个人归属、重连与关档 | 个人数量和存档隔离通过 | **43** 断线重连保留 3 颗，同一颗仅计一次。**46** 保存到 `guest_valley_plorts_v1`，退大厅前更新缓存。**46b** `D:\Temp\v46-r3-20261229-201737-922` 的四个进程都正常退出。个人存量 125/42，第一人清零再退大厅、保存、冷读后仍为 0/42，普通背包 7 颗不变，新档为空。 | 在真实 Steam 房间重开同一存档。留意下方读档音频异常。 |

**读档日志**　`v46-r2-20261229-201350-693` 的 `loadA.log` 和第 46b 批的 `loadA.log`、`loadA_zero.log` 各记录一次 `NullReferenceException`。场景切换时教程弹窗触发 `UIAudioSource.OnEnable`，堆栈落在 `SECTR_AudioSystem.get_Listener`。这几次存档断言均通过，实际有声环境是否受影响仍待确认。
