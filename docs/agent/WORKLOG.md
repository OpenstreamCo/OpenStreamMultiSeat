# WORKLOG — chronological record

Append-only. Newest entries at the bottom. Each entry: date, agent/role, what was done, **what was actually
run**, what was learned, and what was left unresolved. Do not rewrite history here; correct it with a new entry.

---

## 2026-12-11 · Phase 0 — Autonomous Development Foundation

**Roles:** Coordinator (lead) · OpenStreamMS Analyst · MultiSeat Analyst · Comparative Architect ·
Independent Reviewer.

### 1. Repository recovery before anything else

- `C:\Projects\OpenStreamMS` presented a **completely empty worktree** (only `.git/`), with the index showing
  474 deleted files. Diagnosis: stale index from an absent/prunable linked worktree, not a real deletion.
- Local `master` was a strict ancestor of `origin/master` (0 ahead / 70 behind).
- Recovery: `git fetch --all --prune` → `git merge --ff-only origin/master` → `git checkout HEAD -- .`.
  Result: clean tree, **491 tracked files** restored, working with `9fb8c5e6`.
- A `git reset --mixed` attempt left 326 phantom deletions and was abandoned; `git checkout HEAD -- .` was the
  correct recovery.

### 2. Branch and baseline

- Created `docs/agent-development-foundation` from `origin/master` (`9fb8c5e6`, "Merge pull request #125 from
  OpenstreamCo/feature/panel-network-access"). Recorded the starting SHA. `master` untouched.
- `dotnet build -c Release` failed with `NETSDK1045` (SDK 9.0.319 cannot build `net10.0-windows`).
  Installed SDK **10.0.405** privately via `dotnet-install.ps1 -Channel 10.0` (no machine-wide change, project
  not retargeted).
- Baseline run (§`QUALITY_GATES.md`): build **0 errors / 17 warnings**; C# tests **287/287**; Node suites
  **18/18, 20/20, 3/3**; publish OK; `verify-http` OK (22 locales); `verify-package` fails on a bare publish
  (expected — native payload absent).
- `dotnet test` (VSTest) aborts in this environment with `Win32Exception (5)` at
  `Process.set_EnableRaisingEvents`. Confirmed environmental by reproducing the same failure directly on a
  process handle. Worked around with an **out-of-repo** in-process `xunit.runner.utility` 2.9.3 runner to get a
  genuine 287/287 result. Nothing in the repo was changed to make tests run.

### 3. Analysis

- *OpenStreamMS Analyst*: full-repo static analysis (394-line report, scratch, later moved out of the repo).
- *MultiSeat Analyst*: cloned `vibesoftwarecoder/MultiSeat` at `f42acdfe` and produced 44 candidate findings
  (`MS-001…MS-044`, 555-line report, kept outside the primary repo).
- *Comparative Architect*: 30-row feature comparison → ADOPT / ADAPT / REJECT / INVESTIGATE.

### 4. Coordinator spot-verification (claims that did not survive)

Three analyst claims were corrected before they reached the deliverables — recorded as `A-1…A-5` in
`DECISIONS.md`:

- "Sunshine `Stop()` only checks `HasExited`" — partly wrong; `Stop()` opens the PID first. The **substantive**
  finding (PID-only identity, rebind on relaunch, PID zeroed in the failure path) was confirmed and made the
  basis of D-05.
- "`/api/metrics` is registered outside the auth group" — wrong; there is no per-endpoint auth group at all,
  auth is a **global path middleware**. Corrected to a design-fragility finding (S14).
- "No TODO markers in C#" — true only for case-sensitive markers; Spanish prose contains the word "TODO".

Additional coordinator confirmations (all `VERIFIED` by reading source): Sunshine PID-only identity; SecureFile
no-op outside SYSTEM; cookie `Secure` only on HTTPS; seat pipe `AuthenticatedUserSid` ACL + PID validation;
RemoteIdd IOCTL validation; native tests genuinely wired into `build.cmd` with `|| exit /b 1`; every `.ps1`
parses under PowerShell 7 (PS 5.1 not testable here); `/api/*` all pass through the auth middleware.

### 5. Documents written

`AGENTS.md`, `CLAUDE.md`, `docs/agent/PROJECT_STATE.md`, `REFERENCE_AUDIT.md`, `DECISIONS.md`, `ROADMAP.md`,
`WORKFLOW.md`, `QUALITY_GATES.md`, `HANDOFF.md`, this `WORKLOG.md`. All additive; no existing file modified.

### 6. Independent review

The Independent Reviewer was tasked to attack the deliverables: verify every cited `path:line`, judge the D-05
reasoning against `ProcessInSession.cs`, re-rate S1–S17 and the machine-mutation table, check licensing, check
regression risk and link/ID consistency. Findings and their resolution are appended below once received.

### 7. Learned / carry forward

- **Analyst claims need line-level verification.** Three of the highest-profile ones were partly or wholly
  wrong. The repository, not the report, is the source of truth.
- **The biggest product gap is not a feature, it is the absence of any runtime verification.** 287 tests pass,
  but nothing in this repository has ever been proven on hardware by this team. Every seat, driver, installer
  and RDP statement in the docs is `UNRESOLVED`.
- **The most dangerous code in the repo is the installer**, not the application: unrequested test-signed
  drivers, a trusted-root import, a replaced RDP protocol provider and an unconditional restart.
- **The cheapest high-value fix is CI**: 287 tests exist and CI never runs them.

### 8. Independent review outcome — and what it caught (same session)

The Independent Reviewer returned **REQUEST CHANGES** with three blockers. All three were re-verified by the
coordinator against source before being accepted; **all three were correct, and two of them were errors of
mine, not of the analysts.**

- **B1 — a symbol I invented.** The docs claimed `SecureFile.RestrictToAdminsAfterReplace` re-applied ACLs
  *after* `File.Move`. No such symbol exists. The real code hardens the `.tmp` file **before** the move
  (`StreamSessionService.cs:1075-1078`, `ServiceConfig.cs:139-142`), i.e. Ox already avoids the MultiSeat
  `65d5bca` bug. Corrected everywhere; the finding was downgraded to "create-then-harden window + silent
  failure + no read-time check". **Lesson: a plausible API name is not evidence. Grep before naming a
  symbol, even in a document about being careful with evidence.**
- **B2 — licensing understated.** `THIRD_PARTY_NOTICES.md` calls the bundled binaries "unmodified", but
  `Sunshine/sunshine.exe` is OpenStreamMS's own **modified** GPL-3.0 fork. That is a licence obligation
  (source offer + licence text), not a wording nit. Added to `AGENTS.md` §8, `REFERENCE_AUDIT.md` §6 and
  `ROADMAP.md` Issue J.
- **B3 — D-05's causal chain was wrong.** Two claims did not survive: (i) `LaunchInSession` cannot lose a
  live PID — its only throw is at `ProcessInSession.cs:215`, before the spawn; (ii) a zero PID does **not**
  cause a 5 s relaunch loop, because `UnexpectedExit` triggers a bounded full session restart
  (`StreamSessionService.cs:990-994`). The reviewer also found a **better** root cause that I had missed:
  `ForceStopInternal` discards the `SunshineManager` (`:785`) while `Stop()` swallows every kill failure
  (`:427-438`), so a failed kill can orphan a Sunshine invisibly. D-05 was rewritten to separate
  **verified code facts** from **refuted hypotheses** from the **still-unresolved failure scenario**.

Also corrected from the review: the mutation table was missing six real machine changes (ViGEmBus/HidHide
install, the panel firewall rule, COM registration of the provider, provider/driver log ACLs, the
`ShutdownPrivilege` *grant* journal, `TermService` `Start` raising, `HKLM\SOFTWARE\OpenStreamMS`);
`ConsoleLockGuard` is under `Services/Seats`, not `Core/Helpers`; the LocalSystem proof at `Program.cs:582`
is an *implicit* `sc create` default, not an explicit account; S2/S3/S8 severities were raised (S2 to
Critical) and a new S17 added for the trusted-root import; several line ranges and counts were corrected
(MultiSeat tests: 111 files / 1,054 attributes; `security-posture.md`: 289 lines).

**What this says about the process:** the two-analyst → coordinator → independent-reviewer chain worked
exactly as intended. The reviewer found three things the first two roles did not, and one of them (B1) was a
fabrication that would have shipped as fact. The `UNRESOLVED` label on D-05 is the honest end state: the
code facts are proven, the failure mode is not.

### 9. Left unresolved (needs a human)

`PROJECT_STATE.md` §11 Q1–Q9, in particular the driver-install default (Q1), the panel default (Q2), the
secret store (Q3), the extension trust gate (Q6) and the contradictory RemoteIdd release-status claims (Q4).
