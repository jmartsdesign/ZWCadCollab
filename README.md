# ZWCadCollab

Collaborative editing for ZWCAD (architectural DWG work) on an internal LAN, with Dropbox as the persistence layer.

Inspired by [OpenCollaborationPlatform/CollaborativeFC](https://github.com/OpenCollaborationPlatform/CollaborativeFC) (FreeCAD add-on for concurrent document editing), adapted from P2P/WAMP to a LAN client-server model:

- **Dropbox shared folder** holds the DWGs and the authoritative state (`_collab/locks.json`, `_collab/ops/`), with native file versioning.
- **A lightweight WebSocket relay on the LAN** forwards real-time operations between ZWCAD clients (it stores no state).
- **A C# plugin** loaded into ZWCAD via `NETLOAD` mirrors local edits as JSON operations keyed by a stable `lid` (Guid stored in entity XData).

## Components

| Path | Description |
|---|---|
| `src/ZWCollab.Relay` | .NET 8 WebSocket relay (rooms per document, per-handle lock registry with janitor, LAN-only) |
| `src/ZWCollab.Plugin` | .NET Framework 4.8 class library loaded in ZWCAD with `NETLOAD`; command `ZWCOLLAB` |
| `src/ZWCollab.Controller` | Optional external COM controller (NetOffice) that locks/unlocks handles on selection change |
| `build.ps1` | Builds relay + plugin into `artifacts/` (`-BuildController` adds the optional COM controller) |
| `tests/checklist.md` | Two-ZWCAD test checklist |

## Quick start

1. `pwsh ./build.ps1`
2. On a LAN host, run `artifacts/relay/ZWCollab.Relay.exe` with env var `ZWCOLLAB_TOKEN` set (e.g. as a Windows service via NSSM).
3. On each workstation, put `config/relay.json` (`{ "url": "ws://192.168.1.10:8765", "token": "..." }`) next to the plugin.
4. In ZWCAD: `NETLOAD` → select `artifacts/plugin/ZWCollab.Plugin.dll`, then `ZWCOLLAB CONNECT`.

## Collaboration model

- **Level 1**: file-level lock via `_collab/locks.json` (heartbeat every 5 s, TTL 15 s, session token anti-lost-update). One writer per DWG; Dropbox permissions map to read/write rights.
- **Level 2**: per-handle locks + real-time ops through the relay; ops are also appended to `_collab/ops/<seq>-<machine>.json` (unique names, no conflicted copies) so offline clients can replay on reconnect.

See `tests/checklist.md` for the full verification checklist.
