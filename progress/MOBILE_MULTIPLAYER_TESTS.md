<!--
Copyright (C) 2026 Hyprism Launcher
SPDX-License-Identifier: GPL-3.0-only
-->
# Multiplayer test checklist

Use the game's supported authentication and servers you are permitted to join. A launcher bookmark is not a game connection. DNS resolution does not demonstrate QUIC availability; a TCP port probe is not a valid substitute.

- Test direct IPv4, IPv6 and DNS hostname addresses in the game.
- Test local Wi-Fi and mobile data separately; repeat after network changes.
- Test legitimate login, version mismatch, unavailable server, expired session and disconnect.
- Check that a cancelled launcher DNS check never updates a reopened dialog.
- Record only redacted error text and device details; do not share tokens or private server addresses.
- Reconnect manually from the game's multiplayer menu until a supported connection API is verified.

Native TLS bridge still requires a dedicated review: it delegates certificate verification to the client via SecTrust shims. No independent proof of complete verification coverage is claimed. No changes to authentication or TLS trust are included in this package.
