<!--
Copyright (C) 2026 Hyprism Launcher
SPDX-License-Identifier: GPL-3.0-only
-->
# Android compatibility policy

The launcher manifest still permits Android 9+, but native client and server components are built for Android API 30. The game setup screens reject Android 9 and 10 with a localized explanation rather than attempt an unsupported native launch. This is a conservative build-floor policy, not proof that all Android 11+ devices work.

Required: ARM64 user space, declared OpenGL ES 3.2 where known, adequate free storage and memory. Android version and declared GLES are prerequisites, not a benchmark. The actual renderer is recorded after SDL initializes. No GPU-vendor allowlist or claim of Mali/Adreno parity.

Test matrix: Android 11, 13, 15 and 16; Adreno and Mali; representative 4/6/8+ GB RAM phones. Verify initial launch, menu, textures, shadows, world creation and safe exit, touch input, thermal limits and server connection. Test recovery separately; record actual GPU, FPS and errors without credentials.
