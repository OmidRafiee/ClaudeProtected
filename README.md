# Claude Protection

Claude Protection is a Windows companion for v2rayN and local Claude sessions. It monitors the proxy, displays detected Claude processes, and can close them when repeated connectivity checks fail while protection is enabled. The interface supports Persian RTL and English LTR.

[راهنمای فارسی](docs/README-fa.md) · [Routing and verification](docs/routing.md)

![Green and red shield icons](docs/icon-states.png)

The shield in the window, taskbar, and notification area is green when protection is enabled and the proxy is connected. It is red while protection is off or the connection is unverified. **IP and network routes** shows the public IPv4 and country of each tested route, plus the Windows time zone and current UTC offset.

## Install

1. Download [ClaudeProtection Setup 7.0.20](releases/ClaudeProtection-Setup-7.0.20.exe). The installer is unsigned.
2. Prepare v2rayN with your own working Xray profile and local HTTP/Mixed listener. Install Node.js 22 or newer for proxy monitoring and IP tests.
3. To configure routing, exit v2rayN completely from the notification area. Run Setup as your normal Windows user and choose the v2rayN folder and local proxy port. Setup backs up the active routing profile, then replaces its rules with the Iran/local-direct policy. Enter `skip` at the v2rayN folder prompt for an app-only installation. Optional firewall rules and persistent Jabber routes request administrator approval.
4. Restart v2rayN and open a fresh Claude Code session to load the proxy settings. Open **Claude Protection** from Start. Windows lists the app under **Settings → Apps → Installed apps** for the user who installed it.

For an existing installation, run the new Setup with the same Windows account. The upgrade replaces the installed app and tools in place, preserving the current routing settings and original uninstall journal. To apply the latest TSETMC exceptions to an existing profile, follow the [Mofid + Iran Direct guide](v2rayN-windows-64/v2rayN-windows-64/README-Mofid-Iran-Direct.md).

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

Keep generated v2rayN configurations, proxy credentials, and local logs out of new commits. The repository's `v2rayN-windows-64` folder contains the [shareable TSETMC rule and setup notes](v2rayN-windows-64/v2rayN-windows-64/README-Mofid-Iran-Direct.md).
