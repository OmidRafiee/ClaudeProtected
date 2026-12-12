# Routing and verification

- Ordinary browser traffic can enter v2rayN through a sing-box TUN. Process-based exceptions for Outlook and Cisco Jabber are intended for that TUN path.
- Claude Code can use the configured local Xray HTTP/Mixed listener. The connection card reports the recorded Claude Code proxy and the IP view tests that listener.
- The Protector loopback proxy on port 37863 is a separate, optional path for the browser policy. It accepts protected traffic only when the configured Xray route is ready.
- If the generated Xray file disappears after launch, the Protector can reuse the already-verified route in memory while the same Xray process still owns the listener. A fresh launch of the Protector or a new Xray process needs the active `config.json` again. A readable file with invalid rules or a core configured for runtime routing changes cannot use this fallback.
- Setup's direct destinations are Iran rulesets and local domain suffixes entered by the operator. Optional split DNS requires two local IPv4 resolvers and the enabled DNS templates supported by the selected v2rayN profile.
- For the `Mofid + Iran Direct` profile, Setup keeps `domain:tsetmc.com` direct, adds `www.tsetmc.com`, `old.tsetmc.com`, and `cdn.tsetmc.com` to the existing v2rayN system-proxy exceptions, and appends `tsetmc.com` to Claude Code's `NO_PROXY`. On a machine with an existing installation, an in-place upgrade preserves the routing configuration. The three system-proxy exceptions and the Claude Code `NO_PROXY` entry can be maintained in the local profile.
- The optional Git SSH rule matches one destination IPv4 and one TCP port before the default proxy rule. It uses the destination IP because an SSH connection intercepted by TUN may arrive without a hostname. If the Git server's IPv4 changes, update the rule. Uninstall restores the pre-install routing profile from the journal.
- Optional domain controller IPv4 addresses get direct rules for Kerberos on TCP/UDP 88, LDAP on TCP/UDP 389, and SMB on TCP 445. Additional LDAP discovery addresses get UDP 389 only, and additional SMB addresses get TCP 445 only. Each rule matches individual IPv4 addresses before the default proxy rule. The installer journal restores the previous routing profile on uninstall.
- QUIC rules block outbound UDP destination port 443 for each selected Claude executable path. Executable path changes require rule re-registration. These rules cover UDP/443 on those paths, while automatic process closure is a separate feature.
- Public IPv4 measurements represent the tested route. They do not measure each application request.
- Uninstall restores installer-owned changes from the pre-install journal. A later overlapping edit is reported so it can be resolved without overwriting it.

The installer fixture verifies route/DNS updates and rollback, startup and Start menu records, Claude settings merges, conflicting edits, and a failed-install rollback. Its policy writes are isolated from the host.

When updating `Mofid + Iran Direct`, keep the active v2rayN configuration and the local `v2rayN-windows-64` copy in sync. Commit reusable routing and bypass behavior in `setup/Setup.ps1` and verify it in the setup fixture. Supply private host addresses and resolver settings on the target machine.
