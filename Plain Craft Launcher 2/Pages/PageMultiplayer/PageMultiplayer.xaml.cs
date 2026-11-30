using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     联机页面：启动 / 关闭自释放的陶瓦联机程序，并在页面底部显示服务地址，
///     浏览器未弹出时可以手动复制地址或点「打开页面」重试。
/// </summary>
public partial class PageMultiplayer
{
    public PageMultiplayer()
    {
        InitializeComponent();
        PageEnter += () => _ = RefreshStateAsync();
        _ = RefreshStateAsync();
    }

    private async Task RefreshStateAsync()
    {
        // 程序已在运行但启动器不知道端口时，尝试向已有实例查询
        if (ModTerracotta.IsRunning && ModTerracotta.Port == 0)
            await ModTerracotta.TryDiscoverAsync();

        RefreshUI();
    }

    private void RefreshUI()
    {
        var running = ModTerracotta.IsRunning;
        BtnAction.Text = Lang.Text(running
            ? "Tools.Multiplayer.Stop"
            : "Tools.Multiplayer.Start");
        LabState.Text = Lang.Text(running
            ? "Tools.Multiplayer.Status.Running"
            : "Tools.Multiplayer.Status.NotStarted");

        PanAddress.Visibility = ModTerracotta.Port > 0 ? Visibility.Visible : Visibility.Collapsed;
        LabAddress.Text = ModTerracotta.Address;
    }

    private async void BtnAction_Click(object sender, MouseButtonEventArgs e)
    {
        BtnAction.IsEnabled = false;
        try
        {
            if (ModTerracotta.IsRunning)
            {
                await ModTerracotta.StopAsync();
            }
            else
            {
                await ModTerracotta.StartAsync();
                HintService.Hint(Lang.Text("Tools.Multiplayer.Hint.Launched"));
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Terracotta] 操作联机程序失败", ModBase.LogLevel.Feedback,
                userSummary: Lang.Text("Tools.Multiplayer.Error.StartFailed"));
        }
        finally
        {
            BtnAction.IsEnabled = true;
            RefreshUI();
        }
    }

    private void BtnCopyAddress_Click(object sender, MouseButtonEventArgs e)
    {
        ModBase.ClipboardSet(ModTerracotta.Address, false);
        HintService.Hint(Lang.Text("Tools.Multiplayer.Hint.AddressCopied"));
    }

    private void BtnOpenPage_Click(object sender, MouseButtonEventArgs e) => ModTerracotta.OpenBrowser();
}
