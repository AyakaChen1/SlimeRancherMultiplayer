#if DUO
using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

// The same mod DLL and the pinned SRML installer travel together for both PCs.
// Use the upstream install logic, but keep this build separate from its updater.
internal static partial class Launcher
{
    [STAThread]
    private static int Main(string[] args)
    {
        string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SlimeRancherDuo", "launcher");
        if (args.Length == 1 && (args[0] == "--prepare-only" || args[0] == "--smoke"))
        {
            try { return Run(cache, args[0], Console.WriteLine); }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        Application.EnableVisualStyles();
        int result = 1;
        using (var window = new Form {
            Text = "Slime Rancher  ·  Steam 双人版", StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(480, 154), FormBorderStyle = FormBorderStyle.FixedDialog,
            BackColor = Color.FromArgb(255, 250, 239), ForeColor = Color.FromArgb(44, 57, 76),
            ControlBox = false, AutoScaleMode = AutoScaleMode.Dpi,
            Font = new Font("Microsoft YaHei UI", 10)
        })
        {
            var status = new Label { Left = 24, Top = 62, Width = 437, Height = 45,
                Text = "正在查找 Steam 里安装的《史莱姆牧场》一代…" };
            window.Controls.Add(new Label { Left = 22, Top = 20, Width = 446, Height = 36,
                Font = new Font(window.Font.FontFamily, 15, FontStyle.Bold), Text = "进主菜单后，按 F8 邀请好友" });
            window.Controls.Add(status);
            window.Controls.Add(new ProgressBar { Left = 26, Top = 116, Width = 426, Height = 9,
                Style = ProgressBarStyle.Marquee });
            window.Shown += async (sender, e) =>
            {
                try
                {
                    result = await Task.Run(() => Run(cache, "", message =>
                        window.BeginInvoke(new Action(() => status.Text = Stage(message)))));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(window, Explanation(ex.Message), "联机版启动失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { window.Close(); }
            };
            Application.Run(window);
        }
        return result;
    }

    private static string Stage(string message)
    {
        if (message.StartsWith("Загрузка")) return "正在校验内置的 SRML 安装包…";
        if (message.StartsWith("Подготовка")) return "正在复制游戏，首次启动需要约 2 GB 空间。";
        if (message.StartsWith("Установка")) return "正在为独立副本安装联机模组…";
        if (message.StartsWith("Открывается")) return "请先在 Steam 登录自己的账号。";
        return "正在启动独立副本。请等好友也进入主菜单再发邀请。";
    }

    private static string Explanation(string message)
    {
        if (message.Contains("Установите оригинальную")) return "请先在 Steam 安装《Slime Rancher》一代。";
        if (message.Contains("Сначала закройте")) return "请先关闭正在运行的 Slime Rancher。";
        if (message.Contains("Лаунчер уже")) return "另一个联机启动器正在运行。";
        if (message.Contains("войдите") || message.Contains("Войдите")) return "请登录 Steam 后重新启动联机版。";
        if (message.Contains("целостность")) return "游戏目录里的旧版 SRML 缺少原始文件，请在 Steam 验证游戏完整性。";
        return "请检查磁盘剩余空间和游戏文件。\n\n" + message;
    }
}
#endif
