# Two-ZWCAD test checklist

Detailed step-by-step version with expected outputs: see [runbook.md](runbook.md).
Automated relay coverage (unit + WebSocket smoke test): `tests/ZWCollab.Relay.Tests` (runs in CI).

Setup: shared Dropbox project folder with `_collab/`, relay running on the LAN
(`ZWCOLLAB_TOKEN` set), same DWG open in both ZWCADs, `ZWCOLLAB STATUS` shows
the same docId on both sides.

## Level 1 — file lock
- [ ] A runs `ZWCOLLAB LOCK` → B sees "lock active: user@machine" on `LOCK`
- [ ] `locks.json` heartbeat updates every ~5 s
- [ ] A closes ZWCAD without `UNLOCK` → after 15 s TTL, B can acquire the lock
- [ ] A saves the DWG → new version visible in Dropbox version history
- [ ] B is blocked from saving while A holds the lock

## Level 2 — real-time ops
- [ ] A draws a line → appears in B in < 1 s with same layer/color/geometry
- [ ] A moves the line (modify) → reflected in B
- [ ] A deletes the line → removed in B without invalid-handle errors
- [ ] A creates a 5-vertex polyline → identical in B
- [ ] A creates text/MText → identical in B
- [ ] A creates an entity on a new layer → B auto-creates the layer
- [ ] `_collab/ops/` contains one JSON file per op, unique names, valid JSON

## Per-handle locks
- [ ] A locks handle `1A3` → B receives `lock` and marks the entity
- [ ] B tries the same handle → receives `deny` with A's name
- [ ] A unlocks → B receives `unlock` and can lock
- [ ] A's network drops → after TTL the janitor frees the handle, B can lock

## Reconnection / conflicts
- [ ] B goes offline, A makes 5 edits, B reconnects → replay applies all 5 in order
- [ ] A and B edit the same entity → last-writer-wins by timestamp
- [ ] Save in A, reopen in B → XData `lid` preserved, ops keep working

## Robustness
- [ ] Relay restarts → clients reconnect with backoff and replay
- [ ] Corrupted `locks.json` → treated as empty, no crash
- [ ] Large DWG (5 MB+) → save/upload shows progress, UI stays responsive
- [ ] Duplicate seq numbers across clients → no ops lost (ordered by ts, from)
