using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using QiDao.Bootstrap.CodeUpdate;

namespace QiDao.Launcher;

public partial class MainWindow : Window
{
    private readonly string[] backgrounds;
    private readonly string? clientPath;
    private int backgroundIndex;
    private CancellationTokenSource? attempt;
    private bool closing;

    public MainWindow()
    {
        InitializeComponent();

        var artDirectory = Path.Combine(AppContext.BaseDirectory, "Art");
        backgrounds = Directory.Exists(artDirectory)
            ? Directory.GetFiles(artDirectory, "*.jpg")
                .OrderBy(path => Path.GetFileName(path) != "齐道加载背景.jpg")
                .ThenBy(path => path, StringComparer.Ordinal)
                .ToArray()
            : Array.Empty<string>();

        ShowBackground(0);
        clientPath = ResolveClientPath(Environment.GetCommandLineArgs());
        if (clientPath == null)
        {
            ShowPreview(PreviewStage.Downloading);
        }
        else
        {
            Title = "齐道启动器";
            CaptionText.Text = "齐道启动器";
            ShowStatus("正在检查更新", "", -1);
            Loaded += BeginStartup;
        }
    }

    private static string? ResolveClientPath(string[] args)
    {
        if (Array.IndexOf(args, "--preview") >= 0) return null;
        var index = Array.IndexOf(args, "--client");
        if (index >= 0) return index + 1 < args.Length ? args[index + 1] : "";
        var installed = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "齐道.exe"));
        return File.Exists(installed) ? installed : null;
    }

    private void BeginStartup(object sender, RoutedEventArgs e)
    {
        Loaded -= BeginStartup;
        _ = StartGameAsync();
    }

    private async Task StartGameAsync()
    {
        if (attempt != null || clientPath == null) return;
        using var run = new CancellationTokenSource();
        attempt = run;
        ShowStatus("正在检查更新", "", -1);
        var succeeded = false;
        try
        {
            using var startupHost = NativePlayerWindow.CreateStartupHost(new WindowInteropHelper(this).Handle);
            var startupWindow = startupHost.Handle;
            await Task.Run(() => LauncherExecution.RunAsync(Path.GetFullPath(clientPath), startupWindow, update =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (attempt == run && !closing) ShowStatus(update.message, update.detail, update.progress);
                }), run.Token));
            succeeded = true;
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!closing) ShowError(error.Message);
        }
        finally
        {
            attempt = null;
            if (succeeded || closing) Close();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (attempt != null)
        {
            e.Cancel = true;
            closing = true;
            attempt.Cancel();
            ShowStatus("正在退出", "", -1);
        }
        base.OnClosing(e);
    }

    private void ShowBackground(int offset)
    {
        if (backgrounds.Length == 0)
            return;

        backgroundIndex = (backgroundIndex + offset + backgrounds.Length) % backgrounds.Length;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(backgrounds[backgroundIndex], UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        Backdrop.Source = image;
    }

    private void ShowPreview(PreviewStage stage)
    {
        if (stage == PreviewStage.Failed)
        {
            ShowError("与更新服务器的连接中断，请重试。");
            return;
        }
        (string Text, string Detail, double Percent) preview = stage switch
        {
            PreviewStage.Checking => ("正在检查版本", "", -1),
            PreviewStage.Downloading => ("正在下载更新", "126.4 MB / 208.0 MB", 60.8),
            PreviewStage.Verifying => ("正在校验资源", "72 / 120 个资源包", 60),
            PreviewStage.Ready => ("即将进入游戏", "", 100),
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        };

        ShowStatus(preview.Text, preview.Detail, preview.Percent < 0 ? -1 : preview.Percent / 100);
    }

    private void ShowStatus(string message, string detail, double progress)
    {
        StatusText.Text = message;
        MetricText.Text = detail;
        Progress.IsIndeterminate = progress < 0;
        Progress.Value = Math.Clamp(progress, 0, 1) * 100;
        Progress.Visibility = Visibility.Visible;
        ErrorActions.Visibility = Visibility.Collapsed;
    }

    private void ShowError(string message)
    {
        StatusText.Text = "启动失败";
        MetricText.Text = "";
        ErrorDetail.Text = message;
        Progress.Visibility = Visibility.Collapsed;
        ErrorActions.Visibility = Visibility.Visible;
    }

    private void HandlePreviewKey(object sender, KeyEventArgs e)
    {
        if (clientPath != null) return;
        switch (e.Key)
        {
            case Key.Left: ShowBackground(-1); break;
            case Key.Right: ShowBackground(1); break;
            case Key.D1: ShowPreview(PreviewStage.Checking); break;
            case Key.D2: ShowPreview(PreviewStage.Downloading); break;
            case Key.D3: ShowPreview(PreviewStage.Verifying); break;
            case Key.D4: ShowPreview(PreviewStage.Ready); break;
            case Key.D5: ShowPreview(PreviewStage.Failed); break;
            default: return;
        }
        e.Handled = true;
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void ToggleMaximizeWindow(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void RetryPreview(object sender, RoutedEventArgs e)
    {
        if (clientPath == null) ShowPreview(PreviewStage.Checking);
        else _ = StartGameAsync();
    }

    private enum PreviewStage { Checking, Downloading, Verifying, Ready, Failed }
}
