# HANDOFF — state for the next agent

> Read this first, then [`AGENTS.md`](../../AGENTS.md), then the sections of
> [`PROJECT_STATE.md`](PROJECT_STATE.md) that your task touches. Total: ~20 minutes, and it will save you
> from repeating a four-hour audit.

---

## 1. Where things stand

| | |
|---|---|
| **Branch** | `docs/agent-development-foundation` (docs-only, off `origin/master`) |
| **Base / starting commit** | `9fb8c5e65f0d7fa90e97af42a7867efbf19a9391` |
| **Phase** | **Phase 0 complete** (foundation docs). **No application code was modified.** |
| **Product code state** | unchanged from `9fb8c5e6` |
| **Next phase** | Phase 1 (code) — blocked on human answers, see §5 |
| **Newest release** | `v2.3.2` (repo `csproj` still says `2.0.0`; CI injects the tag version) |

### What Phase 0 delivered (all new files)

- `AGENTS.md` — operating instructions for every coding agent (single source of truth).
- `CLAUDE.md` — thin pointer to `AGENTS.md` (kept tiny on purpose — no duplicate rules).
- `docs/agent/PROJECT_STATE.md` — verified architecture, component map, machine mutations, security
  findings (S1–S17), test reality, 14 documentation conflicts, do-not-regress list, open questions.
- `docs/agent/REFERENCE_AUDIT.md` — MultiSeat map, 30-row feature comparison, ADOPT/ADAPT/REJECT/
  INVESTIGATE with transfer plans, Ms regression-history lessons, licence verification.
- `docs/agent/DECISIONS.md` — ADR-lite D-01…D-13 + coordinator resolutions (`A-1`…`A-5`) of analyst claims.
- `docs/agent/ROADMAP.md` — prioritised P0–P3 plan, work items with acceptance criteria, 9 ready-to-paste
  GitHub Issues, sequencing.
- `docs/agent/WORKFLOW.md` — task lifecycle, branch/PR rules, multi-agent coordination, review protocol.
- `docs/agent/QUALITY_GATES.md` — the 12 gates, exact commands, the VSTest trap and its workaround.
- `docs/agent/WORKLOG.md` — chronological record of the audit.

**No existing file was modified, renamed or deleted.** `README.md`, `ROADMAP.md` (root), `PROJECT_SCOPE.md`,
`SKILLS.md` and all source remain untouched.

---

## 2. What was actually executed (do not re-litigate, but re-run if you change code)

Ran 2026-12-11 at `9fb8c5e6`, SDK 10.0.405, Node v26.15.0:

- `dotnet build -c Release` → **0 errors, 17 warnings**
- C# xUnit suite → **287 passed / 0 failed** (via an in-process `xunit.runner.utility` runner; see
  `QUALITY_GATES.md` §2 — plain `dotnet test` aborts in this environment with a `Win32Exception (5)` from
  the test host, which is an environment restriction, **not** a product defect)
- `node --test tests/i18n.test.cjs` → 18/18 · `tests/i18n-backend.test.cjs` → 20/20 ·
  `tests/installer-generator.test.cjs` → 3/3
- `dotnet publish -c Release -r win-x64 --self-contained true` → success
- `node tests/verify-http.cjs` against a generated validation host → pass (22 locales HTTP 200)
- `node tests/verify-package.cjs` on a bare publish → **fails as expected** (native payload missing)

**Never run:** installer, native builds/tests, drivers, service install/uninstall, `--purge-data`, any RDP
session, any seat, any Sunshine process, the Playwright browser suite. **No Windows runtime behaviour has
been verified by anyone on this project yet** — that is the single biggest gap (`ROADMAP.md` R-1).

---

## 3. The five things you must not get wrong

1. **Code is canonical.** Fourteen doc/code conflicts exist (`PROJECT_STATE.md` §9). Do not "fix" code to
   satisfy a stale doc, and do not trust `ROADMAP.md`/`GUIA.md`/`TASKS.md` about status.
2. **Journals are load-bearing.** `%ProgramData%\OpenStreamMS` journals restore machine-wide changes on
   service start and uninstall. Do not delete, skip or reorder them (`AGENTS.md` §2.3).
3. **Do not "fix" the Sunshine PID with a start-time check alone**, and do not repeat the refuted
   "relaunch loop / duplicate Sunshine" story. Read `DECISIONS.md` D-05 first: the verified defect is
   *unverifiable identity + swallowed kills + a discarded manager*, and the failure scenario is still
   `UNRESOLVED` pending `ROADMAP.md` R-2. Two plausible-sounding chains about this code were wrong; assume
   the next one you form is too until the VM shows it.
4. **Do not fix defects in a docs-only branch.** The known defects (D-04) are documented, not fixed, on
   purpose. Fixing one requires its own Phase 1 branch, tests and review.
5. **Runtime claims need a VM.** `AGENTS.md` §2.5 / D-12. Static inspection is not evidence.

---

## 4. Where the risk concentrates

| Risk | Where | Status |
|---|---|---|
| Unconditional test-signed driver install + trusted root import; docs call it "optional" | `Core/Installer/setup.iss:95-121`, `Native/RemoteIdd/Provider/install.ps1:89-101` | `VERIFIED` in code; **needs human decision** (Q1) |
| `RDP-Tcp` provider replacement can leave RDP not listening if it fails | `install.ps1:10-14`, mitigated by `RdpWrapperManager.cs:199-241` | `VERIFIED`; reconcile on real hardware |
| Plaintext Windows/Sunshine passwords in `sessions.json` next to the exe | `StreamSessionService.cs:1044-1069` | `VERIFIED`; decision D-06 |
| Panel defaults to LAN plain HTTP; cookie `Secure` only on HTTPS | `PanelNetworkAccess.cs:23,43-44`; `AuthService.cs:197` | `VERIFIED`; decision needed (Q2) |
| Extensions run third-party PowerShell as SYSTEM | `ExtensionManifest.cs:73`, `ExtensionManager.cs:894-914` | `VERIFIED`; decision D-08 |
| Auto-update runs a downloaded installer as SYSTEM, no Authenticode check | `UpdateInstaller.cs:97-183` | `VERIFIED`; decision D-10 |
| CI ships installers without running any test suite | `.github/workflows/build-release.yml:33-79` | `VERIFIED`; fix is `ROADMAP.md` F-4 (needs no VM) |
| Sunshine identity, swallowed kills, discarded manager | `SunshineManager.cs:45,405-438,500-508`; `StreamSessionService.cs:785` | code facts `VERIFIED`; failure scenario `UNRESOLVED`, VM test R-2 |
| Plaintext `sessions.json`; ACL is applied **before** the move (correct) but the temp file is created with inherited rights and failures are only warnings | `StreamSessionService.cs:1075-1078`; `SecureFile.cs:44-47` | `VERIFIED`; decision D-06 |

---

## 5. Blocked on humans (do not guess these)

From `PROJECT_STATE.md` §11 — the ones that matter most:

- **Q1** Should RemoteIdd + OsmsPad with a one-use test certificate remain an unconditional install, or
  become opt-in (or move to a signed driver)?
- **Q2** Should the panel default to loopback instead of LAN, and require HTTPS for LAN access?
- **Q3** Which store replaces plaintext session passwords (DPAPI / LSA / Credential Manager)? → D-06
- **Q6** What trust gate governs SYSTEM-executed extensions? → D-08
- **Q4** Is the RemoteIdd "real-seat test passed" claim (`/ROADMAP.md:128-130`) or "D2 not run"
  (`Native/RemoteIdd/README.md:1,76`, `TASKS.md:93-103`) authoritative? Unresolvable from source.

Until these are answered and `DECISIONS.md` updated, Phase 1 items marked `PROPOSED` must not be implemented.

---

## 6. Recommended next steps, in order

1. **Get this docs PR reviewed and merged** (it is additive only; no source touched).
2. **Answer Q1–Q3** and record the answers in `DECISIONS.md` (status `PROPOSED` → `ACCEPTED`).
3. **Stand up the disposable Windows VM** and run `ROADMAP.md` R-1 — record results in `WORKLOG.md`.
   This unblocks every other verification and is the highest-value hour available.
4. **No-VM-needed wins, in parallel:** `ROADMAP.md` F-4 (CI test gate) and F-6 (security-posture
   disclosure). Both are low risk and independent of hardware.
5. Then F-1 (Sunshine identity, informed by R-2), F-2 (seat lifecycle gate), F-3 (launch postcondition).

---

## 7. Environment notes for the next agent

- **.NET 10 SDK required** (`net10.0-windows`). A local copy was installed at
  `C:\Projects\_tools\dotnet10` during this audit; set `DOTNET_ROOT` and prepend it to `PATH`.
  Do not retarget the project.
- **`dotnet test` may abort** in sandboxed/hardened environments (`Win32Exception (5)` in
  `Process.set_EnableRaisingEvents`). Use the in-process runner described in `QUALITY_GATES.md` §2, and say
  so when reporting results.
- **Build artefacts were kept out of the repo** under `C:\Projects\_build\` (`osms-baseline`,
  `osms-publish`, `xunit2`, `vh`). Nothing outside the two new doc files and `docs/agent/*` was added to the
  working tree.
- **Reference clone:** `C:\Projects\_ref\MultiSeat` @ `f42acdfe…`, with the analyst report
  `ANALYSIS_MULTISEAT.md`. Treat it as read-only.
- **GitHub:** the authenticated account is `Dani6ca-T`; upstream `OpenstreamCo/OpenStreamMultiSeat` is
  **pull-only** for that account, so pushes go to the `Dani6ca-T/OpenStreamMS` fork and the PR targets
  `OpenstreamCo/OpenStreamMultiSeat:master`. Do not change the default branch, do not force-push, do not merge.

---

## 8. If you are stuck

- Repo contradicts `PROJECT_STATE.md` → stop and report; do not silently re-baseline the document.
- A test fails that you did not cause → report; do not "fix" it opportunistically.
- You cannot verify a claim the change depends on → stop (that is what `UNRESOLVED` is for).
- Anything in `AGENTS.md` §12 → escalate to a human before touching it.
