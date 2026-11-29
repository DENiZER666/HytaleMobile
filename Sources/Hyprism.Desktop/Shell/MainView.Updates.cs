// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Hyprism.Desktop.Shell;

public sealed partial class MainView
{
    private const string UpdateRepo = "DENiZER666/HytaleMobile";
    private const long MaxApkBytes = 512L * 1024 * 1024;
    private static readonly HttpClient UpdateHttp = new() { Timeout = Timeout.InfiniteTimeSpan };
    private sealed record MobileRelease(Uri Apk, long VersionCode, string VersionName, string Sha256, long Size, string Notes);
    private MobileRelease? _mobileRelease;

    private static Uri ReleaseAsset(JsonElement release, string name)
    {
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name) continue;
            var uri = new Uri(asset.GetProperty("browser_download_url").GetString()!);
            if (uri.Scheme != "https" || uri.Host != "github.com" ||
                !uri.AbsolutePath.StartsWith("/" + UpdateRepo + "/releases/download/", StringComparison.Ordinal))
                throw new InvalidDataException("Unexpected release asset URL");
            return uri;
        }
        throw new InvalidDataException("Missing release asset: " + name);
    }

    private static async Task<JsonDocument> ReadUpdateJsonAsync(Uri uri, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("HytaleMobile-Updater/1.0");
        using var response = await UpdateHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await input.ReadAsync(buffer.AsMemory(), token)) != 0)
        {
            if (output.Length + n > 1024 * 1024) throw new InvalidDataException("Update metadata too large");
            output.Write(buffer, 0, n);
        }
        return JsonDocument.Parse(output.ToArray());
    }

    private async void OnCheckMobileUpdateClicked(object? sender, RoutedEventArgs args)
    {
#if ANDROID
        MobileUpdateCheckButton.IsEnabled = false;
        MobileUpdateDownloadButton.IsEnabled = false;
        _mobileRelease = null;
        MobileUpdateStatus.Text = ServerText("Checking GitHub releases…", "Проверка релизов GitHub…");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var release = await ReadUpdateJsonAsync(new Uri("https://api.github.com/repos/" + UpdateRepo + "/releases/latest"), timeout.Token);
            var apk = ReleaseAsset(release.RootElement, "HytaleMobile-ARM64.apk");
            using var manifest = await ReadUpdateJsonAsync(ReleaseAsset(release.RootElement, "mobile-update.json"), timeout.Token);
            var m = manifest.RootElement;
            var version = m.GetProperty("versionCode").GetInt64();
            var name = m.GetProperty("versionName").GetString() ?? "";
            var size = m.GetProperty("size").GetInt64();
            var hash = m.GetProperty("sha256").GetString() ?? "";
            var context = global::Android.App.Application.Context;
            var pm = context.PackageManager!;
            var installed = pm.GetPackageInfo(context.PackageName!, (global::Android.Content.PM.PackageInfoFlags)0)!;
            if (m.GetProperty("packageName").GetString() != context.PackageName ||
                hash.Length != 64 || !hash.All(Uri.IsHexDigit) || size <= 0 || size > MaxApkBytes ||
                version <= 0 || version > int.MaxValue)
                throw new InvalidDataException("Invalid update manifest");
            if (version <= installed.LongVersionCode)
            {
                MobileUpdateStatus.Text = ServerText("No newer published release.", "Новой опубликованной версии нет.");
                return;
            }
            var notes = release.RootElement.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                ? body.GetString() ?? "" : "";
            if (notes.Length > 1800) notes = notes[..1800] + "…";
            _mobileRelease = new(apk, version, name, hash, size, notes);
            MobileUpdateStatus.Text = ServerText("Available version: ", "Доступна версия: ") + name + $" ({size / 1048576.0:F1} MiB)\n" + notes;
            MobileUpdateDownloadButton.IsEnabled = true;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            MobileUpdateStatus.Text = ServerText("No published release or update manifest yet.", "Опубликованного релиза или манифеста обновления пока нет.");
        }
        catch (Exception ex)
        {
            MobileUpdateStatus.Text = ServerText("Update check failed: ", "Ошибка проверки обновления: ") + ex.GetType().Name;
        }
        finally { MobileUpdateCheckButton.IsEnabled = true; }
#endif
    }

#if ANDROID
    private static string[] CertificateHashes(global::Android.Content.PM.PackageInfo info)
        => (info.Signatures ?? []).Select(s => Convert.ToHexString(SHA256.HashData(s.ToByteArray()!)))
            .OrderBy(s => s, StringComparer.Ordinal).ToArray();
#endif

    private async void OnDownloadMobileUpdateClicked(object? sender, RoutedEventArgs args)
    {
#if ANDROID
        if (_mobileRelease is not { } release) return;
        MobileUpdateDownloadButton.IsEnabled = false;
        MobileUpdateCheckButton.IsEnabled = false;
        string? temp = null;
        try
        {
            var context = global::Android.App.Application.Context;
            var cache = context.CacheDir!.AbsolutePath;
            using var storageStats = new global::Android.OS.StatFs(cache);
            if (storageStats.AvailableBytes < release.Size + 32L * 1024 * 1024)
                throw new IOException("Insufficient space for APK");
            temp = Path.Combine(cache, "update-" + Guid.NewGuid().ToString("N") + ".apk");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            var token = timeout.Token;
            MobileUpdateStatus.Text = ServerText("Downloading APK…", "Загрузка APK…");
            using (var request = new HttpRequestMessage(HttpMethod.Get, release.Apk))
            {
                request.Headers.UserAgent.ParseAdd("HytaleMobile-Updater/1.0");
                using var response = await UpdateHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long total = 0;
                int n;
                while ((n = await input.ReadAsync(buffer.AsMemory(), token)) != 0)
                {
                    if (n > release.Size - total) throw new InvalidDataException("Unexpected APK size");
                    await output.WriteAsync(buffer.AsMemory(0, n), token);
                    hash.AppendData(buffer, 0, n);
                    total += n;
                }
                if (total != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("APK checksum mismatch");
            }
            var pm = context.PackageManager!;
            var flags = global::Android.Content.PM.PackageInfoFlags.Signatures;
            var current = pm.GetPackageInfo(context.PackageName!, flags)!;
            var candidate = pm.GetPackageArchiveInfo(temp, flags);
            if (candidate is null || candidate.PackageName != current.PackageName ||
                candidate.LongVersionCode != release.VersionCode || candidate.LongVersionCode <= current.LongVersionCode)
                throw new InvalidDataException("APK package or version mismatch");
            var currentCerts = CertificateHashes(current);
            var newCerts = CertificateHashes(candidate);
            if (currentCerts.Length == 0 || !currentCerts.SequenceEqual(newCerts))
            {
                MobileUpdateStatus.Text = ServerText("Signing certificate differs. Do not uninstall your existing app to update.",
                    "Сертификат подписи отличается. Не удаляйте установленное приложение ради обновления.");
                return;
            }
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null || !storage.CanSave) throw new IOException("File export unavailable");
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = "HytaleMobile-" + release.VersionCode + ".apk",
                DefaultExtension = "apk",
                FileTypeChoices = [new FilePickerFileType("APK") { Patterns = ["*.apk"], MimeTypes = ["application/vnd.android.package-archive"] }]
            });
            if (file is null)
            {
                MobileUpdateStatus.Text = ServerText("Export cancelled.", "Сохранение отменено.");
                return;
            }
            using (file)
            {
                await using var input = File.OpenRead(temp);
                await using var output = await file.OpenWriteAsync();
                if (output.CanSeek) output.SetLength(0);
                await input.CopyToAsync(output);
            }
            MobileUpdateStatus.Text = ServerText(
                "APK exported. Checksum and certificate match. Open it in Android to confirm installation. Android verifies the signature again.",
                "APK сохранён. Контрольная сумма и сертификат совпадают. Откройте APK в Android и подтвердите установку. Android повторно проверит подпись.");
        }
        catch (Exception ex)
        {
            MobileUpdateStatus.Text = ServerText("Download or verification failed: ", "Ошибка загрузки или проверки: ") + ex.GetType().Name;
        }
        finally
        {
            if (temp is not null) try { File.Delete(temp); } catch (IOException) { }
            MobileUpdateCheckButton.IsEnabled = true;
            MobileUpdateDownloadButton.IsEnabled = _mobileRelease is not null;
        }
#endif
    }
}
