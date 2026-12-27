# 双人版连续迭代状态板（单人独立维护）

> 测试副本原版 DLL 基准 SHA-256：`FC1882CA80836391159FC94C6A17F3D78A5B609BED5734313D6A4EE8834198B3`（每轮测试自动备份与恢复校验，最终已核验一致）。
> 禁止触碰：真实 Steam、玩家存档、历史 ZIP、git commit/push。

## 批次总览

| 批次 | 协议 | 包路径 | 状态 | 关键验证与日志 |
|---|---|---|---|---|
| **09（世界与进度）** | `srmp/26` | `D:\project\slime\SlimeRancher-Duo-09-World.zip` | 已交付（保留） | [single](../../playtest/v09-20261227-113853-343/single/single-host.log) · [pair-host](../../playtest/v09-20261227-113925-564/pair/pair-host.log) · [pair-guest](../../playtest/v09-20261227-113925-564/pair/pair-guest.log)；ZIP `F88914FCA7B137F39F89561225573CA52B08ADFEBE43757CEAB60AFAABD256E6` |
| **09b（迅捷峡谷双人）** | `srmp/27` | `D:\project\slime\SlimeRancher-Duo-09b-Valley.zip` | 已交付（保留） | [single](../../playtest/v09-20261227-115343-378/single/single-host.log) · [pair-host](../../playtest/v09-20261227-115547-896/pair/pair-host.log) · [pair-guest](../../playtest/v09-20261227-115547-896/pair/pair-guest.log)；ZIP `29DD13D4ACA01E4586BD2B8264B6785B6B2A2B7DD2D03C06E8FE48F496919366` |
| **10（真空枪）** | `srmp/28` | `D:\project\slime\SlimeRancher-Duo-10-Vacuum.zip` | 已交付（保留） | [single](../../playtest/v09-20261227-115737-605/single/single-host.log)；ZIP `6EDF3724901ABAE6776A53611EE7FFE9F26511603B5B4682BED13905AC465936` |
| **12（整合过渡）** | `srmp/28` | `D:\project\slime\SlimeRancher-Duo-12-Final.zip` | 已交付（保留） | 补齐 C07 `captureFX`；ZIP `09A179B37F6551CFADF612FBEF85F0C0DF25369B2EEF505D78C3929D21E03B6C` |
| **13（真空枪与物理）** | `srmp/29` | `D:\project\slime\SlimeRancher-Duo-13-Vacuum.zip` | 已交付（保留） | [single](../../playtest/v09-20261227-120705-402/single/single-host.log)；ZIP `1947FCBFBB7B8419CEDB497A506F7CCF28753B2C201BC11057A5790F4B8A7784` |
| **14 / 15（同一构建）** | `srmp/30` | `SlimeRancher-Duo-14-Ecology.zip` / `15-Final.zip` | 已交付（保留） | **经核实确为同一构建**；ZIP 均为 `67E18093D7B65F83D9622D1DC6C058B88DAB0C9B756605644268F66C69C2553A` |
| **15b（返工整合）** | `srmp/31` | `D:\project\slime\SlimeRancher-Duo-15b-Final.zip` | 已交付（保留） | 实修 F03 / F17 / F32(水花) / Z30；[single](../../playtest/v09-20261227-121327-671/single/single-host.log)；ZIP `01599D98D71AC19B6EC7234BA40C1C16EF8248E3380DFB46BDBDED7171D7B9B7` |
| **15c（有界返工最终）** | `srmp/32` | `D:\project\slime\SlimeRancher-Duo-15c-Final.zip` | 已交付（保留） | 实修 F32 致死 `DestroyAfterTime` → `Effect.TarrDissipate(11)`，回归验 F17 / V01 / C08；`Test.ps1` PASS；[single](../../playtest/v09-20261227-121706-538/single/single-host.log)；ZIP `C50C781763251A5855E45515438F0C3B1A805C431AA96458D7B24C2514467453` |
| **16（真空枪与物理）** | `srmp/33` | `D:\project\slime\SlimeRancher-Duo-16-Vacuum.zip` | 已交付（保留） | 实修 **V24**（`-536887557` 掩码）、**V02**（`&& !GuestLocked`）；**V26**（`PullLimit=6` 已在 10 批 `Vacuum10` 实测横扫 5 颗）；**V27**（已反编译确认 `GoldSlimeProducePlorts` 为碰撞掉落）；双进程 `Batch16-Pair` PASS：[host](../../playtest/v09-20261227-123425-374/pair/pair-host.log) · [guest](../../playtest/v09-20261227-123425-374/pair/pair-guest.log)；ZIP `6486CE479D223C2DA6BF42A0E61A7978A8C5BE865C5ACAD59E550028FA149434` |
| **18（表现与最终整合）** | `srmp/34` | `D:\project\slime\SlimeRancher-Duo-18-Final.zip` | 已交付（最新推荐） | 实修 **F22**（`Extractor.SpawnItem` → `Effect.ExtractorEject(12)` 播原版 `eject` 动画）、**F19**（`SiloCatcher(REFINERY).OnTriggerEnter` → `Effect.RefineryStore(13)` 播 `storeFX` 与音效）；`Test.ps1` PASS；非 PairTest 构建通过；ZIP `074E9D1AFD6B2D7080FED9FC180CAF136BBB3889AB95EE85FA23F6C7C7A6A78F` · EXE `6CC4CC0015ECF609884F83EC27888C264CA1DC1E8077859AD312E3418FD5DE27` |
| **19–20（实证核查，无新生产改动）** | `srmp/34` | 同上 `18-Final.zip` | 已核查 | [Batch19-20 single](../../playtest/v09-20261227-130436-354/single/single-host.log) PASS：`CopyRenderers` 10 个真实预制体全部 `visible > 0`；`KOOKADOBA_BALL(517)` 成功镜像 |
| **20 返工（收集器物理出仓，`V04/V25/V18`）** | `srmp/35` | `D:\project\slime\SlimeRancher-Duo-20-Collector.zip` | 已交付（最新推荐） | `HandleGuestPlotTake` 改为先生成真实物理实体再扣仓（失败不丢货）、`TryTakeFromCatcher` 移除满包阻断与假 `captureFX`；`Test.ps1` PASS；双进程 `Batch20CollectorPair` PASS：[host](../../playtest/v09-20261227-131038-357/pair/pair-host.log) · [guest](../../playtest/v09-20261227-131038-357/pair/pair-guest.log)（`actorId=511` 在途镜像、`CaseC` 拒重复、`CaseB` 满包拉出 `actorId=512` 不吞货）；ZIP `8A1480FB705D770490BAA304B17E417987C85E77BB34A0B76DCB3646D1E55A8F` · EXE `9ABCA017C18DE86636DDDE23C3C92CED4F306B790F8BBD18B593AC137AEB87A2` |

## 剩余项三分法清单

| 分类 | 项目 | 说明 |
|---|---|---|
| **组件已测仅缺画面** | **F32**、**F17**、**F03**、**Z30**、**V01**、**V02**、**V04**、**V05**、**V25**、**V26**、**C07**、**C08**（`KOOKADOBA_FRUIT`）、**P10**、**P13**、**P31**（数值+`EconUpdate`）、**Z23**、**Z28**、**Z11**（组件级） | 均有离线实机/组件/双进程 PASS 日志，无头模式不验证最终画面/听觉 |
| **已有实现未跑（需实地或非无头复现）** | **F12**（`Effect.Delivery` 仅播 `storeFX`）、**F15**（`Effect.Transform`）、**F16**（大型生成无独立 FX）、**E20**（箱子 `IsCrate` 全覆盖未验渲染）、**C29**（`LEMON_PHASE` 在 HOME 场景为空/相位消失）、**V27**（原版碰撞掉落）、**E21**（有按需诊断按钮，未复现洞穴消失） | 源码已有路径或守卫，需在对应区域/非无头环境下实地触发确认 |
| **尚缺代码 / 根因未确认** | **E14**（粉红结晶绿方块，占位代码实为棕黄非绿，未找到确定性根因）、**E09**（焦油过多，未做野外长时统计）、**C06**（库卡多巴悬空）、**V18**（满包撞枪口反弹动画）、**V24** 真实围栏/实墙对照（已改原版掩码 `-536887557` 待实机）、**V04/V25** 出仓轨迹与满仓拉出不吞货、**Z11** 实地 `VALLEY` 整场 | 待非无头实机复现定位后再行改动，不做盲改 |
