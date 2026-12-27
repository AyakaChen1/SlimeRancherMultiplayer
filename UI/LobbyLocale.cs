using System;
using System.Collections.Generic;
using UnityEngine;

namespace SlimeRancherMultiplayer
{
    // True three-language UI localization (English / Russian / Simplified Chinese) with system detection
    // and persistent user override in PlayerPrefs("SRMP.lang").
    internal static class LobbyLocale
    {
        internal const int English = 0;
        internal const int Russian = 1;
        internal const int Chinese = 2;

        private const string PrefKey = "SRMP.lang";
        private const string LegacyRuKey = "SRMP.ru";

        internal static int Load()
        {
            if (PlayerPrefs.HasKey(PrefKey))
                return Mathf.Clamp(PlayerPrefs.GetInt(PrefKey, English), English, Chinese);
            if (PlayerPrefs.HasKey(LegacyRuKey))
                return PlayerPrefs.GetInt(LegacyRuKey, 0) != 0 ? Russian : English;
            return DetectDefault();
        }

        internal static void Save(int lang)
        {
            int clamped = Mathf.Clamp(lang, English, Chinese);
            PlayerPrefs.SetInt(PrefKey, clamped);
            PlayerPrefs.SetInt(LegacyRuKey, clamped == Russian ? 1 : 0);
        }

        internal static int Next(int lang)
        {
            if (lang == English) return Russian;
            if (lang == Russian) return Chinese;
            return English;
        }

        internal static int DetectDefault()
        {
            SystemLanguage sys = Application.systemLanguage;
            if (sys == SystemLanguage.Chinese ||
                sys == SystemLanguage.ChineseSimplified ||
                sys == SystemLanguage.ChineseTraditional)
                return Chinese;
            if (sys == SystemLanguage.Russian)
                return Russian;
            return English;
        }

        internal static string LanguageButtonLabel(int lang)
        {
            if (lang == Russian) return "Язык     Русский";
            if (lang == Chinese) return "语言     简体中文";
            return "Language     English";
        }

        internal static string Select(int lang, string russian, string english)
        {
            if (lang == Russian) return russian;
            if (lang == Chinese && english != null)
            {
                string zh;
                if (ZhByEn.TryGetValue(english, out zh)) return zh;
            }
            return english;
        }

        internal static string TranslateStatus(int lang, string status)
        {
            if (string.IsNullOrEmpty(status)) return "";
            int cut = status.IndexOf(" / ", StringComparison.Ordinal);
            if (cut < 0)
            {
                if (lang == Chinese)
                {
                    string zh;
                    if (ZhByEn.TryGetValue(status, out zh)) return zh;
                }
                return status;
            }
            string en = status.Substring(0, cut);
            string ru = status.Substring(cut + 3);
            return Select(lang, ru, en);
        }

        private static readonly Dictionary<string, string> ZhByEn = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Header & Navigation
            { "Multiplayer", "多人联机" },
            { "Steam offline", "Steam 离线" },
            { "Host", "房主" },
            { "Guest", "客机" },
            { "Preview   2 / 2", "预览   2 / 2" },
            { "Refreshing\u2026", "正在刷新\u2026" },
            { "Ranch", "牧场" },
            { "Players", "玩家" },
            { "Chat", "聊天" },
            { "Settings", "设置" },
            { "Time runs while menus are open", "打开菜单时游戏时间仍会流逝" },

            // Ranch status & actions
            { "Network ranch", "联机牧场" },
            { "Ranch ready to join", "牧场已就绪，可加入" },
            { "Ranch is open", "牧场已开放" },
            { "Loading the ranch", "正在载入牧场" },
            { "Different worlds", "所在世界不同" },
            { "Refreshing ranch", "正在刷新牧场" },
            { "Synchronizing", "正在同步" },
            { "Lobby created", "大厅已创建" },
            { "Connecting to host", "正在连接房主" },
            { "Waiting for the host", "正在等待房主" },
            { "Open the ranch so friends can join.", "开放牧场以便好友加入。" },
            { "The host is ready. Join the ranch.", "房主已准备就绪，可以加入牧场。" },
            { "The ranch is ready. Press F8 to join.", "牧场已就绪，按 F8 加入。" },
            { "Share this ranch, then invite your friend.", "开放此牧场，然后邀请好友。" },
            { "Return to the main menu and press F8.", "返回主菜单后按 F8。" },
            { "Waiting for a full update from the host. You can keep playing.", "正在等待房主发送完整数据，你可以继续游玩。" },
            { "Friends can join once the ranch loads", "牧场载入完成后好友即可加入" },
            { "You are in the lobby. Steam is connecting to the host.", "你已进入大厅，Steam 正在连接房主。" },
            { "Join becomes available after the ranch loads.", "牧场载入完成后即可点击加入。" },
            { "Create a lobby or find a Steam friend", "创建大厅或查找 Steam 好友" },
            { "Create a lobby or find a Steam friend.", "创建大厅或查找 Steam 好友。" },
            { "Sign in to Steam. If lobbies stay unavailable, restart the game from the launcher.", "请登录 Steam。如果大厅仍不可用，请通过启动器重启游戏。" },
            { "Sign in to Steam. Restart the game if it stays offline.", "请登录 Steam。如果仍显示离线，请重启游戏。" },
            { "Steam is offline", "Steam 离线" },
            { "Steam is accepting connections", "Steam 正在接受连接" },
            { "Use the updated launcher.", "请使用新版启动器启动游戏。" },
            { "Create lobby", "创建大厅" },
            { "Find a friend's lobby", "查找好友大厅" },
            { "Share this ranch", "开放此牧场" },
            { "Choose a save", "选择存档" },
            { "Start a new ranch", "开始新牧场" },
            { "Continue ranch", "继续牧场" },
            { "Join ranch", "加入牧场" },
            { "Chat with friends while the ranch loads.", "牧场载入期间可以先在聊天室交流。" },
            { "Invite", "邀请" },
            { "Invite a friend", "邀请好友" },
            { "Leave lobby", "离开大厅" },
            { "Public", "公开" },
            { "Invite only", "仅限邀请" },
            { "Player limit", "人数上限" },
            { "Who can join", "谁可以加入" },
            { "Two windows on one PC", "本机双开" },
            { "Host by IP", "创建 IP 大厅" },
            { "Connect by IP", "连接 IP" },
            { "Host a ranch in the first window and connect in the second.", "在第一个窗口创建 IP 大厅，在第二个窗口连接。" },
            { "Back to Steam", "返回 Steam" },
            { "Back to ranch", "返回牧场" },
            { "Back", "返回" },

            // Friends & Players
            { "Friends", "好友" },
            { "Friends\u2019 ranches", "好友的牧场" },
            { "Select a friend\u2019s lobby or accept an invitation in Steam.", "选择好友大厅或在 Steam 中接受邀请。" },
            { "No friends\u2019 lobbies are listed.", "暂无可加入的好友大厅。" },
            { "Join", "加入" },
            { "Refresh list", "刷新列表" },
            { "Lobby players", "大厅玩家" },
            { "Roles and connection latency", "角色与连接延迟" },
            { "Loading players\u2026", "正在获取玩家列表\u2026" },
            { "  \u00b7  You", "  \u00b7  你" },
            { " ms", " 毫秒" },
            { "Steam friends", "Steam 好友" },
            { "Who should join the ranch?", "邀请哪位好友加入牧场？" },
            { "Sent", "已发送" },
            { "No online friends outside this lobby.", "当前没有大厅外的在线好友。" },
            { "Open Steam", "打开 Steam" },

            // Chat
            { "Team chat", "队伍聊天" },
            { "Only your lobby can read these messages.", "仅当前大厅成员可以看到这些消息。" },
            { "Create or join a lobby to start chatting.", "请先创建或加入大厅后再开始聊天。" },
            { "Go to lobby", "前往大厅" },
            { "Visible to lobby members", "仅大厅成员可见" },
            { "Messages from players appear here.", "玩家消息会显示在这里。" },
            { "Enter to send", "按 Enter 发送" },
            { "Send", "发送" },
            { "Message is too long.", "消息过长。" },
            { "Chat is unavailable. Draft kept.", "聊天暂不可用，草稿已保留。" },

            // Feedback, Stats & Settings
            { "Return to the host's world to resume syncing.", "请返回房主所在的区域以继续同步。" },
            { "Pose loss ", "位置丢包 " },
            { "    Packet errors ", "    收发错误 " },
            { "    Sync faults ", "    同步异常 " },
            { "Waiting for Steam\u2026", "正在等待 Steam 响应\u2026" },
            { "Motion off", "动态效果：关" },
            { "Motion on", "动态效果：开" },
            { "Key & item duping: ON", "钥匙与物品复制：开" },
            { "Key & item duping: OFF", "钥匙与物品复制：关" },
            { " (host setting)", "（房主设置）" },
            { "Connection", "连接" },
            { "Hide network stats", "隐藏网络统计" },
            { "Show network stats", "显示网络统计" },
            { "Ping, pose packet loss, traffic and errors in game.", "显示游戏内延迟、位置丢包、流量与错误。" },
            { "Entity diagnostic (local log)", "实体诊断（写入本地日志）" },
            { "Resync from host", "从房主重新同步" },

            // RanchSession bilingual status strings (English half before " / ")
            { "Receiving ranch state", "正在接收牧场状态" },
            { "No network save", "暂无联机存档" },
            { "Loading ranch", "正在载入牧场" },
            { "Ranch load failed", "牧场载入失败" },
            { "Reconnecting to host", "正在重连房主" },
            { "Return to the same world region as the host", "请返回与房主相同的世界区域" },
            { "Tank unavailable", "吸枪槽位不可用" },
            { "Ranch state received", "已收到牧场数据" },
            { "Session closed. Return to the main menu", "联机已关闭，请返回主菜单" }
        };
    }
}
