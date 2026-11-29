<!--
Copyright (C) 2026 Hyprism Launcher
SPDX-License-Identifier: GPL-3.0-only
-->

# HytaleMobile: test APK builds and updates

The ARM64 workflow produces an APK, SHA-256 checksum, signing-certificate fingerprint, package metadata and source commit. Download the artifact from Actions only after the job succeeds.

## Persistent signing

To update an installed APK without uninstalling it, Android requires the same package identity and signing certificate, plus an appropriate version code. The build keeps org.hyprism.game and uses an increasing version code based on the workflow run number.

A repository administrator can create a dedicated test keystore locally using Java keytool:

```sh
keytool -genkeypair -keystore hytalemobile-test.keystore -storepass android -keypass android -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=HytaleMobile Test,O=Development,C=US"
base64 -w 0 hytalemobile-test.keystore
```

Store the base64 text in the repository's Settings → Secrets and variables → Actions → New repository secret, named ANDROID_DEBUG_KEYSTORE_BASE64. Keep the original keystore offline. Do not commit it or send it in chat. The fixed passwords are for the existing debug signing convention, not a public production signing service. Keep the private key secret.

Without the secret the workflow generates a temporary key. Builds signed with different keys cannot be installed over each other, including the upstream author's APK. Export world backups before uninstalling anything. A new APK can still be installed for first-time testing without this secret.

## Testing

1. Verify the artifact checksum and signing certificate.
2. Install on an ARM64 Android phone.
3. Sign in with a valid Hytale account and install the game.
4. Test launch, controls, FPS settings, mods and a copied test world.
5. Check diagnostics and test recovery without deleting saves.

The APK contains no proprietary game files. These steps do not guarantee compatibility with a particular handset or Hytale version.

## Launcher update channel

The workflow also emits mobile-update.json. After a successful build signed with the persistent key and device testing, a maintainer can publish a normal GitHub Release containing the matching HytaleMobile-ARM64.apk and mobile-update.json from that same artifact. The launcher reads the latest non-prerelease release, downloads to private cache, verifies the byte count, SHA-256, package name, newer version code and matching signing certificates, then offers APK export. Android's package installer performs its own final signature check and requires user confirmation. No automatic release publishing or silent installation is enabled. Do not publish temporary-key builds as updates.
