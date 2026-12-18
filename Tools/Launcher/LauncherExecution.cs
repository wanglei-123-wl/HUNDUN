using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QiDao.Bootstrap.CodeUpdate;

namespace QiDao.Launcher;

internal static class LauncherExecution
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    public static async Task RunAsync(string executable, nint startupWindow, Action<LauncherMessage> report,
        CancellationToken cancellation)
    {
        var directory = Path.GetDirectoryName(executable)!;
        var metadataPath = Path.Combine(directory, "base-client-build.json");
        if (!File.Exists(executable) || !File.Exists(metadataPath))
            throw new InvalidDataException("找不到配套的齐道客户端，请检查安装目录。");

        using var configuration = Assembly.GetExecutingAssembly().GetManifestResourceStream("QiDao.Launcher.TrustedBootstrap.json");
        var config = JsonSerializer.Deserialize<CodeUpdateConfiguration>(configuration!, LauncherPublication.Fields)!;
        using var metadataStream = File.OpenRead(metadataPath);
        var metadata = JsonSerializer.Deserialize<BaseClient>(metadataStream, LauncherPublication.Fields);
        if (metadata == null || metadata.launcherProtocol != LauncherProtocol.Version || metadata.target != CodeUpdateProtocol.Target
            || metadata.kind != "QiDaoBaseClientBuild" || metadata.status != "built" || !metadata.businessDllExcluded
            || !CodeUpdateProtocol.IsHex(metadata.baseBuildGuid, 32) || config.unityVersion != metadata.unityVersion
            || config.bootstrapApiVersion != metadata.bootstrapApiVersion
            || metadata.publisherKeySha256 != CodeUpdateProtocol.Hash(Encoding.UTF8.GetBytes(config.publicKeyXml)))
            throw new InvalidDataException("此安装目录的客户端与启动器不匹配，请使用配套版本。");

        var built = CodeUpdateProtocol.ManifestUri(config);
        config.manifestUrl = metadata.launcherManifestUrl;
        var selected = CodeUpdateProtocol.ManifestUri(config);
        if (selected.AbsolutePath != built.AbsolutePath || selected.Query != built.Query)
            throw new InvalidDataException("资源服务器配置无效，请修复客户端后重试。");

        var cacheRoot = Path.Combine(NativePlayerWindow.LocalAppDataLow(), DirectoryName(metadata.companyName),
            DirectoryName(metadata.productName), "CodeUpdates", "windows-mono-v1");
        var cache = new CodeUpdateCache(cacheRoot, json => JsonSerializer.Deserialize<CodeCacheState>(json, LauncherPublication.Fields)!,
            state => JsonSerializer.Serialize(state, LauncherPublication.Fields));
        var choice = await new LauncherPublication(Http, config, cache).GetAsync(report, cancellation);
        await StartPlayerAsync(executable, metadata.baseBuildGuid, cache, choice, startupWindow, report, cancellation);
    }

    private static string DirectoryName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("客户端缓存配置无效。");
        return name;
    }

    internal static async Task StartPlayerAsync(string original, string buildGuid, CodeUpdateCache cache, LaunchChoice choice,
        nint startupWindow, Action<LauncherMessage> report, CancellationToken cancellation)
    {
        var release = choice.Release;
        report(LauncherPublication.Status("正在准备游戏客户端"));
        var directory = CodeExecutionFiles.HostDirectory(cache.Root, buildGuid, release);
        using var lease = CodeExecutionFiles.AcquireUsageLease(directory, cancellation);
        var executable = CodeExecutionFiles.Prepare(original, directory, CodeExecutionFiles.Identity(cache.Root, buildGuid, release),
            release, choice.Code, cancellation);
        var pipeId = Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(LauncherProtocol.PipePrefix + pipeId, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = directory, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (var arg in new[] { "-hotupdate-execution-release", release.releaseId, "-hotupdate-execution-original", original,
                     LauncherProtocol.PipeArgument, pipeId, "-screen-fullscreen", "0",
                     "-parentHWND", startupWindow.ToInt64().ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(arg);
        if (choice.Recovery) start.ArgumentList.Add("-hotupdate-execution-recovery");

        cancellation.ThrowIfCancellationRequested();
        using var player = Process.Start(start) ?? throw new IOException("无法启动齐道客户端。");
        var presented = false;
        var reportedFailure = false;
        string? journal = null;
        try
        {
            journal = cache.BeginStart(release, JsonSerializer.Serialize(new CodeStartJournal
            { releaseId = release.releaseId, processId = player.Id, processStartTicks = player.StartTime.ToUniversalTime().Ticks }, LauncherPublication.Fields));
            using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            connection.CancelAfter(TimeSpan.FromSeconds(60));
            var connected = pipe.WaitForConnectionAsync(connection.Token);
            var exited = player.WaitForExitAsync(connection.Token);
            if (await Task.WhenAny(connected, exited) == exited && !pipe.IsConnected)
            {
                await exited;
                throw new IOException("游戏客户端在开始更新之前退出了。");
            }
            await connected;
            connection.Cancel();
            if (!NativePlayerWindow.IsPipeClient(pipe, player.Id)) throw new IOException("游戏启动连接与预期的进程不符。");

            using var reader = new StreamReader(pipe, new UTF8Encoding(false));
            while (true)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                idle.CancelAfter(TimeSpan.FromMinutes(5));
                var line = await reader.ReadLineAsync(idle.Token);
                if (string.IsNullOrEmpty(line)) throw new IOException("游戏客户端在完成更新前退出了。");
                var update = JsonSerializer.Deserialize<LauncherMessage>(line, LauncherPublication.Fields)
                    ?? throw new InvalidDataException("游戏更新进度无效。");
                if (update.kind == LauncherProtocol.Failed)
                {
                    reportedFailure = true;
                    throw new IOException(update.message);
                }
                if (update.kind == LauncherProtocol.ShowStartup)
                {
                    await NativePlayerWindow.PresentAsync(player, startupWindow, cancellation);
                    using var acknowledgement = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true);
                    await acknowledgement.WriteLineAsync(LauncherProtocol.StartupShown.AsMemory(), cancellation);
                    await acknowledgement.FlushAsync(cancellation);
                    presented = true;
                    break;
                }
                if (update.kind == LauncherProtocol.Status) report(update);
            }
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new IOException("等待游戏客户端响应超时，请重试。");
        }
        finally
        {
            if (!presented && !player.HasExited)
            {
                try { player.Kill(); }
                catch (InvalidOperationException) when (player.HasExited) { }
                await player.WaitForExitAsync();
            }
            if (presented || reportedFailure || cancellation.IsCancellationRequested) cache.EndStart(journal!);
        }
    }

    private sealed class BaseClient
    {
        public int launcherProtocol { get; set; }
        public string kind { get; set; } = "";
        public string status { get; set; } = "";
        public string target { get; set; } = "";
        public bool businessDllExcluded { get; set; }
        public string baseBuildGuid { get; set; } = "";
        public string unityVersion { get; set; } = "";
        public int bootstrapApiVersion { get; set; }
        public string publisherKeySha256 { get; set; } = "";
        public string launcherManifestUrl { get; set; } = "";
        public string companyName { get; set; } = "";
        public string productName { get; set; } = "";
    }
}
