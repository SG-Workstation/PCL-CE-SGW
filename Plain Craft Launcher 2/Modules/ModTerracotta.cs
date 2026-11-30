using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using PCL.Core.App;

namespace PCL;

/// <summary>
///     陶瓦联机（Terracotta）组件管理。
///     负责把打包的 terracotta.exe 自释放到数据目录、以无界面模式启动并读取服务端口，
///     由启动器打开默认浏览器；页面底部会显示服务地址，浏览器未弹出时可手动访问。
/// </summary>
public static class ModTerracotta
{
    private const string ResourcePath = "Resources/terracotta.exe";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static Process? _process;

    /// <summary>
    ///     联机服务端口，0 表示尚未取得。
    /// </summary>
    public static int Port { get; private set; }

    /// <summary>
    ///     联机页面地址。
    /// </summary>
    public static string Address => Port > 0 ? $"http://127.0.0.1:{Port}/" : string.Empty;

    public static bool IsRunning => Process.GetProcessesByName("terracotta").Length > 0;

    public static string ExePath => Path.Combine(Paths.Data, "Terracotta", "terracotta.exe");

    /// <summary>
    ///     把打包的 terracotta.exe 释放到数据目录；已存在且大小一致时跳过。
    /// </summary>
    public static void EnsureExtracted()
    {
        var directory = Path.GetDirectoryName(ExePath)!;
        Directory.CreateDirectory(directory);
        using var source = ModBase.GetResourceStream(ResourcePath)
                           ?? throw new FileNotFoundException("找不到打包的联机组件", ResourcePath);
        if (File.Exists(ExePath) && new FileInfo(ExePath).Length == source.Length) return;
        using var target = File.Create(ExePath);
        source.CopyTo(target);
        ModBase.Log($"[Terracotta] 联机组件已释放到 {ExePath}");
    }

    /// <summary>
    ///     启动联机程序并返回页面地址；若已有实例在运行则直接复用它的端口。
    ///     启动成功后由启动器打开默认浏览器。
    /// </summary>
    public static async Task<string> StartAsync()
    {
        EnsureExtracted();

        if (IsRunning)
        {
            if (Port == 0) Port = await DiscoverPortAsync().ConfigureAwait(false);
        }
        else
        {
            Port = await LaunchAsync().ConfigureAwait(false);
        }

        if (Port <= 0) throw new InvalidOperationException("联机服务启动超时，未取得端口");
        ModBase.Log($"[Terracotta] 联机服务已就绪：{Address}");
        OpenBrowser();
        return Address;
    }

    /// <summary>
    ///     页面加载时尝试取得已在运行的实例端口，不会启动新进程或打开浏览器。
    /// </summary>
    public static async Task<bool> TryDiscoverAsync()
    {
        if (Port > 0) return true;
        if (!IsRunning) return false;
        Port = await DiscoverPortAsync().ConfigureAwait(false);
        return Port > 0;
    }

    /// <summary>
    ///     在默认浏览器中打开联机页面（用于浏览器未自动弹出时重试）。
    /// </summary>
    public static void OpenBrowser()
    {
        if (Port <= 0) return;
        try
        {
            ModBase.OpenWebsite(Address);
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "[Terracotta] 打开浏览器失败");
        }
    }

    /// <summary>
    ///     结束所有联机程序进程（含其拉起的 EasyTier 子进程）。
    /// </summary>
    public static async Task StopAsync()
    {
        if (Port > 0)
        {
            try
            {
                using var response = await Client
                    .GetAsync($"http://127.0.0.1:{Port}/panic?peaceful=true")
                    .ConfigureAwait(false);
            }
            catch
            {
                // 进程可能已退出
            }
        }

        foreach (var process in Process.GetProcessesByName("terracotta"))
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
                // 忽略
            }
        }

        try
        {
            _process?.Kill(true);
        }
        catch
        {
            // 忽略
        }

        _process = null;
        Port = 0;
        ModBase.Log("[Terracotta] 已结束联机程序");
    }

    private static async Task<int> LaunchAsync()
    {
        var portFile = Path.Combine(Paths.Temp, "terracotta-port.json");
        try
        {
            File.Delete(portFile);
        }
        catch
        {
            // 忽略
        }

        var info = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(ExePath)!
        };
        // --hmcl2：无界面模式，只写端口文件，不自行打开浏览器
        info.ArgumentList.Add("--hmcl2");
        info.ArgumentList.Add(portFile);

        _process = Process.Start(info) ?? throw new InvalidOperationException("无法启动联机程序");
        ModBase.Log("[Terracotta] 已启动联机程序，等待端口分配");
        return await WaitForPortAsync(portFile).ConfigureAwait(false);
    }

    /// <summary>
    ///     已有实例在运行时，再启动一个次级进程即可拿到它的端口。
    /// </summary>
    private static async Task<int> DiscoverPortAsync()
    {
        var portFile = Path.Combine(Paths.Temp, "terracotta-port-discover.json");
        try
        {
            File.Delete(portFile);
        }
        catch
        {
            // 忽略
        }

        var info = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(ExePath)!
        };
        info.ArgumentList.Add("--hmcl2");
        info.ArgumentList.Add(portFile);

        try
        {
            Process.Start(info);
        }
        catch
        {
            return 0;
        }

        return await WaitForPortAsync(portFile).ConfigureAwait(false);
    }

    private static async Task<int> WaitForPortAsync(string portFile)
    {
        for (var attempt = 0; attempt < 250; attempt++)
        {
            await Task.Delay(100).ConfigureAwait(false);
            if (TryReadPort(portFile, out var port)) return port;
        }

        return 0;
    }

    private static bool TryReadPort(string file, out int port)
    {
        port = 0;
        try
        {
            if (!File.Exists(file)) return false;
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            if (document.RootElement.TryGetProperty("port", out var element) &&
                element.TryGetInt32(out var value) && value is > 0 and <= 65535)
            {
                port = value;
                return true;
            }
        }
        catch
        {
            // 端口文件可能正在写入
        }

        return false;
    }
}
