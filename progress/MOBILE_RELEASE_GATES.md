<!--
Copyright (C) 2026 Hyprism Launcher
SPDX-License-Identifier: GPL-3.0-only
-->
# Mobile beta release gates

Do not publish automatically. The last known fully compiled and scanned package 24 (run 46293742866 / scan 46295458345) had zero infected files, but a scanner bytecode timeout. Package 26 compiled (run 46296062741); package 29 failed CI on CS1591 (missing XML comment), corrected in package 30. Later builds require fresh validation.

The release-draft workflow requires a successful main-branch APK build, matching scan run and SHA-256, zero infected files and no scanner timeout reported, persistent signing certificate, confirmed distribution rights, and real-device test confirmation. Older scanner reports without scan-input.json cannot pass. ClamAV is not proof of safety; native TLS verification coverage and token encryption still require review.

Signing: create and retain a private persistent signing keystore on a trusted machine, back it up securely, and configure the repository secret ANDROID_DEBUG_KEYSTORE_BASE64 through GitHub Actions settings. Do not commit or publish the key. Previous temporary-key APKs may not update in place; export worlds first, do not uninstall an existing installation with unbacked saves. No secret has been created by this package.

Stop feature development until the current APK builds and device tests are completed. Do not represent compiler or scanner success as actual Android gameplay testing.
