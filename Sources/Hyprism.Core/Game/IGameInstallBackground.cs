// Copyright (C) 2026 Hyprism Launcher
// SPDX-License-Identifier: GPL-3.0-only

namespace Hyprism.Core.Game;

/// <summary>Optional platform lifecycle support for an active game installation.</summary>
public interface IGameInstallBackground
{
    /// <summary>Keep an active install alive until the returned scope is disposed.</summary>
    /// <param name="instanceId">The instance being installed or updated.</param>
    /// <returns>A scope releasing the platform resources when disposed.</returns>
    IDisposable Begin(string instanceId);

    /// <summary>Whether it is appropriate to open the game UI now.</summary>
    bool CanAutoLaunch { get; }
}
