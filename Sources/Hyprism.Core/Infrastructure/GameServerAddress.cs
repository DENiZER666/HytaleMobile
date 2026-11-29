// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Hyprism.Core.Infrastructure;

/// <summary>Parses a game server address without making any network requests.</summary>
public static class GameServerAddress
{
    /// <summary>Validates a host and optional port and normalizes the address.</summary>
    /// <param name="value">The user-provided address.</param>
    /// <param name="address">The canonical address, including the port if supplied.</param>
    /// <param name="host">The canonical host without brackets or port.</param>
    /// <returns>True when the address is valid.</returns>
    public static bool TryParse(string? value, out string address, out string host)
    {
        address = host = string.Empty;
        var input = value?.Trim() ?? string.Empty;
        if (input.Length == 0 || input.Length > 260 ||
            input.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) ||
            input.IndexOfAny(['/', '\\', '@', '?', '#', '%']) >= 0)
            return false;

        string candidate;
        string? port = null;
        if (input.StartsWith("[", StringComparison.Ordinal))
        {
            int end = input.IndexOf(']');
            if (end < 0) return false;
            candidate = input[1..end];
            if (!IPAddress.TryParse(candidate, out var v6) ||
                v6.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            if (end + 1 < input.Length)
            {
                if (input[end + 1] != ':') return false;
                port = input[(end + 2)..];
            }
        }
        else if (IPAddress.TryParse(input, out var literal) &&
                 literal.AddressFamily == AddressFamily.InterNetworkV6)
            candidate = input;
        else
        {
            int colon = input.IndexOf(':');
            candidate = colon < 0 ? input : input[..colon];
            if (colon >= 0) port = input[(colon + 1)..];
        }

        int number = 0;
        if (port is not null &&
            (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out number) ||
             number is < 1 or > 65535))
            return false;

        if (IPAddress.TryParse(candidate, out var ip))
        {
            if (ip.AddressFamily == AddressFamily.InterNetwork &&
                !string.Equals(candidate, ip.ToString(), StringComparison.Ordinal))
                return false; // no shortened, octal or hexadecimal IPv4 notation
            host = ip.ToString();
            address = ip.AddressFamily == AddressFamily.InterNetworkV6 && port is not null
                ? "[" + host + "]" : host;
        }
        else
        {
            if (candidate.Contains(':') || candidate.Contains('[') || candidate.Contains(']') ||
                candidate.All(c => char.IsAsciiDigit(c) || c == '.'))
                return false;
            try { host = new IdnMapping().GetAscii(candidate.TrimEnd('.')).ToLowerInvariant(); }
            catch (ArgumentException) { return false; }
            if (host.Length is < 1 or > 253 || Uri.CheckHostName(host) != UriHostNameType.Dns ||
                host.Split('.').Any(label => label.Length is < 1 or > 63 ||
                    label.StartsWith('-') || label.EndsWith('-') ||
                    label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
                return false;
            address = host;
        }
        if (port is not null) address += ":" + number.ToString(CultureInfo.InvariantCulture);
        return true;
    }
}
