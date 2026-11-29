// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

using Hyprism.Core.Infrastructure;

namespace Hyprism.Core.Tests.Infrastructure;

public class GameServerAddressTests
{
    [Theory]
    [InlineData(" EXAMPLE.COM.:05520 ", "example.com:5520", "example.com")]
    [InlineData("192.168.1.2:5520", "192.168.1.2:5520", "192.168.1.2")]
    [InlineData("[2001:0db8:0:0::1]:5520", "[2001:db8::1]:5520", "2001:db8::1")]
    [InlineData("[::1]", "::1", "::1")]
    [InlineData("localhost", "localhost", "localhost")]
    [InlineData("bücher.example", "xn--bcher-kva.example", "xn--bcher-kva.example")]
    public void Canonicalizes(string input, string address, string host)
    {
        Assert.True(GameServerAddress.TryParse(input, out var actual, out var actualHost));
        Assert.Equal(address, actual);
        Assert.Equal(host, actualHost);
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("example.com:")]
    [InlineData("example.com:0")]
    [InlineData("example.com:65536")]
    [InlineData("example.com:abc")]
    [InlineData("user@example.com")]
    [InlineData("192.168.1")]
    [InlineData("127.000.0.1")]
    [InlineData("[127.0.0.1]:5520")]
    [InlineData("[::1]:")]
    [InlineData("example..com")]
    [InlineData("bad_host.example")]
    [InlineData("fe80::1%wlan0")]
    public void RejectsInvalidAddress(string input)
        => Assert.False(GameServerAddress.TryParse(input, out _, out _));
}
