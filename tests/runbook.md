# ZWCollab test runbook (two real ZWCAD instances)

Prereqs: two Windows machines on the same LAN with ZWCAD 2025 installed, the
Dropbox desktop client, and one shared project folder containing `_collab/`.

## 0. Build and deploy

1. On a dev machine: `pwsh ./build.ps1` → artifacts in `artifacts/`.
2. Pick one LAN host (e.g. `192.168.1.10`) to run the relay:
   - `set ZWCOLLAB_TOKEN=s3cret` then `artifacts\relay\ZWCollab.Relay.exe`
   - (or as a service via NSSM). Confirm it listens on port 8765.
3. On each test machine, next to `ZWCollab.Plugin.dll` create `relay.json`:
   ```json
   { "url": "ws://192.168.1.10:8765", "token": "s3cret" }
   ```
4. In each ZWCAD: command `NETLOAD` → select `artifacts\plugin\ZWCollab.Plugin.dll`.
5. Open the same DWG from the shared Dropbox folder in both ZWCADs.
6. In both: `ZWCOLLAB CONNECT`, then `ZWCOLLAB STATUS` — both must show the same docId.

## 1. Level 1 — file lock (`locks.json`)

| # | Step (machine A) | Expected | Step (machine B) | Expected |
|---|---|---|---|---|
| 1 | `ZWCOLLAB LOCK` | "Lock write acquired" | `ZWCOLLAB LOCK` | "Lock active: <userA>@<machineA>" |
| 2 | watch `_collab/locks.json` in Dropbox folder | heartbeat updates every ~5 s | — | — |
| 3 | close ZWCAD without `ZWCOLLAB UNLOCK` | — | wait 15 s, then `ZWCOLLAB LOCK` | lock acquired (TTL expiry) |
| 4 | save DWG | — | open Dropbox web → file → Version history | new version listed |

## 2. Level 2 — real-time ops

With both connected and A holding the file lock:

| # | Action on A | Expected on B within ~1 s |
|---|---|---|
| 1 | draw a line (LINE command) | same line appears, same layer/color |
| 2 | move it (MOVE) | new position reflected |
| 3 | erase it (ERASE) | entity disappears, no handle errors |
| 4 | draw a 5-vertex PLINE | identical vertices/bulges |
| 5 | add MText | identical text/height/position |
| 6 | draw on a brand-new layer | B auto-creates the layer |
| 7 | check `_collab/ops/` | one `<seq>-<machineA>.json` per op, valid JSON |

## 3. Per-handle locks

| # | Action | Expected |
|---|---|---|
| 1 | A selects entity with handle `1A3` | B sees `lock` for `1A3` (console/status) |
| 2 | B selects same entity | B gets `deny` with A's machine name |
| 3 | A deselects (ESC) | B gets `unlock`; B can then lock it |
| 4 | A disconnects network cable | after ~30 s TTL, janitor frees handle; B can lock |

## 4. Reconnection / conflicts

1. Disable network on B (or kill relay). A makes 5 edits. Re-enable B.
2. B runs `ZWCOLLAB JOIN` → all 5 ops applied in order (watch console).
3. A and B edit the same line's color "simultaneously" → last timestamp wins; loser sees winner's value after regen.
4. A saves DWG, B closes and reopens it → XData lids intact, `ZWCOLLAB JOIN` replays cleanly.

## 5. Robustness

- Restart relay mid-session → clients reconnect automatically (backoff) and replay.
- Corrupt `_collab/locks.json` (write garbage) → plugin treats as empty, no crash.
- 5 MB DWG → save shows progress, UI responsive.

## Recording results

For each row: mark PASS/FAIL, and on FAIL capture: ZWCAD command line output
(both machines), the op JSON from `_collab/ops/`, and screenshots. Paste the
table into the PR/issue so fixes are traceable.
