# Slime Rancher Multiplayer · 双人联机（`24h` / `srmp/35`）

**简体中文** | [English](README.en.md) | [Русский](README.ru.md)

适用于 Windows 版 Steam《Slime Rancher》一代的双人联机模组分支，基于上游 [Crunchik/SlimeRancherMultiplayer](https://github.com/Crunchik/SlimeRancherMultiplayer/tree/83f6bfad8462750efde758d161090c7b491dc005)（`0.9.30`）持续迭代。两人请使用**同一构建**（当前协议：`srmp/35`）；本分支与上游 `0.9.30` 协议不兼容，无法混连。

**[下载最新 Release：`SlimeRancher-Duo-24h-Fixes.zip`](https://github.com/AyakaChen1/SlimeRancherMultiplayer/releases/tag/v24h-fixes-srmp35)** · [全部版本](https://github.com/AyakaChen1/SlimeRancherMultiplayer/releases)

![Slime Rancher Multiplayer 启动器预览](Documentation/images/launcher-0.9.9-rounded.png)

## 快速开始

1. 确保双方均已安装原版 Steam《Slime Rancher》一代，并使用同一版本的 `SlimeRancher-Duo.exe`。
2. 解压下载的压缩包，运行 `SlimeRancher-Duo.exe`（存档位于独立目录 `%LOCALAPPDATA%\SlimeRancherDuo\multiplayer-profile`，不影响单人存档；升级前建议备份）。
3. **房主**：进入游戏后按 **F8** 创建大厅并载入牧场。
4. **好友**：接受 Steam 邀请或在 **F8** 中找到大厅，点击 **Join ranch / 加入牧场**。

### 单机双开测试（IP 直连）

在 **F8** 中选择本机双开模式：第一个窗口点击 **创建 IP 大厅**，第二个窗口点击 **连接 IP** 后加入牧场（默认地址 `127.0.0.1:4333`）。

## 当前分支亮点（相对 `0.9.30`）

- **世界与进度（09–18）**：开场过场重连跳过、市场教程状态同步、即时价格同步、遗迹机关与结晶槽同步、爆炸/辐射/焦油消散/精炼/泵出货等特效反馈、玻璃沙漠火雨氛围同步。
- **真空枪与收集器（10–21b）**：拉取数量与遮挡掩码对齐原版、物理出仓、收集器 fail-closed 严格鉴权与宿主机限速。
- **迅捷峡谷双人竞速（09b / 24–24f）**：真实地图按钮距离校验（102.5m 偏差修复）、`VacDisplayTimer` 安全激活与退出回滚、原版三槽临时弹药规则（槽 1 上限 `100`、槽 2 上限 `3` 且仅槽 2 互相替换）、`QuicksilverPlortCollector` 双向幂等同步与防重放/防重复交付（`MOCHI_RECUR` 门槛 `10`）。

完整状态与验证记录见：[DUO-STATUS.md](Documentation/DUO-STATUS.md) · [COOP-GRAPH.md](Documentation/COOP-GRAPH.md)。

## 从源码构建

在 Windows PowerShell 中准备已安装 SRML 的游戏目录和 [SRML 0.2.1c 安装包](https://github.com/SlimeRancherModding/SRML/releases)：

```powershell
.\Test.ps1
.\Build-Duo.ps1 -GamePath 'C:\Games\Slime Rancher' -LoaderZip '.\SRMLInstaller_0.2.1c.zip'
```

构建产物输出至 `dist\SlimeRancher-Duo.exe`。

## 已知边界

- 跨网络真实 Steam 联机与非无头实机画面/音效仍在持续验证中。
- 迅捷峡谷探针在莫西庄园场景的 `NEWBUCKS_MOCHI` 物理胶囊爆币尚未实机触发确认。
- 本项目仍在开发中，发布包仅包含模组自身代码与启动器，需配合你已安装的正版游戏使用。
