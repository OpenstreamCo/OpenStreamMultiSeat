# DECISIONS — ADR-lite record

Status values: `ACCEPTED` (coordinator, grounded in repository evidence) · `PROPOSED` (needs human sign-off
before implementation) · `SUPERSEDED` · `REJECTED`.
Every decision cites the evidence it rests on. A decision marked `PROPOSED` must not be implemented as if
it were `ACCEPTED`.

| ID | Title | Status | Phase |
|---|---|---|---|
| D-01 | OpenStreamMS stays the primary product; MultiSeat is reference-only | ACCEPTED | 0 |
| D-02 | Do not port MultiSeat's session/display/audio/input architecture | ACCEPTED | 0 |
| D-03 | Port engineering patterns, not code; require attribution for substantial ports | ACCEPTED | 0 |
| D-04 | Defects found in OpenStreamMS during Phase 0 are documented, not fixed | ACCEPTED | 0 |
| D-05 | Sunshine process identity must be OS-verified **and** the zero-PID relaunch path must be closed | ACCEPTED (design) / PROPOSED (implementation) | 1 |
| D-06 | Secrets at rest: unify on one store; no new secret store without an ADR | PROPOSED | 1–2 |
| D-07 | CI must run the existing test suites before packaging | ACCEPTED | 1 |
| D-08 | SYSTEM-executed extensions need a trust gate | PROPOSED | 3 |
| D-09 | Remove plaintext secrets from command lines where the tool allows it | PROPOSED | 3 |
| D-10 | Auto-update: decide between install-as-SYSTEM vs notify-only | PROPOSED | 2 |
| D-11 | Code is canonical over prose documentation | ACCEPTED | 0 |
| D-12 | Disposable Windows VM is the only evidence for runtime claims | ACCEPTED | 0 |
| D-13 | `docs/agent/` is the agent operating area; product docs stay where they are | ACCEPTED | 0 |

---

## D-01 — OpenStreamMS is the primary product; MultiSeat is a reference

**Status:** ACCEPTED · **Context:** Two independently developed multi-seat streamers. **Evidence:**
OpenStreamMS creates sessions server-side (`Core/Helpers/RdpSessionCreator.cs:104-133`, `VERIFIED`),
ships its own IddCx driver (`Native/RemoteIdd/`, `VERIFIED`), persists seats (`Services/Seats/Seat.cs:136`,
`VERIFIED`) and has first-class i18n. MultiSeat creates none of that and pays a security cost (§REFERENCE_AUDIT).
**Decision:** All production work happens in OpenStreamMS. MultiSeat is read-only reference material.
**Consequences:** No MultiSeat code path may become a dependency. Its ideas are evaluated individually.

## D-02 — Do not port MultiSeat's session/display/audio/input architecture

**Status:** ACCEPTED · **Context:** REFERENCE_AUDIT §3.4. **Evidence:** RDPWrap `termsrv.dll` patching,
machine-wide NLA-off and certificate-warning suppression are installer-level facts in the reference repo;
hidden-`mstsc` audio muting and `!session` HidHide rules are version-pinned workarounds.
**Decision:** REJECT those mechanisms. **Consequences:** The reference audit's value concentrates in
process supervision, state, secrets, deployment and testing (see §3.1–3.2 of REFERENCE_AUDIT).

## D-03 — Port patterns, not files; attribute substantial ports

**Status:** ACCEPTED · **Context:** Both repos MIT. **Evidence:** `LICENSE` (both), MinHook is BSD-2 and
unused by Ox. **Decision:** Re-implement logic against OpenStreamMS types; add the attribution notice
(AGENTS.md §8) when a port is substantial; never vendor MinHook. **Consequences:** Slightly slower than
copy-paste; keeps the codebase coherent and audit-traceable.

## D-04 — Document defects, do not fix them in Phase 0

**Status:** ACCEPTED · **Context:** Phase 0 is read-only for application code (mandate).
**Decision:** Verified defects are recorded in `PROJECT_STATE.md` §6 and `ROADMAP.md` with acceptance
criteria. **Consequences:** The known stale-PID defect (D-05) ships until Phase 1 starts. This is an
accepted, explicit risk.

## D-05 — Sunshine process identity: verify identity *and* close the zero-PID relaunch path

**Status:** design ACCEPTED; implementation PROPOSED (Phase 1)
**Context:** Two analysts flagged `SunshineManager`'s PID handling. The first draft of this decision
proposed two failure chains that **did not survive independent review**; they are recorded here so they are
not re-invented.

**Evidence (VERIFIED, coordinator- and reviewer-read):**
1. `Services/Sunshine/SunshineManager.cs:45` — identity is `private int _sunshinePid`, no start time.
2. `:93-107` — `EnsureRunning`: if `_sunshinePid > 0` but not alive → log, set `_sunshinePid = 0`, return
   `UnexpectedExit`. If `_sunshinePid == 0` → fall through to launch.
3. `:405-414` — `KillProcessTree` catches **every** exception and continues.
4. `:427-438` — `Stop()` kills only if `_sunshinePid > 0`; the `GetProcessById`/`Kill` block is wrapped in
   `catch { }`; then `_sunshinePid = 0` unconditionally.
5. `:345-349` — `VerifyHardwareEncoderOrRelaunch` kills the current PID and starts a **second** process,
   rebinding `_sunshinePid`.
6. `:500-508` — liveness is `Process.GetProcessById(pid).HasExited`; no start-time comparison.
7. `Core/Helpers/ProcessInSession.cs:210-229` — `CreateProcessAsUser` failure throws **at `:215`, before
   any process exists**; after a successful spawn the only statements are `CloseHandle(hThread)`,
   `WaitForSingleObject`/`GetExitCodeProcess` (out-params, non-throwing) and `CloseHandle(hProcess)`.
   **A live PID cannot be lost there.**
8. `Core/Api/StreamSessionService.cs:990-994` — `UnexpectedExit` does **not** fall through to a relaunch;
   it calls `RestartAfterSunshineFault` (`:884-906`), which sets `State = Stopping` and starts `DoRestart`
   (`:733-760`), a full session stop + logoff + start.
9. `:785` — `ForceStopInternal` calls `_sunshine.TryRemove(session.Id, out _)` after a 10 s `mgr.Stop()`
   timeout, so the manager object — and any identity it held — is **discarded**.

**Refuted hypotheses (do not repeat these):**
- *"A zero PID makes the 5 s monitor launch a second Sunshine."* Refuted: the monitor skips sessions that
  are not `Running` (`:981`) and `RestartAfterSunshineFault` sets `Stopping` in the same call; the dead-PID
  branch returns `UnexpectedExit`, which triggers a **bounded full session restart**, not a per-tick launch.
- *"`LaunchInSession` can throw after spawning and lose the PID."* Refuted by evidence 7.

**Residual defect (VERIFIED code facts, failure scenario `UNRESOLVED`):** identity is a bare PID with no
start time; every kill path swallows its own failure; the manager that owned the identity is thrown away.
Consequences, each plausible but **unproven without a VM**:
- a **stale or reused PID** can be reported healthy, or killed, when it is a different process;
- if `Stop()`'s `Kill` fails (access denied, process already gone, PID reused) **and** the session logoff
  (`:795`) also fails — only a `Logger.Warning` — a Sunshine can be **orphaned**, and the next start
  launches a second one for the same port range;
- the `_sunshinePid = 0` in the `catch` at `:311-316` is dead with respect to lost live PIDs, but should
  still be written as `_sunshinePid = pid ?? 0` so it cannot become a real bug after a future edit.

**Decision:** (a) bind identity as `{Pid, StartTime}` captured at launch and compare it before **any**
kill/report, failing closed when it cannot be read; (b) keep the process **handle** for the manager's
lifetime instead of only an `int` — `CreateProcessAsUser` already produces `hProcess`, so this is a
contract change to `ProcessInSession`, not a new capability; (c) add one ownership predicate
(`IsOurSunshine(session)`) used by both the "alive?" and "kill" paths, which falls back to enumerating the
session for `sunshine.exe` whose command line contains **this session's** `config\sunshine.conf`; (d) make
`Stop()` fail **loudly** (log + surface an error) instead of silently when it cannot prove the process is
gone.
A start-time check alone is **insufficient**: it does not fix the swallowed kill, the discarded manager, or
the inability to identify an orphan.

**Consequences:** `ProcessInSession.LaunchInSession` is shared by the seat agent/host/HUD launches; its
existing callers must keep working (add an overload, do not change the return type in place). The
command-line predicate depends on the per-session config path being stable, which
`SunshineConfigurator.cs:504-592` guarantees.
**Verification:** pure predicate unit tests (match / mismatch / unreadable → no kill); a test that a
`Stop()` failure surfaces instead of being swallowed; VM test (ROADMAP R-2): kill Sunshine externally and
assert exactly **one** `sunshine.exe` per session after recovery, and that a deliberately stale PID does not
kill an unrelated process.

## D-06 — One secret store; no additional stores

**Status:** PROPOSED (human decision required)
**Context:** `sessions.json` stores Windows and Sunshine passwords in plaintext
(`StreamSessionService.cs:1044-1069`), isolated-user passwords live in LSA (`IsolatedUserSecret.cs`), and
`service.config.json` holds a PBKDF2 admin hash (`ServiceConfig.cs:56-57`, `AuthService.cs:18-51`).
MultiSeat uses DPAPI + per-file DACLs and re-applies them **on read as well as write** (`dae3cc7`).

**What is already right (do not "fix" it):** the ACL *is* applied to the temp file **before** `File.Move`
(`StreamSessionService.cs:1075-1078`, `ServiceConfig.cs:139-142`), and again at service start
(`Program.cs:127-131`). An earlier draft of this decision claimed the ACL was re-applied *after* the rename
via a `RestrictToAdminsAfterReplace` helper — **that symbol does not exist and that claim was wrong.**

**Genuine gaps:** (i) `File.WriteAllText` creates the temp file with inherited rights before the hardening
call, a short window in `{app}`; (ii) nothing re-verifies the ACL on read, and a `RestrictToAdmins` failure
is only a `Logger.Warning` (`SecureFile.cs:44-47`); (iii) `seats.json` has no start-up hardening pass.
**Options considered:** (A) DPAPI (current user = SYSTEM) with scope tag; (B) LSA private data (already
used); (C) Windows Credential Manager.
**Decision:** PROPOSED — pick exactly one store for session credentials, migrate on read, harden the temp
file **at creation** (e.g. create with the restrictive DACL rather than inheriting then tightening), and
make a hardening failure a hard error on the write path rather than a warning. Do not add a second new
mechanism.
**Consequences:** Migration code must be idempotent and must not break existing installs (do-not-regress
#12/#15); a hard error on hardening failure must not make the service unable to save a session — define the
fallback (refuse the save and surface it) explicitly. **Blocked on:** human answer to PROJECT_STATE §11 Q3.

## D-07 — CI must run the existing suites before packaging

**Status:** ACCEPTED
**Context:** `.github/workflows/build-release.yml:33-79` runs only the installer-generator test and builds
the installer (`VERIFIED`). 287 C# tests + 41 Node tests exist and pass locally (`RUN`).
**Decision:** Add a `test` job (build + `dotnet test` + the three Node suites) that `build-installer`
depends on, and run `verify-package` on the produced payload.
**Consequences:** PRs get slower by a few minutes; a red suite now blocks a release (intended).

## D-08 — Extensions executing as SYSTEM need a trust gate

**Status:** PROPOSED (human decision required)
**Context:** `ExtensionManifest.cs:73` defaults `runAs` to `system`; `ExtensionManager.cs:894-914` runs
PowerShell as LocalSystem; catalogs are admin-added (`VERIFIED`). ⇒ dashboard admin = SYSTEM.
**Decision:** PROPOSED — choose one: signed extension manifests, publisher allow-list, or explicit
per-extension elevation consent with a visible warning. Until decided, no new SYSTEM execution paths.
**Blocked on:** PROJECT_STATE §11 Q6.

## D-09 — Remove plaintext secrets from command lines where the tool allows it

**Status:** PROPOSED
**Context:** `wfreerdp /p:<pw>` (`RdpSessionCreator.cs:521`), `cmdkey /pass:<pw>` (`:655`),
`sunshine --creds <user> <pw>` (`SunshineManager.cs:554-556`) — all `VERIFIED`. MultiSeat moved RDP
credentials off the command line (`c97b033`, `DOC-ONLY`).
**Decision:** PROPOSED — investigate stdin/credential-file alternatives for each binary (and Sunshine's
`sunshine_state.json` writing path) before changing anything; keep the LSA store as source of truth.
**Blocked on:** third-party capability verification (REFERENCE_AUDIT §3.3).

## D-10 — Auto-update execution model

**Status:** PROPOSED (human decision required)
**Context:** `UpdateInstaller.cs:97-183` downloads a release installer and runs it silently **as SYSTEM**
with a SHA-256 taken from the GitHub API; no Authenticode/publisher check (`VERIFIED`). MultiSeat is
notify-only.
**Decision:** PROPOSED — either verify the Authenticode publisher/signature of the downloaded installer
before execution, or switch to notify-only with a manual install step.
**Blocked on:** whether OpenStreamMS intends to code-sign releases (PROJECT_STATE §11, ROADMAP I-10).

## D-11 — Code is canonical over prose documentation

**Status:** ACCEPTED
**Context:** 14 concrete doc/code contradictions (`PROJECT_STATE.md` §9, `VERIFIED` on both sides).
**Decision:** When docs and code disagree, the code is authoritative; docs are corrected as part of the
issue that touches them. `docs/agent/*` never repeats a doc claim without a code citation.
**Consequences:** `docs/SEAT-AGENT-TODO.md`, `Native/RemoteIdd/TASKS.md|GUIA.md` and `PROJECT_SCOPE.md`
need a dedicated correction issue (ROADMAP I-7).

## D-12 — Only a disposable Windows VM produces runtime evidence

**Status:** ACCEPTED
**Context:** Driver installation, RDP-Tcp replacement, seats and installer behaviour were never executed
in this audit; `tests/README.md:63-64` states the same policy.
**Decision:** Any statement about Windows runtime behaviour is `UNRESOLVED` until reproduced in a
disposable VM and recorded in `WORKLOG.md` with the exact build, OS version and result.
**Consequences:** Several roadmap items are blocked on VM availability (ROADMAP R-1).

## D-13 — `docs/agent/` is the agent operating area

**Status:** ACCEPTED
**Context:** The repo already contains product docs (`README.md`, `ROADMAP.md`, `PROJECT_SCOPE.md`,
`docs/*.md`, `Native/RemoteIdd/*.md`, `SKILLS.md`).
**Decision:** Agent-facing state, decisions, workflow and quality gates live under `docs/agent/`. Existing
product docs are not moved, renamed or deleted by this phase; `ROADMAP.md` (product) and
`docs/agent/ROADMAP.md` (prioritised engineering roadmap) are kept separate on purpose.
**Consequences:** Two roadmaps exist; `docs/agent/ROADMAP.md` links to `ROADMAP.md` for the product view.

---

## Appendix — coordinator resolutions of analyst findings

**A-1 — "No TODO markers in C#" (OpenStreamMS analyst §9).** Re-checked: a case-sensitive
`TODO|FIXME|HACK|XXX` grep finds only Spanish prose ("TODO el fichero"). **ACCEPTED** with that caveat.

**A-2 — "Sunshine Stop() only checks `HasExited`" (MultiSeat analyst §11 Q1).** Partially wrong:
`Stop()` (`:416-438`) calls `RequestGracefulStateFlushAndExit` which opens the PID (`:430`) and only uses
`HasExited` afterwards; `EnsureRunning` uses `IsProcessAlive`. The **substantive** finding (no start-time,
no kept handle, rebind on relaunch, PID zeroed on failure) is confirmed and strengthened in D-05.

**A-3 — "`/api/metrics` is registered outside the auth group".** Corrected: there is no per-endpoint auth
group at all; auth is a global path middleware (`Program.cs:231-289`). `/api/metrics` is protected. The
real risk is design fragility (S14 in `PROJECT_STATE.md`).

**A-4 — "RemoteIdd real-seat test passed vs. not run".** Both statements exist in the repo
(`ROADMAP.md:128-130` vs `Native/RemoteIdd/README.md:1,76`, `TASKS.md:93-103`). **Unresolvable from source;
escalated** (PROJECT_STATE §11 Q4). No decision depends on it.

**A-5 — MinHook licence.** Confirmed BSD-2-Clause, not GPL. Not needed by OpenStreamMS.
