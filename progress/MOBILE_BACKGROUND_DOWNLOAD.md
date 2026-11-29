<!--
Copyright (C) 2026 Hyprism Launcher
SPDX-License-Identifier: GPL-3.0-only
-->
# Background game installs

Android foreground data-sync service shares the existing managed installation task. A partial wake lock (bounded at six hours) is released on completion/service destruction. The notification has aggregate operation progress and opens the launcher; it does not contain account tokens or URLs. Automatic game launch after installing is deferred if the launcher is paused or the screen is off. Reopen the launcher and launch manually.

This is not a persistent worker across process death, force-stop, reboot or vendor battery restrictions. Existing cached partial downloads can be reused on retry where the server accepts ranges. Do not automatically request battery optimization exemptions. Target SDK stays unchanged. Real-device testing required: start fresh installation, lock screen for ten minutes, compare bytes, repeat with launcher minimized, cancel and verify service/wake lock release, disconnect Wi-Fi and retry, confirm no unexpected game activity opens while locked. Check notification permission and behavior on Android 11–16. 
