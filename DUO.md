# 一代 Steam 双人版

当前使用 [09b 包 · 迅捷峡谷双人](../SlimeRancher-Duo-09b-Valley.zip)，协议为 `srmp/27`（另保留 09 第一稿 [SlimeRancher-Duo-09-World.zip](../SlimeRancher-Duo-09-World.zip)）。两人都退出游戏，从同一份包解压并启动 SlimeRancher-Duo.exe。沿用原来的联机存档目录。原房主按 F8 建房后点 Continue ranch，朋友接受 Steam 邀请后点 Join ranch。

[原版玩法对照](PARITY.md)列出各版本的验证范围。[实玩反馈与验证记录](BUGS.md)保留了此前的逐条反馈。

## 双人规则

- 09b 第二批（迅捷峡谷双人）：两人同在迅捷峡谷（`VALLEY`）时，客机可向房主申请启动能量发电机、踩检查点加时（房主按真实检查点时长与冷却结算）及补给临时弹药（房主按真实补给站校验写入独立 `tempGuestBags`，不污染普通背包，支持连发与 `GuestBag.Apply` 回包）；客机禁用 `QuicksilverPlortCollector` 防双收；Settings 页新增按需无隐私的实体诊断日志按钮。
- 09 第一批（世界与进度）：联机客机在载入早期即跳过开场动画 `IntroUI`（不影响单机和房主首次开档）；`MARKET` 教程按房主该存档真实完成状态同步，跨牧场不串扰；结晶市场价格重置后即刻广播完整报价；遗迹开关与拼图槽补齐子组件（门/开关对象）与槽位状态刷新；迅银山谷维持客机禁擅自启动竞速计时器的安全边界（`QUICKSILVER_PLORT` 仍可携带）。
- 扩建区只买一次。两人同时开着菜单时，第二人确认已经买过的门不会再扣钱。钥匙门开启后重复请求不再消耗钥匙。
- 客机可以在无人机菜单指定目标、来源和目的地，或者重置任务。房主处理实际搬运和充电，向客机同步任务、电量和附近无人机的位置。

- 房主保管世界。7Zee 等级、钱、设施、科技图纸、精炼材料和成品库存都共享。客机发出购买意向，房主按自己游戏里的价格和配方结算。
- 两人在同一地图组时，任意一人在宅邸点睡觉，双方一起过夜。在野外的人仍留在原地。
- 一人落海或被打晕时，只清倒下者的背包。另一人可以继续玩，公共钱包保留，时间照常走。
- 钻机、泵、蜂箱（`Extractor`）、成对传送仓（`WarpDepot`）、巨型史莱姆诱捕器（`GordoSnare`）均由房主权威结算并同步给客机，防止客机重复模拟、凭空造物或双取最后一件。
- 玩具商店由房主校验 7Zee 门槛、核价扣款、出货并防重扣；牧场配色（Chroma）与史莱姆外观选择同步给客机。装饰器（`Decorizer`）暂未同步。
- 08 补充探险防重开/防误触、特殊任务单向状态同步、装饰器仓储（菜单只选不取、吸枪取出）、环境伤害与水箱 5 倍虚增修复、主世界分离探索兴趣区与临时弹药背包隔离。
- 不同地图组暂时仍要先会合。08 和旧版无法混连。升级前可整份备份 `%LOCALAPPDATA%\SlimeRancherDuo\multiplayer-profile`，一起保留同名的 .sav 和 .mod。

下次继续适配附加模组时，先看 [五个模组的兼容进度和测试清单](MOD-COMPAT.md)。

基于 [Crunchik 0.9.30](https://github.com/Crunchik/SlimeRancherMultiplayer/releases/tag/v0.9.30) 的本地改动，基准提交为 `83f6bfad8462750efde758d161090c7b491dc005`。选它主要因为两位玩家都用 Steam，可以用好友邀请，联机存档也有独立目录。[calm-coop 0.2.0](https://github.com/DevScyu/calm-coop/wiki/Hosting-and-joining) 对史莱姆行为和无人机做过不少修复，异地连接依靠 IP。这两个分支的功能和存档不能直接混用。

## 本地改动

- 在联机副本内加载的经典牧场可以直接通过 Steam 大厅开放。房主必须正在监听，且当前场景不能是客人的临时世界、特殊场景或加载中的场景。
- 重新开放时保留已经从 SRML 读入的背包和团队成就，只重置会话相关的计数。原来的本机分享路径会在下一次立即保存前清空这两项。
- 客人跑到另一组地图时提示先会合。已在牧场里收到邀请时，提示先返回主菜单。
- 中文启动器复用上游的 Steam 定位、游戏复制、SRML 校验和模组指纹逻辑。启动器内置固定版 SRML 安装包，跳过自动更新和额外模组。存档目录为 `%LOCALAPPDATA%\SlimeRancherDuo\multiplayer-profile`。

## 复现

在 Windows PowerShell 或 PowerShell 7 中从仓库根目录执行。先用现成启动器准备好独立副本，或在自己复制的游戏目录中安装 [SRML 0.2.1c](https://github.com/SlimeRancherModding/SRML/releases/tag/v0.2.1)。编译需要该副本下的游戏程序集和 SRML。

```powershell
$game = Get-ChildItem "$env:LOCALAPPDATA\SlimeRancherDuo\launcher\game-*" -Directory |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
.\Test.ps1
.\Test-07.ps1 -Build -Mode all
.\Build-Duo.ps1 -GamePath $game.FullName -LoaderZip ..\tools\SRMLInstaller_0.2.1c.zip
Start-Process -FilePath "$PWD\dist\SlimeRancher-Duo.exe" -ArgumentList '--smoke' -WindowStyle Hidden -Wait
Get-Content "$env:LOCALAPPDATA\SlimeRancherDuo\launcher\launcher-smoke.log" | Select-String 'SRMP SMOKE'
```

重新编译会改变 DLL 指纹。两个玩家使用同一次编译产出的 EXE。初次安装和测试使用 Steam 一代构建 20421381。

## 早期版本的实测记录

- `Test.ps1` 的协议测试通过。模拟两名客人、384 个对象、单程延迟 150–450 毫秒和 17% 丢包，覆盖断线重连。模拟时长为一小时。
- 成品启动器 `--smoke` 通过，检查了 Steam 私人大厅、P2P 监听、本机套接字、场景和隔离存档。日志保存在项目的 `playtest/final-launcher.log`。
- 单独在测试副本中传入 `-batchmode -nographics -srmp-smoke-lobbies -srmp-smoke-world -srmp-smoke-share -srmp-profile <专用空目录>`，第二次附加 `-srmp-smoke-resume`。两次均连续开放并停止同一牧场，验证一只鸡和团队成就保留。测试会改写指定测试档。日志为 `playtest/share-142632-*.log`。
- `Build.ps1 -PairTest` 的两个 Unity 进程通过本机 UDP 同步两次快照，重复拾取只入账一次。两个进程同时启动曾争用 SRML 日志，错开五秒后通过，日志为 `playtest/pair-142916-*.log`。成品未编入测试专用 UDP 代码。
- 仍需两台电脑、两个 Steam 账号验证实际邀请、中继、跨地图后会合和长时间游玩。当前房主只模拟所在地图组，无法同时在牧场和玻璃沙漠各自生产、捕捉。
