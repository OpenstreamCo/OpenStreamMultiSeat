# ROADMAP — prioritised engineering plan (agent source of truth)

> This is the **engineering** roadmap produced by the agent team. The **product** roadmap remains
> [`/ROADMAP.md`](../../ROADMAP.md) — do not edit or duplicate it here. Where they overlap (e.g. the
> hardware checklist), this file links to it.
> Baseline: `9fb8c5e6`, 2026-12-11. Priorities: **P0** = correctness/safety defect or blocks all further
> verification · **P1** = high value, low risk · **P2** = improvement · **P3** = opportunistic.
> Every item states what is *verified today* vs. what is *proposed*.

---

## 1. Phase 0 → Phase 1 entry criteria

Phase 1 (first code changes) may start when:

- [x] This documentation set is merged to `master` via PR (Phase 0 deliverable).
- [ ] **Human answers** to `PROJECT_STATE.md` §11 Q1–Q9 (at least Q1, Q2, Q3) are recorded in `DECISIONS.md`.
- [ ] A disposable Windows VM is designated for runtime verification (D-12).

---

## 2. Prioritised work items

### P0 — verify before trusting anything (no product code changes)

#### R-1 · Establish a disposable Windows VM verification baseline
- **Why:** every runtime claim in this audit is `UNRESOLVED` (D-12). No seat, driver, installer or RDP claim
  can be trusted until a VM pass exists.
- **Scope:** snapshot → install `v2.3.2` ×2 (fresh + upgrade from previous release) → start one streaming
  session → start one local seat → configure `PanelAccess=lan` and exercise the dashboard → uninstall.
- **Acceptance criteria:**
  - [ ] `dotnet test`, `node --test tests/*.test.cjs` and `verify-http` results recorded in `WORKLOG.md` with
        the exact commit, OS build and date.
  - [ ] `RDP-Tcp` listening state before install / after install / after uninstall captured
        (`Get-NetTCPConnection -LocalPort 3389`).
  - [ ] Effective ACL of `sessions.json`, `seats.json`, `service.config.json` captured (`icacls`).
  - [ ] Whether Sunshine's web panel answers on the LAN IP (answers S8).
  - [ ] Whether Information-level events reach the Windows Event Log (answers MS-030 for OpenStreamMS).
  - [ ] Whether a failed run leaves a second `sunshine.exe` per session (evidence for D-05).
- **Effort:** M (mostly waiting on the VM).

#### R-2 · Measure how Sunshine death and failed kills actually behave (D-05)
- **Why:** the identity defect is verified in code, but its *failure scenario* is not. Two earlier
  hypotheses (a 5 s relaunch loop, duplicate Sunshine) were **refuted by reading the caller**; the remaining
  questions are empirical.
- **Scope:** VM test only. Three scenarios: (a) kill `sunshine.exe` externally while a session runs, then
  count `sunshine.exe` for 60 s and record how many session restarts the service performs; (b) make `Stop()`
  fail (e.g. simulate access denied) and confirm whether the process is orphaned or removed by the session
  logoff; (c) start a session whose stored PID now belongs to another process.
- **Acceptance criteria:**
  - [ ] Process count and restart count over time recorded for each scenario.
  - [ ] Explicit statement of whether an orphan or a mis-kill is reproducible, and what the log shows.
  - [ ] Result recorded in `WORKLOG.md` and D-05 updated from `UNRESOLVED` to the observed behaviour.

#### R-3 · Confirm whether `LaunchInSession` failures can lose a live PID
- **Why:** the original trace depended on it; review **refuted** it from source
  (`ProcessInSession.cs:210-229`: the only throw is at `:215`, before the spawn). **Read-only, low priority.**
- **Acceptance criteria:** a one-line confirmation in `PROJECT_STATE.md`, or a test proving a post-spawn
  throw is impossible. No code change.

### P1 — high value, low risk (each is a separate PR)

#### F-1 · Verifiable Sunshine identity and non-silent kill (MS-005/006/007, D-05)
- **Verified today:** identity is a bare `int` PID (`SunshineManager.cs:45`); liveness is
  `GetProcessById(pid).HasExited` (`:500-508`); `KillProcessTree` and `Stop()` swallow **all** exceptions
  (`:405-414`, `:427-438`); `ForceStopInternal` discards the manager and its identity (`StreamSessionService.cs:785`).
- **Proposed:** `{Pid, StartTime}` (or a kept process handle, which `PROCESS_INFORMATION` already provides) as
  the identity; **fail closed** — never kill what cannot be positively identified; **one** ownership
  predicate (`IsOurSunshine(session)`) shared by the alive-check and the kill path, with a per-session
  `sunshine.conf` command-line match as the fallback identifier; `Stop()` reports a kill it could not prove
  instead of returning silently.
- **Acceptance criteria:**
  - [ ] Identity survives a relaunch and is compared before any kill or health report.
  - [ ] Unreadable identity ⇒ **no kill**, error surfaced (test proves it).
  - [ ] A failed kill is logged at Warning/Error and surfaced to the caller — not swallowed (test proves it).
  - [ ] Existing Sunshine tests still pass; `dotnet build` 0 errors, warnings not increased.
  - [ ] VM: R-2 (a) shows the observed restart behaviour, and R-2 (c) proves a stale PID does not kill an
        unrelated process.
- **Risk:** `ProcessInSession` is shared by seat agent/host/HUD → add an overload, do not change the existing
  signature. Fail-closed could leave a Sunshine running where today it is killed; the ownership fallback and
  the session logoff must cover that.
- **Effort:** M.

#### F-2 · Per-seat lifecycle gate (MS-001)
- **Proposed:** per-seat `SemaphoreSlim` gate around `SeatManager.DoStart`/`Stop` and seat mutations;
  30 s timeout distinguished from cancellation; double-dispose guard.
- **Acceptance criteria:** concurrency unit tests (two starts serialised; stop-during-start serialised;
  timeout raises `TimeoutException`); no deadlock when a gated op calls a gated op (explicitly documented).
- **Effort:** S–M.

#### F-3 · Cross-session launch postcondition (MS-011)
- **Acceptance criteria:** after every launch the process's real session id is compared with the requested
  one; mismatch ⇒ kill + surface an error; already-exited processes are tolerated. **The console-session
  target is a legitimate destination in Ox** (`StartLocal`) and must be excluded from the check — do not copy
  Ms's "refuse console session" rule, which would break local sessions.
- **Effort:** S.

#### F-4 · CI test gate (MS-038/040/041, D-07)
- **Acceptance criteria:**
  - [ ] `build-installer` job depends on a `test` job running `dotnet build`, `dotnet test`,
        `node --test tests/i18n.test.cjs`, `node --test tests/i18n-backend.test.cjs`,
        `node --test tests/installer-generator.test.cjs`.
  - [ ] `verify-package.cjs` runs against the produced payload and fails the job on mismatch.
  - [ ] Proven by a scratch PR that intentionally fails one test (must go red).
- **Effort:** S.

#### F-5 · Close the create-then-harden window and make hardening failures loud (MS-014)
- **Verified today:** the temp file is hardened **before** `File.Move` (`StreamSessionService.cs:1075-1078`,
  `ServiceConfig.cs:139-142`) and again at service start (`Program.cs:127-131`) — the ordering is already
  correct. But `File.WriteAllText` creates the file with inherited rights first, a hardening failure is only
  a warning (`SecureFile.cs:44-47`), and `seats.json` has no start-up pass.
- **Acceptance criteria:**
  - [ ] The temp file is created **already restricted** (create-then-set inside a `FileStream` with an
        explicit `FileSecurity`), not created-then-tightened; a test observes the DACL between creation and
        move on a VM.
  - [ ] A hardening failure fails the save loudly and is surfaced, instead of `Logger.Warning` and success.
  - [ ] A read-time or start-up verification exists for `seats.json` too.
  - [ ] VM `icacls` evidence before/after for all three state files.
- **Effort:** S–M.

#### F-6 · Machine-change disclosure (MS-020, D-04 follow-on)
- **Acceptance criteria:** `docs/SECURITY-POSTURE.md` generated/curated from `PROJECT_STATE.md` §5–§6,
  linked from `README.md`; installer shows a one-screen notice listing drivers, trusted root and RDP-Tcp change.
- **Effort:** S.

### P2 — improvements

| ID | Item | Source | Acceptance criteria (summary) |
|---|---|---|---|
| I-1 | Secret store consolidation (D-06) | MS-016/014 | one store, idempotent read-migration, old installs load, no plaintext at rest for session passwords |
| I-2 | Installer upgrade safety: config backup + file-held pre-flight (MS-034/035) — **requires human sign-off, it changes installer behaviour** (`AGENTS.md` §12.2) | Ms `install-lib.ps1` | upgrade preserves `sessions.json`/`seats.json`/`service.config.json` byte-for-byte; running service blocks upgrade with the holder named (VM-only evidence) |
| I-3 | Event Log level verification + `--log-filters` (MS-030) | Ms `1857e0b` | helper mode prints effective rules; VM shows Information present (or documented absence) |
| I-4 | Console-owner authorisation as pure predicate (MS-043) | Ms `dc3e17e` | the **session-ownership** half of the tray/HUD bypass becomes a pure, unit-tested function; the TCP-owner-PID lookup stays OS-bound behind an injectable seam (do not claim the whole bypass is pure) |
| I-5 | HidHide cloak verdict probe, denied vs absent (MS-021) | Ms `067a2d0` | probe distinguishes Win32 error 5 from 2; dashboard shows "cloak active / inactive / unknown" |
| I-6 | Reconcile budget for the monitor loop (MS-009) | Ms `#87` | max N relaunch attempts per session per hour, logged; no thrash |
| I-7 | Documentation drift correction (D-11) | this audit | the 14 conflicts in `PROJECT_STATE.md` §9 resolved (fixed or deleted); no doc claims a feature the code lacks |
| I-8 | Panel exposure: warn on LAN + plaintext, **keep the current default until a human decides** (MS-029) | Ms `ebb9fe8` | a clear warning when `PanelAccess=lan` (no HTTPS); changing the default is a **separate, reversible** decision because `PanelNetworkAccess.cs:147-152` documents why LAN is the default (Windows marks home networks public). Must not be bundled with F-6. |
| I-11 | Licence notice correction for the redistributed modified Sunshine build (GPL-3.0) | this audit | `THIRD_PARTY_NOTICES.md:5` no longer says "unmodified"; GPL-3.0 text is shipped; the corresponding-source offer is present and accurate |
| I-9 | Extension trust gate (D-08) | Ox-only | decision implemented; no undocumented SYSTEM execution |
| I-10 | Auto-update publisher verification (D-10) | Ox-only | downloaded installer verified (Authenticode) before execution, or notify-only |

### P3 — opportunistic

- MS-031/032: highest-precedence local config layer for `service.config.json`.
- MS-017/018/019: well-known SIDs, privilege normalisation at start, profile pre-create.
- MS-002: state machine with test-only enforcement.
- MS-036: hardware-id based detection for ViGEmBus/HidHide/SudoVDA.
- MS-033: measurement-first helper modes (`--config`, applied-DPI read-back).
- MS-039: dependency audit triage if an npm dependency is ever added.

### Blocks / key dependencies

- **R-4 (blocker):** no VM ⇒ every P0 verification item stalls and no driver/seat/installer change is
  acceptable (D-12).
- **Human decisions:** Q1 (driver install default), Q2 (panel default), Q3 (secret store), Q6 (extensions),
  Q7 (Sunshine panel exposure), Q9 (`streamuser` default).
- I-2 depends on the installer work in `Core/Installer` and must not change uninstall order (invariant §5).

---

## 3. Proposed GitHub Issues

Ready to paste. Titles use the repo's existing English style; bodies are English. Link the
`docs/agent/DECISIONS.md` ID and the evidence lines in each.

> **Drafting note:** the repository CI runs on every PR to `master`, so creating these as real issues is a
> maintainer action. This phase produces the text only.

### Issue A — `fix(sunshine): verify streaming-host identity and never swallow a failed kill`
- **Labels:** `bug`, `reliability`, `P1`
- **Body:**
  `SunshineManager` identifies the host by a bare PID (`Services/Sunshine/SunshineManager.cs:45`) with no
  start time, and liveness is `GetProcessById(pid).HasExited` (`:500-508`). Both kill paths swallow every
  exception (`KillProcessTree` `:405-414`, `Stop()` `:427-438`), and the manager holding the identity is
  discarded on restart (`StreamSessionService.cs:785`). A stale or reused PID can therefore be reported
  healthy or killed, and a failed kill is invisible. See `docs/agent/DECISIONS.md` D-05.
  **Acceptance criteria:**
  - [ ] Identity is `{Pid, StartTime}` (or a kept `hProcess`) captured at launch; any kill/report compares it first.
  - [ ] Unreadable identity ⇒ do **not** kill (fail closed), and the caller is told.
  - [ ] A single ownership predicate is used by both the "alive" and "kill" paths, with a per-session
        `sunshine.conf` command-line match as fallback identification.
  - [ ] A kill that cannot be proven is logged at Warning/Error and surfaced — not swallowed.
  - [ ] Unit tests: identity match/mismatch/unreadable; failed kill surfaces; stale PID does not
        kill an unrelated process (seam-injected).
  - [ ] VM evidence: R-2 scenarios (a) and (c) attached (restart count, no orphan, no mis-kill).
- **Evidence from reference:** MultiSeat `bd623ad`, `c704e3e`, `b4389ea`.

### Issue B — `feat(seats): serialize per-seat lifecycle operations`
- **Labels:** `reliability`, `P2`
- **Acceptance criteria:**
  - [ ] `SeatManager.DoStart`/`Stop` and API-driven seat mutations share one per-seat gate.
  - [ ] Waiting 30 s raises `TimeoutException`; cancellation is reported separately.
  - [ ] The gate is acquired **before** any seat-registry mutation.
  - [ ] Double-dispose does not over-release (unit test).
  - [ ] Recursive acquisition for the same seat is impossible by construction (documented).

### Issue C — `ci: run test suites before building the installer`
- **Labels:** `ci`, `P1`
- **Body:** CI builds and ships an installer without running the 287 existing C# tests or the 41 Node tests
  (`.github/workflows/build-release.yml:33-79`).
- **Acceptance criteria:**
  - [ ] `test` job runs `dotnet test` + `i18n.test.cjs` + `i18n-backend.test.cjs` + `installer-generator.test.cjs`.
  - [ ] `build-installer` `needs: test`.
  - [ ] `node tests/verify-package.cjs` runs on the produced payload.
  - [ ] A deliberately failing test on a scratch branch turns the workflow red (link to the run).
  - [ ] No change to artifact names.

### Issue D — `fix(security): create state files already restricted, and fail loudly if hardening fails`
- **Labels:** `security`, `P1`
- **Body:** `SecureFile.RestrictToAdmins` returns immediately when the writer is not SYSTEM
  (`Core/Helpers/SecureFile.cs:16-20`) and swallows failures with a warning (`:44-47`). The `.tmp` file is
  hardened **before** `File.Move` (correct), but `File.WriteAllText` creates it with inherited rights first,
  so there is a window in `{app}` where `sessions.json` — which holds plaintext Windows and Sunshine
  passwords — is readable by any local user. `seats.json` has no start-up hardening pass at all.
- **Acceptance criteria:**
  - [ ] The temp file is created **already restricted** (explicit `FileSecurity` at creation), closing the
        create-then-harden window; the existing before-move call is kept as a belt-and-braces re-check.
  - [ ] A hardening failure makes the save fail loudly (surfaced to the caller), not a warning.
  - [ ] Start-up and read paths verify the DACL for `sessions.json`, `seats.json` and `service.config.json`.
  - [ ] `icacls` before/after evidence from the VM (SYSTEM + Administrators only).
  - [ ] A test proves a `.tmp` file observed between creation and move is never world-readable (VM).

### Issue E — `docs: security posture and machine-change disclosure`
- **Labels:** `docs`, `security`, `P1`
- **Acceptance criteria:**
  - [ ] New `docs/SECURITY-POSTURE.md` lists every machine-wide change from `docs/agent/PROJECT_STATE.md` §5
        with blast radius and what uninstall does/does not restore.
  - [ ] States explicitly: test-signed RemoteIdd/OsmsPad installed **unconditionally**, a **trusted-root**
        certificate imported (and what that lets any local user do while it is present), `RDP-Tcp` protocol
        provider replaced, ViGEmBus + HidHide installed, restart required.
  - [ ] Linked from `README.md`; installer shows a summary before install.

### Issue F — `feat(installer): preserve user state across upgrades`
- **Labels:** `installer`, `P1`
- **Acceptance criteria:**
  - [ ] `sessions.json`, `seats.json`, `service.config.json` backed up before replacement and restored
        byte-for-byte on success and on rollback.
  - [ ] Upgrade refuses to start while the service holds the payload, naming the holding processes.
  - [ ] Existing `installer-generator.test.cjs` coverage extended; native payload untouched.
  - [ ] VM: upgrade from the previous release preserves configured sessions.

### Issue G — `docs: resolve documentation drift`
- **Labels:** `docs`, `P2`
- **Acceptance criteria:** every row of `docs/agent/PROJECT_STATE.md` §9 is either fixed or the stale file is
  deleted with maintainer approval. Specifically: `docs/SEAT-AGENT-TODO.md`, `Native/RemoteIdd/TASKS.md`,
  `Native/RemoteIdd/GUIA.md`, `PROJECT_SCOPE.md:52-54,83,99`, `ROADMAP.md:41-47,128-130`, `README.md:279-282`.

### Issue H — `feat(seats): verify postcondition of every cross-session launch`
- **Labels:** `reliability`, `P2`
- **Acceptance criteria:** real session id compared after launch; mismatch kills and surfaces an error;
  already-exited processes tolerated; **console-session targets excluded** (they are legitimate in Ox);
  decision function unit-tested.

### Issue I — `investigate(security): secret storage for session credentials`
- **Labels:** `security`, `P2`, `needs-decision`
- **Acceptance criteria:** ADR chooses one store (DPAPI / LSA / Credential Manager) with evidence; migration
  plan is backward compatible; no plaintext at rest afterwards.

### Issue J — `docs(legal): correct the third-party notice for the redistributed Sunshine build`
- **Labels:** `docs`, `legal`, `P2`
- **Body:** `THIRD_PARTY_NOTICES.md:5` describes the bundled binaries as "unmodified", but `Sunshine/sunshine.exe`
  is OpenStreamMS's own fork of `OpenstreamCo/Sunshine-Web-RTC` (`6ef9cd38`) under **GPL-3.0**. A modified
  GPL-3.0 binary carries source-offer and licence-text obligations, and calling it unmodified is inaccurate.
- **Acceptance criteria:**
  - [ ] The notice states that Sunshine is a modified GPL-3.0 build and names the fork/commit.
  - [ ] The GPL-3.0 text is shipped with the release artifacts.
  - [ ] The corresponding-source offer (`THIRD_PARTY_NOTICES.md:20-24`) is confirmed reachable and accurate.
  - [ ] FreeRDP is described as patched, not unmodified.

---

## 4. Suggested sequencing

```
R-1 VM baseline ─┬─ R-2 Sunshine death / failed-kill evidence ── F-1 identity fix
                 ├─ R-3 LaunchInSession confirmation (read-only, small)
                 └─ S8 listener + Event Log evidence ── I-3, I-8
F-4 CI gate        (independent, do first — protects everything else)
F-2 seat gate      (independent)
F-3 launch check   (independent, small)
F-5 / Issue D      (needs VM for ACL evidence)
F-6 / Issue E      (docs only, can start immediately)
Issue J            (licence text, no VM)
```

Fastest risk reduction with no VM: **F-4** (CI gate), **F-6** (disclosure) and **Issue J** (licence notice).
Everything else converges on R-1.
