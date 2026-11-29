<!--
Copyright (C) 2026 Hyprism Launcher
SPDX-License-Identifier: GPL-3.0-only
-->

# Mobile beta acceptance checklist

Baseline for the next complete Android build: package 24, commit `e71720c330481dfe5c128d33fc2d9a32b68cef43`, run 46293742866. The old successful run 46288430996 is an early test artifact, not the current feature set. Do not overwrite or uninstall an existing app containing game data simply to bypass a signing mismatch.

## Build gates

- [ ] Android APK workflow successful for the intended commit; record run ID and SHA-256.
- [ ] Core and desktop CI tests complete successfully.
- [ ] Java source check succeeds (only compilation of Java and shell syntax, not an APK or a device test).
- [ ] Verify persistent signing certificate before testing upgrades.
- [ ] Verify distribution rights and notices before any public release.

## Device smoke test

Record device model, Android version, chipset/GPU, RAM, free storage, APK version, and reproduction steps. Do not include credentials, account tokens, or private addresses in logs shared publicly.

- [ ] Fresh install without removing an existing app with worlds.
- [ ] Launcher opens; Russian labels, navigation and touch dialogs fit screen.
- [ ] Sign in with a legitimate account; download the supported game build; interrupt and resume.
- [ ] Game reaches main menu. Record renderer and any graphics artifacts.
- [ ] Create a disposable local world, play, leave normally, reopen and confirm progress retained.
- [ ] Check pre-generation skip and interruption using a disposable world.
- [ ] Test touch schemes, orientation, haptic toggle and HUD.
- [ ] Check FPS caps and graphics presets; avoid deliberately overheating the device.
- [ ] Import a trusted compatible mod and verify its dependencies. Back up before replacing it.
- [ ] Export, import and duplicate a disposable world; check both original and copy.
- [ ] Join an authorized community server; DNS success alone is not a connectivity test.
- [ ] Update with matching signing certificate and confirm worlds/account/mods remain.
- [ ] Test on representative Adreno and Mali devices before claiming support; no guaranteed FPS on 4–6 GB phones.

## Release decision

Only publish a test prerelease after the exact APK passes agreed device checks and the maintainer verifies the rights to all distributed assets. The latest-release updater excludes prereleases. Record known limitations and failed checks; do not report a stable release on compilation alone.
