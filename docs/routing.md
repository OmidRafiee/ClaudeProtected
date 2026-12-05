# Routing and verification

- Ordinary browser traffic can enter v2rayN through a sing-box TUN. Process-based exceptions for Outlook and Cisco Jabber are intended for that TUN path.
- Claude Code can use the configured local Xray HTTP/Mixed listener. The connection card reports the recorded Claude Code proxy and the IP view tests that listener.
- The Protector loopback proxy on port 37863 is a separate, optional path for the browser policy. It accepts protected traffic only when the configured Xray route is ready.
- Setup's direct destinations are Iran rulesets and local domain suffixes entered by the operator. Optional split DNS requires two local IPv4 resolvers and the enabled DNS templates supported by the selected v2rayN profile.
- QUIC rules block outbound UDP destination port 443 for each selected Claude executable path. Executable path changes require rule re-registration. These rules cover UDP/443 on those paths, while automatic process closure is a separate feature.
- Public IPv4 measurements represent the tested route. They do not measure each application request.
- Uninstall restores installer-owned changes from the pre-install journal. A later overlapping edit is reported so it can be resolved without overwriting it.

The installer fixture verifies route/DNS updates and rollback, startup and Start menu records, Claude settings merges, conflicting edits, and a failed-install rollback. Its policy writes are isolated from the host.
