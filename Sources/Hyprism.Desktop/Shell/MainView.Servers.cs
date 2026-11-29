// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace Hyprism.Desktop.Shell;

public sealed partial class MainView
{
    private sealed record ServerBookmark(string Name, string Address)
    {
        public override string ToString() => $"{Name}  ·  {Address}";
    }

    private List<ServerBookmark> _serverBookmarks = [];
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
        ServerCheckButton.Content = ServerText("Check DNS", "Проверить DNS");
        ServerRemoveButton.Content = ServerText("Remove", "Удалить");
    }

    private void OnOpenServersClicked(object? sender, RoutedEventArgs args)
    {
        InitializeServerBookmarksLabels();
        ServerBookmarksStatus.Text = "";
        try
        {
            _serverBookmarks = File.Exists(ServersFile)
                ? JsonSerializer.Deserialize<List<ServerBookmark>>(File.ReadAllText(ServersFile)) ?? []
                : [];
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
        => ServerBookmarksOverlay.IsVisible = false;

    private void RefreshServerBookmarks()
    {
        ServerBookmarkList.ItemsSource = _serverBookmarks.ToArray();
        if (_serverBookmarks.Count > 0) ServerBookmarkList.SelectedIndex = 0;
    }

    private static bool TryServerAddress(string value, out string address, out string host)
    {
        address = value.Trim();
        host = "";
        if (address.Length == 0 || address.Length > 260 ||
            address.Any(char.IsWhiteSpace) || address.Contains('/') || address.Contains('@') ||
            address.Contains('?') || address.Contains('#') || address.Contains('\\'))
            return false;
        if (IPAddress.TryParse(address, out var ip))
        {
            host = ip.ToString();
            return true;
        }
        string port = "";
        if (address.StartsWith("[", StringComparison.Ordinal))
        {
            var end = address.IndexOf(']');
            if (end < 0) return false;
            host = address[1..end];
            if (!IPAddress.TryParse(host, out _)) return false;
            if (end + 1 < address.Length)
            {
                if (address[end + 1] != ':') return false;
                port = address[(end + 2)..];
                if (port.Length == 0) return false;
            }
        }
        else
        {
            var colon = address.LastIndexOf(':');
            host = colon < 0 ? address : address[..colon];
            if (colon >= 0)
            {
                port = address[(colon + 1)..];
                if (port.Length == 0) return false;
            }
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown) return false;
        }
        return host.Length > 0 && (port.Length == 0 ||
            int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 65535);
    }

    private void SaveServerBookmarks(List<ServerBookmark> next)
    {
        var file = ServersFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".tmp";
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
        if (_serverBookmarks.Any(x => string.Equals(x.Address, address, StringComparison.OrdinalIgnoreCase)))
        {
            ServerBookmarksStatus.Text = ServerText("This server is already saved.", "Этот сервер уже сохранён.");
            return;
        }
        try
        {
            var name = (ServerNameInput.Text ?? "").Trim();
            SaveServerBookmarks([.. _serverBookmarks, new ServerBookmark(name.Length == 0 ? address : name, address)]);
            ServerNameInput.Text = "";
            ServerAddressInput.Text = "";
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
            ServerBookmarksStatus.Text = ServerText("Address copied.", "Адрес скопирован.");
        }
        catch (Exception ex) { ServerBookmarksStatus.Text = ex.Message; }
    }

    private async void OnCheckServerClicked(object? sender, RoutedEventArgs args)
    {
        if (ServerBookmarkList.SelectedItem is not ServerBookmark item ||
            !TryServerAddress(item.Address, out _, out var host)) return;
        ServerCheckButton.IsEnabled = false;
        ServerBookmarksStatus.Text = ServerText("Resolving address…", "Проверка адреса…");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var addresses = await Dns.GetHostAddressesAsync(host, timeout.Token);
            ServerBookmarksStatus.Text = item.Address + ": " +
                (addresses.Length == 0 ? ServerText("No DNS address.", "DNS не вернул адрес.") :
                string.Join(", ", addresses.Take(3).Select(x => x.ToString())) + "\n" +
                ServerText("DNS only; server availability and authentication are not checked.",
                    "Проверен только DNS, доступность сервера и авторизация не проверены."));
        }
        catch (Exception ex)
        {
            ServerBookmarksStatus.Text = ServerText("DNS lookup failed: ", "Ошибка DNS: ") + ex.Message;
        }
        finally { ServerCheckButton.IsEnabled = true; }
    }

    private void OnRemoveServerClicked(object? sender, RoutedEventArgs args)
    {
        if (ServerBookmarkList.SelectedItem is not ServerBookmark item) return;
        try
        {
            SaveServerBookmarks(_serverBookmarks.Where(x => x != item).ToList());
            ServerBookmarksStatus.Text = ServerText("Bookmark removed.", "Сервер удалён из списка.");
        }
        catch (Exception ex) { ServerBookmarksStatus.Text = ex.Message; }
    }
}
