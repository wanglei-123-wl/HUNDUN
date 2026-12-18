using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QiDao.Bootstrap.CodeUpdate;

namespace QiDao.Launcher;

internal sealed class LauncherPublication(HttpClient http, CodeUpdateConfiguration config, CodeUpdateCache cache)
{
    internal static readonly JsonSerializerOptions Fields = new() { IncludeFields = true };

    public async Task<LaunchChoice> GetAsync(Action<LauncherMessage> report, CancellationToken cancellation)
    {
        cache.RecoverAbandonedStarts(json => JsonSerializer.Deserialize<CodeStartJournal>(json, Fields)!);
        var publication = CodeUpdateProtocol.ManifestUri(config);
        try
        {
            report(Status("正在检查更新"));
            var request = new UriBuilder(publication);
            var query = request.Query.TrimStart('?');
            request.Query = (query.Length == 0 ? "" : query + "&") + "code_check=" + Guid.NewGuid().ToString("N");
            var envelope = Encoding.UTF8.GetString(await DownloadAsync(request.Uri, 65536, null, cancellation));
            var release = ReadRelease(envelope);
            if (release.sequence < cache.ReadState().highestSequence || cache.IsFailed(release.releaseId))
                throw new InvalidDataException("此更新版本已失效或启动失败。");

            byte[]? code = null;
            try { code = ReadCachedCode(release); }
            catch (Exception error) when (error is IOException or InvalidDataException) { }
            if (code == null)
            {
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        code = await DownloadAsync(new Uri(publication, release.codePath), release.codeBytes,
                            count => report(Status("正在下载游戏更新", $"{FormatSize(count)} / {FormatSize(release.codeBytes)}",
                                (float)count / release.codeBytes)), cancellation);
                        CodeUpdateProtocol.VerifyCodeBytes(release, code);
                        cache.Store(release, envelope, code);
                        break;
                    }
                    catch (Exception) when (attempt == 0 && !cancellation.IsCancellationRequested) { }
                }
            }
            else cache.StoreManifest(release, envelope);
            return new LaunchChoice(release, code, false);
        }
        catch (Exception error) when (!cancellation.IsCancellationRequested)
        {
            var state = cache.ReadState();
            foreach (var id in new[] { state.readyRelease, state.activeRelease, state.previousReadyRelease, state.previousRelease }.Distinct())
            {
                cancellation.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(id) || cache.IsFailed(id)) continue;
                try
                {
                    var release = ReadRelease(File.ReadAllText(cache.EnvelopePath(id)));
                    if (release.releaseId != id) continue;
                    var code = ReadCachedCode(release);
                    report(Status("正在准备已验证的本地版本"));
                    return new LaunchChoice(release, code, true);
                }
                catch (Exception) when (!cancellation.IsCancellationRequested) { }
            }
            throw new IOException("无法检查更新，且没有可用的已验证本地版本。请检查网络后重试。", error);
        }
    }

    private CodeRelease ReadRelease(string envelope)
    {
        var signed = JsonSerializer.Deserialize<SignedCodeEnvelope>(envelope, Fields);
        var bytes = CodeUpdateProtocol.VerifyEnvelope(signed!, config.publicKeyXml);
        var release = JsonSerializer.Deserialize<CodeRelease>(bytes, Fields)!;
        CodeUpdateProtocol.Validate(release, config);
        CodeUpdateProtocol.ValidateResourceBinding(release);
        return release;
    }

    private byte[] ReadCachedCode(CodeRelease release)
    {
        var path = cache.CodePath(release);
        if (new FileInfo(path).Length != release.codeBytes) throw new InvalidDataException("Cached code length differs.");
        var code = File.ReadAllBytes(path);
        CodeUpdateProtocol.VerifyCodeBytes(release, code);
        return code;
    }

    private async Task<byte[]> DownloadAsync(Uri uri, long limit, Action<long>? progress, CancellationToken cancellation)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timer.CancelAfter(TimeSpan.FromSeconds(config.requestTimeoutSeconds));
        var token = timer.Token;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("更新文件超过清单限制。");
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[65536];
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory(), token)) > 0)
        {
            if (output.Length + count > limit) throw new InvalidDataException("更新文件超过清单限制。");
            output.Write(buffer, 0, count);
            progress?.Invoke(output.Length);
        }
        return output.ToArray();
    }

    internal static LauncherMessage Status(string text, string detail = "", float progress = -1)
        => new() { kind = LauncherProtocol.Status, message = text, detail = detail, progress = progress };

    private static string FormatSize(long bytes) => bytes >= 1048576 ? $"{bytes / 1048576d:0.0} MB" : $"{bytes / 1024d:0.0} KB";
}

internal sealed record LaunchChoice(CodeRelease Release, byte[] Code, bool Recovery);
