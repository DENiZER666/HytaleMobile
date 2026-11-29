// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Hyprism.Desktop.Shell;

public sealed partial class MainView
{
    private sealed record ServerBookmark(string Name, string Address, DateTimeOffset? LastCopied = null)
    {
        public override string ToString() => $"{Name}  ·  {Address}";
    }

    private List<ServerBookmark> _serverBookmarks = [];
    private string? _editingAddress;
    private CancellationTokenSource? _serverDnsCancellation;
    private static string ServersFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Hyprism", "mobile-servers.json");

    private static string ServerText(string en, string ru)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? ru : en;

    private void InitializeServerBookmarksLabels()
    {
        PhoneServersNavLabel.Text = ServerText("Servers", "Серверы");
        ServerBookmarksTitle.Text = ServerText("Saved servers", "Избранные серверы");
        ServerBookmarksHint.Text = ServerText(
            "Save community server addresses here. Launch Hytale and enter the address in its Servers menu. Account requirements are unchanged.",
            "Сохраняйте адреса серверов сообщества. Запустите Hytale и введите адрес в меню серверов игры. Требования к аккаунту не меняются.");
        ServerNameInput.Watermark = ServerText("Server name", "Название сервера");
        ServerAddressInput.Watermark = ServerText("Host or host:port", "Адрес или адрес:порт");
        ServerAddButton.Content = ServerText("Save server", "Сохранить сервер");
        ServerCloseButton.Content = ServerText("Close", "Закрыть");
        ServerCopyButton.Content = ServerText("Copy address", "Копировать адрес");
        ServerCheckButton.Content = ServerText("Network diagnostics", "Диагностика сети");
        ServerEditButton.Content = ServerText("Edit", "Изменить");
        ServerCancelEditButton.Content = ServerText("Cancel edit", "Отменить изменение");
        ServerRecentLabel.Text = ServerText("Recently copied (not connection history)", "Последние скопированные адреса (не история подключений)");
        ServerRemoveButton.Content = ServerText("Remove", "Удалить");
    }

    private void OnOpenServersClicked(object? sender, RoutedEventArgs args)
    {
        InitializeServerBookmarksLabels();
        _serverDnsCancellation?.Cancel();
        _serverDnsCancellation = null;
        ServerCheckButton.IsEnabled = true;
        ServerBookmarksStatus.Text = "";
        ResetServerEditor();
        try
        {
            _serverBookmarks = [];
            if (File.Exists(ServersFile))
            {
                if (new FileInfo(ServersFile).Length > 1024 * 1024)
                    throw new InvalidDataException("Bookmark file exceeds size limit");
                var saved = JsonSerializer.Deserialize<List<ServerBookmark>>(File.ReadAllText(ServersFile)) ?? [];
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in saved)
                {
                    if (item is null || !TryServerAddress(item.Address ?? "", out var normalized, out _) ||
                        !seen.Add(normalized)) continue;
                    var name = new string((item.Name ?? "").Where(c => !char.IsControl(c)).Take(80).ToArray()).Trim();
                    _serverBookmarks.Add(item with { Address = normalized, Name = name.Length == 0 ? normalized : name });
                    if (_serverBookmarks.Count >= 500) break;
                }
            }
        }
        catch (Exception ex)
        {
            _serverBookmarks = [];
            ServerBookmarksStatus.Text = ServerText("Cannot load bookmarks: ", "Не удалось загрузить список: ") + ex.Message;
        }
        RefreshServerBookmarks();
        ServerBookmarksOverlay.IsVisible = true;
    }

    private void OnCloseServersClicked(object? sender, RoutedEventArgs args)
    {
        _serverDnsCancellation?.Cancel();
        _serverDnsCancellation = null;
        ServerCheckButton.IsEnabled = true;
        ServerBookmarksOverlay.IsVisible = false;
    }

    private void ResetServerEditor()
    {
        _editingAddress = null;
        ServerNameInput.Text = "";
        ServerAddressInput.Text = "";
        ServerAddButton.Content = ServerText("Save server", "Сохранить сервер");
        ServerCancelEditButton.IsVisible = false;
    }

    private void OnEditServerClicked(object? sender, RoutedEventArgs args)
    {
        if (ServerBookmarkList.SelectedItem is not ServerBookmark item) return;
        _editingAddress = item.Address;
        ServerNameInput.Text = item.Name;
        ServerAddressInput.Text = item.Address;
        ServerAddButton.Content = ServerText("Save changes", "Сохранить изменения");
        ServerCancelEditButton.IsVisible = true;
    }

    private void OnCancelServerEditClicked(object? sender, RoutedEventArgs args) => ResetServerEditor();

    private void RefreshServerBookmarks()
    {
        var selected = (ServerBookmarkList.SelectedItem as ServerBookmark)?.Address;
        ServerBookmarkList.ItemsSource = _serverBookmarks.ToArray();
        ServerBookmarkList.SelectedItem = _serverBookmarks.FirstOrDefault(x => x.Address == selected)
            ?? _serverBookmarks.FirstOrDefault();
        ServerRecentList.Text = string.Join("\n", _serverBookmarks.Where(x => x.LastCopied.HasValue)
            .OrderByDescending(x => x.LastCopied).Take(3)
            .Select(x => x.Address + " · " + x.LastCopied!.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
    }

    private static bool TryServerAddress(string value, out string address, out string host)
        => Hyprism.Core.Infrastructure.GameServerAddress.TryParse(value, out address, out host);

    private void SaveServerBookmarks(List<ServerBookmark> next)
    {
        var file = ServersFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(next));
            File.Move(temp, file, overwrite: true);
            _serverBookmarks = next;
            RefreshServerBookmarks();
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private void OnAddServerClicked(object? sender, RoutedEventArgs args)
    {
        if (!TryServerAddress(ServerAddressInput.Text ?? "", out var address, out _))
        {
            ServerBookmarksStatus.Text = ServerText("Invalid server address or port.", "Некорректный адрес или порт.");
            return;
        }
        if (_serverBookmarks.Any(x => !string.Equals(x.Address, _editingAddress, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Address, address, StringComparison.OrdinalIgnoreCase)))
        {
            ServerBookmarksStatus.Text = ServerText("This server is already saved.", "Этот сервер уже сохранён.");
            return;
        }
        try
        {
            var name = new string((ServerNameInput.Text ?? "").Where(c => !char.IsControl(c)).Take(80).ToArray()).Trim();
            if (_editingAddress is null && _serverBookmarks.Count >= 500)
            {
                ServerBookmarksStatus.Text = ServerText("Bookmark limit reached.", "Достигнут лимит сохранённых серверов.");
                return;
            }
            var previous = _serverBookmarks.FirstOrDefault(x => x.Address == _editingAddress);
            var bookmark = new ServerBookmark(name.Length == 0 ? address : name, address, previous?.LastCopied);
            SaveServerBookmarks(previous is null ? [.. _serverBookmarks, bookmark] :
                _serverBookmarks.Select(x => x == previous ? bookmark : x).ToList());
            ResetServerEditor();
            ServerBookmarksStatus.Text = ServerText("Server saved.", "Сервер сохранён.");
        }
        catch (Exception ex) { ServerBookmarksStatus.Text = ex.Message; }
    }

    private async void OnCopyServerClicked(object? sender, RoutedEventArgs args)
    {
        if (ServerBookmarkList.SelectedItem is not ServerBookmark item) return;
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null) return;
            await clipboard.SetTextAsync(item.Address);
            try
            {
                SaveServerBookmarks(_serverBookmarks.Select(x => x.Address == item.Address ?
                    x with { LastCopied = DateTimeOffset.UtcNow } : x).ToList());
            }
            catch (IOException) { /* clipboard already succeeded */ }
            ServerBookmarksStatus.Text = ServerText("Address copied. Enter it in the game's Servers menu.",
                "Адрес скопирован. Вставьте его в меню серверов игры.");
        }
        catch (Exception ex) { ServerBookmarksStatus.Text = ex.Message; }
    }

    private string GetNetworkSummary()
    {
        if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())
            return ServerText("No available network interface.", "Нет доступного сетевого интерфейса.");
#if ANDROID
        try
        {
            var context = global::Android.App.Application.Context;
            var manager = context.GetSystemService(global::Android.Content.Context.ConnectivityService) as global::Android.Net.ConnectivityManager;
            var network = manager?.ActiveNetwork;
            var caps = network is null ? null : manager?.GetNetworkCapabilities(network);
            if (caps is null) return ServerText("No active Android network.", "Нет активной сети Android.");
            var transports = new List<string>();
            if (caps.HasTransport(global::Android.Net.TransportType.Wifi)) transports.Add("Wi-Fi");
            if (caps.HasTransport(global::Android.Net.TransportType.Cellular)) transports.Add(ServerText("Mobile", "Мобильная сеть"));
            if (caps.HasTransport(global::Android.Net.TransportType.Vpn)) transports.Add("VPN");
            if (caps.HasTransport(global::Android.Net.TransportType.Ethernet)) transports.Add("Ethernet");
            var validated = caps.HasCapability(global::Android.Net.NetCapability.Validated);
            return string.Join(" / ", transports) + " · " + (validated ?
                ServerText("Internet validated by Android", "Android подтвердил доступ в интернет") :
                ServerText("Internet not validated; local servers may still work", "Интернет не подтверждён; локальные серверы могут работать"));
        }
        catch (Exception) { }
#endif
        return ServerText("Network interface available.", "Сетевой интерфейс доступен.");
    }

    private async void OnCheckServerClicked(object? sender, RoutedEventArgs args)
    {
        if (ServerBookmarkList.SelectedItem is not ServerBookmark item ||
            !TryServerAddress(item.Address, out _, out var host)) return;
        _serverDnsCancellation?.Cancel();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        _serverDnsCancellation = timeout;
        ServerCheckButton.IsEnabled = false;
        ServerBookmarksStatus.Text = ServerText("Resolving address…", "Проверка адреса…");
        string network = "";
        var watch = Stopwatch.StartNew();
        bool IsCurrent() => ReferenceEquals(_serverDnsCancellation, timeout) && ServerBookmarksOverlay.IsVisible;
        try
        {
            network = GetNetworkSummary();
            var literal = IPAddress.TryParse(host, out var ip);
            var addresses = literal ? new[] { ip! } : await Dns.GetHostAddressesAsync(host, timeout.Token);
            watch.Stop();
            if (!IsCurrent()) return;
            var family = string.Join(" / ", addresses.Select(a => a.AddressFamily == AddressFamily.InterNetwork ? "IPv4" : "IPv6").Distinct());
            ServerBookmarksStatus.Text = item.Address + "\n" + network + "\n" +
                (addresses.Length == 0 ? ServerText("No DNS address.", "DNS не вернул адрес.") :
                string.Join(", ", addresses.Take(3).Select(a => a.ToString())) + " · " + family + "\n" +
                (literal ? ServerText("Literal IP; DNS not required.", "IP-адрес; DNS не требуется.") :
                    ServerText("DNS lookup: ", "Разрешение DNS: ") + watch.ElapsedMilliseconds + " ms")) + "\n" +
                ServerText("Hytale uses QUIC/UDP. DNS success is not a game-server ping, and does not prove availability or authentication.",
                    "Hytale использует QUIC/UDP. Проверка DNS — не пинг игрового сервера и не подтверждает доступность или авторизацию.");
        }
        catch (OperationCanceledException)
        {
            if (!IsCurrent()) return;
            ServerBookmarksStatus.Text = network + "\n" + ServerText("DNS check timed out or was cancelled.", "Время проверки DNS истекло или проверка отменена.");
        }
        catch (SocketException ex)
        {
            if (!IsCurrent()) return;
            ServerBookmarksStatus.Text = network + "\n" + ServerText("DNS lookup failed: ", "Ошибка DNS: ") + ex.SocketErrorCode;
        }
        catch (Exception ex)
        {
            if (!IsCurrent()) return;
            ServerBookmarksStatus.Text = ServerText("Network check failed: ", "Ошибка проверки сети: ") + ex.GetType().Name;
        }
        finally
        {
            if (ReferenceEquals(_serverDnsCancellation, timeout))
            {
                _serverDnsCancellation = null;
                ServerCheckButton.IsEnabled = true;
            }
        }
    }

    private void OnRemoveServerClicked(object? sender, RoutedEventArgs args)
    {
        if (ServerBookmarkList.SelectedItem is not ServerBookmark item) return;
        try
        {
            SaveServerBookmarks(_serverBookmarks.Where(x => x != item).ToList());
            if (_editingAddress == item.Address) ResetServerEditor();
            ServerBookmarksStatus.Text = ServerText("Bookmark removed.", "Сервер удалён из списка.");
        }
        catch (Exception ex) { ServerBookmarksStatus.Text = ex.Message; }
    }
}
