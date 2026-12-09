# Claude Protection

Windows companion for v2rayN and local Claude Code sessions. It shows proxy status, detected Claude processes, and the public IPv4 and country of the tested proxy and direct routes. The shield is green when protection is enabled and the proxy is connected, and red otherwise. The UI supports Persian RTL and English LTR. The route details also show the Windows time zone and its current UTC offset.

[راهنمای فارسی](docs/README-fa.md) · [Routing and verification](docs/routing.md)

![Green and red notification-area icons](docs/icon-states.png)

## Install

1. Download [ClaudeProtection Setup 7.0.20](releases/ClaudeProtection-Setup-7.0.20.exe). The installer is unsigned.
2. Install or provide v2rayN with a working Xray profile and local HTTP/Mixed listener. Node.js 22+ is required for the local monitor and IPv4 probes.
3. Exit v2rayN before changing its profile. Double-click the setup executable as your normal Windows user and follow the prompts in the setup window. The optional firewall changes request administrator approval.
4. Restart v2rayN and start a fresh Claude Code session. Open the graphical Claude Protection app from Start. Windows lists it under **Settings → Apps → Installed apps** for the user who installed it.

For an existing installation, run the new Setup with the same Windows account. Setup replaces the installed program and its uninstall tools in place, keeping the active settings and the original uninstall journal.

Setup can configure Iran/direct routing, local domain suffixes and split DNS, the Outlook/Jabber TUN process exceptions, Claude Code proxy environment, browser policy, sign-in startup, and QUIC rules. Browser policy through the Protector requires an accessible active Xray configuration and remains an opt-in. The local DNS servers and domain suffixes are supplied during setup.

For Git over SSH, optionally enter the Git server's IPv4 address and the SSH port from the repository remote. Setup routes TCP directly for that address and port. The corresponding script options are `-DirectGitSshAddress` and `-DirectGitSshPort`, which defaults to 22.

For domain sign-in traffic, enter the domain controller IPv4 addresses during setup. You can also add separate IPv4 addresses for LDAP discovery or SMB. The script options are `-DirectDomainControllers`, `-DirectLdapDiscoveryServers`, and `-DirectSmbServers`.

For persistent Jabber TUN bypass, enter the confirmed server IPv4 addresses and the company network gateway during setup. Windows asks for administrator approval. Setup restricts these routes to individual hosts and the selected company interface. Uninstall removes routes owned by Setup and restores any temporary routes it replaced. The options are `-DirectJabberHosts` and `-JabberGateway`.

Installed tools include **Register-Claude-QUIC-Rules.cmd** and **Test-Claude-UDP443.cmd**. For the latter, run as administrator and use Claude during the 45-second observation window.

## Uninstall

Close v2rayN, then use **Windows Settings → Installed apps → Claude Protection → Uninstall** or the installed **Uninstall.cmd**. It restores the settings recorded by this installation. Later conflicting edits are preserved and the rollback journal is kept for review. Existing rules owned by other installations are preserved.

## Build and verify

- Open `ClaudeProtected.sln` in Visual Studio with the **.NET desktop development** workload and **.NET Framework 4.8 Developer Pack**.
- Build the solution, or run `powershell -NoProfile -ExecutionPolicy Bypass -File build/Build-Installer.ps1 -Verify` to build the app and standalone installer.
- Optional rollback tests: `python tests/Test-Setup.py` from the repository root after building. These tests use isolated fixtures and skip operating-system policy mutations.

Build artifacts and machine-local configuration stay outside version control unless explicitly included as a published installer.
