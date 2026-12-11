# REFERENCE AUDIT — MultiSeat vs OpenStreamMS

> **Primary product:** OpenStreamMS @ `9fb8c5e6` (`OpenstreamCo/OpenStreamMultiSeat`).
> **Reference:** MultiSeat @ `f42acdfe0427b79703557ade5f9a2bf8bcc3f36c` ("release: 0.6.28", 2026-12-07,
> 288 commits, `vibesoftwarecoder/MultiSeat`).
> **Method:** two independent static analysts (full source + git history of both repos), then coordinator
> spot-verification of every claim used in a decision. **No build, test or runtime check was executed in
> either repository during this audit.** All runtime statements are attributed to repo docs/commit
> messages and labelled accordingly.
> **Labels:** `VERIFIED` · `DOC-ONLY` · `INFERRED` · `UNRESOLVED`.
> **Candidate IDs** `MS-###` are the reference analyst's original IDs and are stable; use them in issues.

---

## 0. Executive summary

MultiSeat and OpenStreamMS solve the **same user problem with opposite architectures**.

- **OpenStreamMS** is a *service-side session factory*: LocalSystem service → loopback RDP (`127.0.0.2`) →
  own IddCx driver + RDS protocol provider → per-session Sunshine + per-seat capture/presenter. It pays
  for this in installer risk (test-signed driver, trusted root) but **pays nothing in RDP security
  posture**.
- **MultiSeat** is a *console-driven RDP client farm*: the service drives `mstsc /v:127.0.0.2` sessions,
  which forces RDPWrap (`termsrv.dll` patching), **NLA disabled machine-wide**, machine-wide certificate
  warning suppression, and a hidden resident `mstsc` per seat. In exchange it **does not create sessions
  itself** and does no display-capture engineering.

**Therefore:** almost nothing of MultiSeat's *session, display, audio or input architecture* should be
ported. Its value is in **engineering discipline around processes, state, secrets and deployment** — the
classes of bug both products share. The highest-value product weakness found — **Sunshine is identified by a
bare PID, every kill path swallows its failure, and the manager object holding the identity is discarded on
restart** — is the same class MultiSeat fixed twice (`bd623ad`, `c704e3e`). (An earlier draft described this
as a "relaunch loop / duplicate Sunshine"; independent review **refuted** that specific chain — see
`DECISIONS.md` D-05. The identity weakness itself stands, and its failure scenario is `UNRESOLVED` pending a VM.)

**Licence:** both MIT. MultiSeat's only non-MIT payload is vendored MinHook (BSD-2-Clause) in
`src/MultiSeat.SteamIsolation/third_party/minhook/`, which OpenStreamMS does not need. Separately, this repo
already redistributes its **own modified GPL-3.0 Sunshine build**, and its notice wrongly calls that binary
"unmodified" (§6, `PROJECT_STATE.md` §1).

---

## 1. MultiSeat architecture map (verified)

| Layer | What it is | Evidence |
|---|---|---|
| `src/MultiSeat.Service` | ASP.NET Core + Windows service; seat manager, Apollo (Sunshine fork) supervision, input, accounts, updates, diagnostics | `MultiSeat.Service.csproj`, `Program.cs` (402 lines, 25+ CLI helper modes) |
| `src/MultiSeat.Shared` | shared DTOs/constants | project |
| `src/MultiSeat.Dashboard` | npm/Vite dashboard (Node 20), vitest + jsdom | `package.json`, `ci.yml` |
| `src/MultiSeat.SteamIsolation` | native Steam shim + MinHook (BSD-2) | `CMakeLists.txt`, `third_party/minhook/LICENSE.txt` |
| `src/MultiSeat.Tests` | xUnit 2 + Moq, **1,054** `[Fact]`/`[Theory]` attributes over 108 files (≈1,240 cases once `[InlineData]` expands; 23,241 LOC) | `MultiSeat.Tests.csproj` (recounted at `f42acdfe`) |
| `scripts/` | PowerShell installer/prerequisites + `lint-scripts.ps1` (PS 5.1 **and** 7) | `.github/workflows/ci.yml` |
| `docs/security-posture.md` | explicit machine-change + blast-radius disclosure (289 lines) | file |

**Session model:** seats are RDP surfaces. `mstsc /v:127.0.0.2` is launched from the console; a hidden
resident client plus separate-desktop keepalive and a `timeout.exe` anchor keep the session alive.
`DOC-ONLY` (product docs + commit messages) — consistent with the absence of any `LogonUser` /
`CreateProcessAsUser` session-creation path in source `VERIFIED`.

**Environment cost of that model** (all `VERIFIED` in installer/scripts): RDPWrap patches `termsrv.dll`;
NLA disabled machine-wide; `AuthenticationLevel=0` + `AllowUnsignedFiles=1` machine-wide; RDPWrap adds an
**ungrouped 3389 firewall rule** that the documented "close" command does not remove.

**State:** seats live in memory only — a service restart drops every seat. `VERIFIED`.

---

## 2. OpenStreamMS vs MultiSeat — feature-by-feature comparison

Legend for **Verdict**: `ADOPT` (port the idea as-is) · `ADAPT` (port the idea, re-implement for our
architecture) · `REJECT` (do not port) · `INVESTIGATE` (needs evidence/decision first).
`Ox` = OpenStreamMS side, `Ms` = MultiSeat side.

| # | Capability | OpenStreamMS (Ox) | MultiSeat (Ms) | Verdict | Rationale |
|---|---|---|---|---|---|
| 1 | **Seat/session creation** | Service creates sessions directly: loopback RDP `127.0.0.2` + own RemoteIdd display `VERIFIED RdpSessionCreator.cs:104-133` | Drives `mstsc` from console; no session creation API. Forces RDPWrap + NLA off `DOC-ONLY` | **REJECT** | Ms's model is a security regression (patched `termsrv.dll`, NLA off machine-wide). Ox is structurally superior. |
| 2 | **Multi-session enablement** | Own IddCx remote display via an RDS protocol provider; no wrapper installed `VERIFIED RdpWrapperManager.cs` | RDPWrap/TermWrap patches `termsrv.dll` | **REJECT** | Vendor-patched system binary, breaks on updates, unsupported. |
| 3 | **Display model** | Own IddCx display + SudoVDA option; client resolution over IOCTL v2 `VERIFIED Native/RemoteIdd/Driver.cpp:712-739` | RDP primary 640×480 + virtual secondary; resolution only at reconnect; DPI write/read-back | **REJECT** (mechanics) / **ADAPT** (apply at reconnect) | Ms's display handling is a workaround for a topology Ox does not have. The *write-then-read-back DPI verification* idea is still worth auditing (see MS-033 class). |
| 4 | **Streaming-host process management** | `SunshineManager`: PID-only identity, rebind on relaunch, `_sunshinePid = 0` on failure `VERIFIED SunshineManager.cs:45,93-107,282-299,345-349,500-508` | OS-verified `{Pid, StartTime}`, handle kept live, one ownership predicate, exit-code-observable launch | **ADOPT (high priority)** | The only candidate that fixes a *live product defect* in Ox (see D-05 / MS-005/006/007). |
| 5 | **Per-seat lifecycle serialisation** | Two `lock`s + `ConcurrentDictionary` in `SeatManager`; no per-seat gate `VERIFIED` | `SeatLifecycleGate` (per-seat `SemaphoreSlim`, 30 s timeout, double-dispose guard) `VERIFIED SeatLifecycleGate.cs` | **ADOPT** | `MS-001`. Prevents start/stop/monitor interleaving on the same seat. |
| 6 | **Seat/state machine** | Enums + ad-hoc transitions | Single `TransitionTo`, table enforced only in tests `VERIFIED SeatState.cs` | **ADAPT** | `MS-002`. Enforce in tests, log loudly in production. |
| 7 | **Health monitor / recovery** | `OpenstreamService` 5 s loop `EnsureRunning` | Reconcile with merge window + **budget per account** + pure `Decide()` | **ADAPT** | `MS-009`. Directly relevant to D-05's thrash scenario. |
| 8 | **Cross-session launch verification** | Launch then trust `LaunchInSession` result (returns PID) | `ProcessIdToSessionId` postcondition check, kill+throw on mismatch `VERIFIED ProcessInjector.cs` | **ADOPT** | `MS-011`. Cheap, removes a whole "landed in wrong desktop" class. |
| 9 | **Session identity persistence after reconnect** | — | Persist new session id after recreate; leave error state | **INVESTIGATE** | `MS-004`. Ox recreates RDP sessions too; need to confirm it persists the new id. |
| 10 | **Virtual display driver** | Own RemoteIdd (test-signed) + optional SudoVDA | SudoVDA + MttVDD detection | **REJECT** (as a dependency) | Ox's own driver is architecturally better. The *detection* lesson (hardware-id based, MS-036) applies to Ox's ViGEm/HidHide/SudoVDA detection. |
| 11 | **Audio routing/isolation** | `AudioSessionMuter`, `SeatAudio`, composite audio `UNVERIFIED` | Per-session audio by muting the hidden `mstsc` forever; `SharedHost` audio wedges host | **REJECT** | Mechanism is a consequence of Ms's RDP client model. **INVESTIGATE** only for diagnosing Ox's own audio paths (ROADMAP "hardware check"). |
| 12 | **Controller/input isolation** | HidHide session jail + ViGEm serials + own OsmsPad HID driver `UNVERIFIED` | HidHide `!session` inverted rules pinned to one driver build; documented no-op keyboard/mouse hook | **REJECT** (mechanics) / **ADAPT** (probe idea) | `MS-021` — "denied vs not found" probe distinguishes a working cloak from a silent no-op. High value for Ox's HidHide layer. |
| 13 | **Windows account management** | isolated `osms-*` users, LSA-kept passwords, profile dirs `VERIFIED` | DPAPI store with explicit scope tag; well-known SIDs; privilege normalisation at start; profile pre-create | **ADAPT** | `MS-016`, `MS-017`, `MS-018`, `MS-019`. Ox already has a store (LSA + plaintext JSON) — see D-06. |
| 14 | **Service reliability / crash recovery** | Health loop, RemoteIdd self-heal, journaled machine state | Budgeted reconcile, power-aware lifetime, resume settle delay | **ADAPT** | `MS-009`, `MS-010`. Ox's self-heal (invariant 3) must stay authoritative. |
| 15 | **Installer, prerequisites, safe deployment** | Inno Setup, unconditional test-signed driver install, `NeedRestart` always true | stage→verify→whole-folder replace, byte-for-byte config backup, rollback, file-held pre-flight | **ADOPT (high priority)** | `MS-034`, `MS-035`. Ox installs into a live folder next to the exe; config loss on upgrade is a real risk. |
| 16 | **Dashboard & API architecture** | Global path middleware + per-route exemptions; Scalar/OpenAPI `VERIFIED Program.cs:231-289` | Key middleware covering `/api` **and** `/ws`, one public route, loopback default | **ADAPT** | `MS-028`, `MS-029`. Adopt "exemption coverage" + loopback default; do not adopt key scheme. |
| 17 | **Security posture disclosure** | none | `docs/security-posture.md` (machine changes, blast radius, survives uninstall) | **ADOPT (high priority)** | `MS-020`. Highest trust-per-effort item; Ox changes RDP-Tcp + trusted root and never tells the user. |
| 18 | **Logging / diagnostics / troubleshooting** | `--diagnostics` bundle, logger, per-session logs | EventLog provider rule (Information was being dropped), 25 measurement helper modes, `--log-filters` | **ADOPT (EventLog check) + ADAPT (helper modes)** | `MS-030`, `MS-033`. Ox must verify its own Event Log level path before claiming support quality. |
| 19 | **Configuration management & upgrades** | `service.config.json` + `sessions.json` + `seats.json` next to exe | Layered `appsettings.local.json` (highest precedence, gitignored), runtime-mutable singleton | **ADAPT** | `MS-031`, `MS-032`. Ox's `PreserveNewest` upgrades can revert user config — needs a backup/merge story (pairs with MS-034). |
| 20 | **Testing strategy** | 287 executed tests, pure logic + in-memory HTTP; CI runs none of them | 1,240 tests via pure decision functions + delegate seams; CI build+test+lint; **zero** real E2E | **ADOPT (seam pattern + CI gate)** | `MS-038`–`MS-042`. Copy the *pattern* (pure `Decide()` + injected OS delegates), not the files. |
| 21 | **CI / quality gates** | installer-generator + locale diff + installer build only | build+test, dashboard build+test+audit, PS lint 5.1/7, tag↔version gate | **ADOPT** | `MS-038`, `MS-040`, `MS-041`. Ox's CI never runs `dotnet test` — a red suite cannot block a release. |
| 22 | **Secrets at rest** | plaintext in `sessions.json`; `SecureFile` is a no-op outside SYSTEM and swallows failures; ACL **is** applied before the move (correct) but the temp file is created with inherited rights `VERIFIED` | DPAPI + per-file DACL applied on **read** as well as write + well-known SIDs | **ADAPT (high priority)** | `MS-014`, `MS-016`. Ox already avoids Ms's after-rename bug; the remaining gap is the create window and the silent failure. |
| 23 | **Secrets on command lines** | `/p:<pw>`, `cmdkey /pass:`, `--creds <pw>` `VERIFIED` | Writes RDP credential through a pipe instead of `cmdkey` (`c97b033`) | **INVESTIGATE** | Ox is constrained by third-party CLIs (`wfreerdp`, Sunshine); confirm whether Sunshine has a stdin/credential-file alternative. |
| 24 | **Auto-update** | downloads installer, SHA-256 vs GitHub API, runs as SYSTEM, no Authenticode | notifications only, opt-in, never installs | **INVESTIGATE → likely ADAPT** | Ox's auto-update as SYSTEM without publisher verification is a supply-chain risk (S7). |
| 25 | **Extensions running as SYSTEM** | arbitrary GitHub/zip PowerShell as SYSTEM `VERIFIED` | no equivalent | **INVESTIGATE** | No reference to copy; decision needed (D-08). |
| 26 | **Per-session networking / USB forwarding** | NetHook design only | usbip-win2 forwarding with safety tests | **REJECT (now) / INVESTIGATE (later)** | Different mechanisms; Ox's roadmap already has its own design (`ROADMAP.md:55-115`). |
| 27 | **Steam isolation** | own `SteamHook` + NetHook | inline `kernelbase` patching via MinHook (BSD-2) | **REJECT** | Fragile, AV-sensitive; Ox already has its own hook. |
| 28 | **Persistent seat state** | `seats.json` persisted `VERIFIED Seat.cs:136` | in-memory only, seats lost on restart | **KEEP Ox** | Ox is better; do not adopt Ms's model. |
| 29 | **Console-owner authorisation** | tray bypass: loopback + console session owner `VERIFIED Program.cs:484` | pure predicate `SeatSidsFrom` for host-USB actions | **ADAPT** | `MS-043`. Make Ox's console-owner rule a pure, unit-tested predicate. |
| 30 | **Privileged control channel ownership** | seat pipes: PID validation, session-0 server `VERIFIED` | verify pipe owner == port owner via TCP table | **ADAPT** | `MS-044`. Complements Ox's existing PID check for the Sunshine proxy/control paths. |

---

## 3. Candidates worth adopting, with transfer plans

Every transfer below follows the "source path → destination → rationale → risks → verification" rule
required for Phase 0. Effort: S ≤ 1 day, M ≤ 1 week, L > 1 week (single experienced Windows dev).

### 3.1 ADOPT — high priority

#### MS-005/006/007 — OS-verified streaming-host process identity
- **Source (Ms):** `src/MultiSeat.Service/Sessions/LaunchedProcess.cs` (handle kept open, `TryGetExitCode`
  null = unknown), `Streaming/ApolloManager.cs` + `Sessions/ProcessInjector.cs` (`{Pid, StartTime}`
  capture/compare), `Streaming/ApolloOwnership.cs` (single ownership predicate). Commits `bd623ad`,
  `c704e3e`, `d23ca79`, `b4389ea`.
- **Destination (Ox):** `Services/Sunshine/SunshineManager.cs` (identity + relaunch), plus a small shared
  `ProcessIdentity` helper under `Core/Helpers/`.
- **Rationale:** Ox's identity is a bare PID with no start time, every kill path swallows its own failure
  (`Stop()` `:427-438`, `KillProcessTree` `:405-414`), and the manager object is thrown away on restart
  (`StreamSessionService.cs:785`). A stale or reused PID can therefore be reported healthy or killed, and a
  failed kill can be invisible. Traced (with the refuted hypotheses) in `DECISIONS.md` D-05.
  **Note:** the first draft of this audit claimed a "relaunch every 5 s / duplicate Sunshine" loop. Review
  **refuted** that: `UnexpectedExit` triggers a bounded full session restart, and `LaunchInSession` cannot
  lose a live PID (it throws at `:215`, before spawning). Do not resurrect that claim.
- **Risks:** `ProcessInSession.LaunchInSession` currently closes `PROCESS_INFORMATION.hProcess` and returns
  only the `int` PID (`:228-229`) — so Ox keeps no handle **by choice, not by limitation**: the handle is
  already there at `:214`. Changing that is a contract change for the seat agent/host/HUD callers and must
  be done as an additive overload. A start-time read taken after launch is a lower-assurance identity than
  a kept handle. Also: `Kill(entireProcessTree: true)` on the *new* identity must not kill console
  processes.
- **Verification:** unit tests over a pure `SunshineIdentity.IsSame(launched, current)` predicate with
  injected start-time/PID sources (no OS calls); a test that a failed `Stop()` surfaces instead of being
  swallowed; manual VM test (ROADMAP R-2): kill Sunshine externally → exactly one `sunshine.exe` remains
  after recovery, and a deliberately stale PID does not kill an unrelated process.
- **Effort:** M.

#### MS-001 — Per-seat lifecycle gate
- **Source (Ms):** `src/MultiSeat.Service/Sessions/SeatLifecycleGate.cs` (70 lines), commits `201d683`,
  `5dbf939`.
- **Destination (Ox):** new `Services/Seats/SeatLifecycleGate.cs`; used by `SeatManager.DoStart`,
  `SeatManager.Stop` and any seat mutation invoked from the API/monitor.
- **Rationale:** `SeatManager` serialises with two broad `lock`s but has no per-seat exclusion; a
  dashboard start racing a monitor restart can interleave device reservation and pipe creation.
- **Risks:** deadlock if a gated operation calls another gated operation for the same seat (Ms documents
  this as a known constraint). Must be acquired **before** touching the seat registry, not after.
- **Verification:** xUnit with a fake slow operation: two concurrent starts ⇒ second waits; stop during
  start ⇒ serialised; timeout raises `TimeoutException` (not cancellation); double-dispose does not
  over-release.
- **Effort:** S–M.

#### MS-011 — Verify the postcondition of every cross-session launch
- **Source (Ms):** `Sessions/ProcessInjector.cs` (`c6141ce`): refuse console-session target;
  after launch `ProcessIdToSessionId` and kill+throw on mismatch.
- **Destination (Ox):** `Core/Helpers/ProcessInSession.cs` (single choke point for
  `LaunchInSession`), used by Sunshine, seat agent, seat host and HUD.
- **Rationale:** `LaunchInSession` returns a PID that is currently trusted; "landed in the right session"
  is an assumption, not a check.
- **Risks:** legitimate early-exit processes (e.g. `sunshine --creds`) could look like a mismatch if the
  check races exit; therefore check **before** waiting and tolerate "process already exited".
- **Verification:** unit test of a pure `SessionMatches(expected, actual)` decision + manual VM: launch
  HUD into a seat session and assert the reported session id.
- **Effort:** S.

#### MS-034 / MS-035 — Safe installer upgrade (config backup + file-held pre-flight)
- **Source (Ms):** `scripts/lib/install-lib.ps1` (`Install-Payload`: stage → verify → whole-folder
  replace; `Restore-DirectoryFromBackup`; `Protect-BackupDirectory`; 3 retained backups),
  `scripts/lib/install-lib.ps1` (`Install-Payload`, `Restore-DirectoryFromBackup`, `Protect-BackupDirectory`, `Test-FileHeld:543`, `Invoke-StopWhenNotBlocked:717`). Commits `1a81388`,
  `98b5cfa`, `e2a3abf`.
- **Destination (Ox):** `Core/Installer/setup.iss` (Pascal `InitializeSetup`/`BeforeInstall` hooks) and/or a
  new PowerShell helper invoked from `[Run]`; must protect `service.config.json`, `sessions.json`,
  `seats.json`.
- **Rationale:** `build-installer.bat` follows Sunshine's `PreserveNewest` logic for mutable config and
  Ox writes state **next to the exe**; the repo already has a test asserting same-version upgrade excludes
  mutable config from wildcard copying (`installer-generator.test.cjs`), which shows the risk is known.
  A failed in-place copy can leave an unrecoverable mix.
- **Risks:** Inno Setup uninstall/upgrade ordering; must not delete user state on downgrade; must work
  while the service holds the exe (`Test-FileHeld`).
- **Verification:** out-of-repo PowerShell unit tests over pure helpers (path list, backup naming,
  retention count); VM: upgrade with a modified config → config preserved byte-for-byte; upgrade with the
  service running → refuses with the holding process named.
- **Effort:** L.

#### MS-020 — Machine-change disclosure (`docs/security-posture.md`)
- **Source (Ms):** `docs/security-posture.md` (289 lines).
- **Destination (Ox):** new `docs/SECURITY-POSTURE.md` (product doc, not agent doc) summarising
  `PROJECT_STATE.md` §5/§6, and a one-screen notice in the installer.
- **Rationale:** Ox installs a test-signed driver, imports a **trusted root**, replaces `RDP-Tcp`'s
  protocol provider and alters single-session/shutdown/lock policy. Users are currently not told this
  (`README.md:71` installer summary omits it).
- **Risks:** none technical; wording must not overstate what uninstall restores.
- **Verification:** documentation review only.
- **Effort:** S.

#### MS-038 / MS-040 / MS-041 (+ MS-030) — CI gates
- **Source (Ms):** `.github/workflows/ci.yml` (build+test, PS 5.1 **and** 7 lint, npm audit triage with
  transport-retry), `.github/workflows/release.yml` (tag ↔ `version.txt` gate, payload completeness),
  `MultiSeat.Tests.csproj:28-34` (tests assert against the **shipped** config).
- **Destination (Ox):** `.github/workflows/build-release.yml` — add a `test` job before `build-installer`
  (`dotnet test`, `node --test tests/i18n.test.cjs`, `tests/i18n-backend.test.cjs`,
  `installer-generator.test.cjs`) and a `verify-package` step after publish; add a tag↔`<Version>` check.
- **Rationale:** Ox's CI builds and ships an installer while **never running 287 existing tests**. This is
  the cheapest possible regression gate.
- **Risks:** CI runtime and flakiness; `verify-package` requires the native payload, so it must run after
  `build-installer.bat`. PS lint may surface existing 5.1 issues — run it report-only first.
- **Verification:** deliberately break one test on a scratch branch and confirm the workflow fails.
- **Effort:** S (test job) / M (full gate set).

#### MS-030 — Verify Information logs actually reach the Windows Event Log
- **Source (Ms):** `src/MultiSeat.Service/appsettings.json` (`EventLog.LogLevel` provider-specific rule)
  + `Diagnostics/LogFilterInspector.cs` (`--log-filters` inspects the **built host**), commit `1857e0b`.
- **Destination (Ox):** a `--log-filters`-style helper mode in `Program.cs` that prints effective logging
  rules, plus a decision on whether Ox relies on the Event Log at all (`Logger.cs` writes files).
- **Rationale:** Ms measured that `AddWindowsService()` silently dropped everything below Warning. Ox uses
  `Microsoft.Extensions.Hosting.WindowsServices` (`OpenStreamMS.csproj:17`); whether Ox's Event Log path is
  equally lossy is `UNRESOLVED` — cheap to verify, high diagnostic value.
- **Risks:** none; read-only diagnostic.
- **Verification:** run the helper on a VM and compare with the rendered `EventLog` provider rules.
- **Effort:** S.

### 3.2 ADAPT

| ID | Idea | Where it lands in Ox | Notes / risk |
|---|---|---|---|
| MS-014 | **Harden the temp file at creation, and verify on read** | `Core/Helpers/SecureFile.cs` + `StreamSessionService.SaveSessions`, seat persistence | Ox already hardens the `.tmp` file **before** `File.Move` (`StreamSessionService.cs:1075-1078`) and at service start (`Program.cs:127-131`), so the Ms bug (`65d5bca`) is **already avoided**. Remaining gap: `File.WriteAllText` creates the file with inherited rights first, a hardening failure is only a warning, and nothing checks on read. Risk: over-restricting files the tray writes. Verify with `icacls` on a VM. |
| MS-016 | DPAPI store with explicit scope tag + per-entry isolation | Replace plaintext `Password`/`SunshineAuthPass` in `sessions.json` | Ox already uses LSA (`IsolatedUserSecret`) for isolated users; a second store must not create a third source of truth. Decision needed (D-06). |
| MS-017 | Well-known SIDs, never English group names | `IsolatedUserManager`, `LsaPolicy`, `SeatDeviceAccess` | Localised Windows silently mis-adds groups. Low risk. |
| MS-018 | Normalise managed-account privileges on every service start | `IsolatedUserManager.EnsureUser` | Fixes hosts provisioned by older versions. |
| MS-019 | Profile pre-creation + privacy prompt suppression + SID-guarded removal | `StreamProfileSetup`, `DataPurge` | Prevents first-logon OOBE blocking a seat start; SID guard prevents deleting the wrong profile. |
| MS-021 | **Probe that distinguishes "denied" from "not found"** for input cloaking | `Services/Gamepad/HidHide.cs` | Ox's `tests/README.md` already treats driver calls as GET-only; adopt the verdict, not Ms's `!session` syntax. |
| MS-043 | Console-owner authorisation as a **pure predicate** | `Program.cs` `IsTrayRequest`/`IsConsoleLocal`, `LocalCaller` | Makes the bypass testable; currently untested. |
| MS-044 | Verify pipe/port owner identity before writing to a control channel | `Core/Api/SunshineProxy.cs`, `SeatIpc` | Complements the existing PID check. |
| MS-009 / MS-010 | Reconcile budget + power-aware lifetime | `Services/OpenStream/OpenstreamService.cs` | Bounds automatic recovery so a repeated failure cannot become a restart storm. (The "5 s relaunch loop" once attributed to D-05 was refuted; this is still worth having.) |
| MS-002 | State machine with test-only enforcement | `SeatManager` / session state | Enforce in tests, log in production. |
| MS-031 / MS-032 | Highest-precedence local config layer; runtime-mutable settings | `Core/Helpers/ServiceConfig.cs` | Ox writes config next to the exe; a gitignored `service.config.local.json` layer would keep upgrades from clobbering user edits. |
| MS-033 | Measurement-first helper modes | `Program.cs` (Ox already has `--diagnostics`, `--identify`) | Add `--log-filters`, `--config`, applied-DPI read-back. |
| MS-028 / MS-029 | Exemption coverage rule + loopback default | `Program.cs` auth middleware, `PanelNetworkAccess` | Every unauthenticated path must be PID/session-checked or carry a capability token. |
| MS-036 | Behaviour-based prerequisite detection (hardware id, version sections) | `NefariusDriverManager`, `VirtualDisplay` | Detection by friendly name broke Ms three times. |
| MS-041 | Tests assert against shipped artifacts | Ox tests already read repo files directly | Keep doing it; add for `service.config.json` defaults. |
| MS-039 | npm-audit style triage that separates transport failure from finding | Future CI | Only when Ox adds an npm dependency. |

### 3.3 INVESTIGATE

| ID | Question that must be answered first | Owner |
|---|---|---|
| MS-004 | Does Ox persist the new session id after an RDP reconnect? (`RdpSessionCreator` returns ids) | Implementer + reviewer |
| MS-023 | Does Ox ship any input-isolation toggle whose mechanism is unverified? (HidHide jail is `UNVERIFIED` on hardware) | Human + VM test |
| S7 (MS-`c97b033`) | Can Sunshine credentials be passed without a command line, and can `wfreerdp` read `/p` from a pipe/file? | Human decision (D-09) |
| Auto-update | Should Ox keep install-as-SYSTEM, or move to notification + manual install like Ms? | Human decision (D-10) |
| Extensions | Is SYSTEM execution from third-party GitHub acceptable; what review gate? | Human decision (D-08) |

### 3.4 REJECT (with reasons)

| ID | Item | Reason |
|---|---|---|
| — | RDPWrap / TermWrap (`termsrv.dll` patch) | Vendor patch, breaks on updates, unsupported, security liability. **Ox explicitly does not install it** (`README.md:80`). |
| — | NLA disabled machine-wide; `AuthenticationLevel=0`; `AllowUnsignedFiles=1` | Machine-wide RDP hardening regressions. |
| — | Session creation via `mstsc /v:127.0.0.2` from console | Requires the above; Ox's service-side creation is superior. |
| — | Hidden-mstsc audio mute as the isolation mechanism | Load-bearing side effect, re-asserted forever; not portable. |
| — | `SharedHost` audio mode | Documented to wedge the host (27→1 MMDEVAPI nodes). |
| — | HidHide `!session` inverted rules pinned to a driver build | Undocumented syntax, version-pinned. Adopt the **probe idea** only (MS-021). |
| — | Inline `kernelbase` patching for Steam isolation | Update-fragile, AV false positives; Ox has its own hooks. |
| — | In-memory-only seats | Ox already persists `seats.json`; don't regress. |
| — | Wildcard NuGet versions (`9.*`, `1.*`) | Unreproducible builds. Ox pins exact versions. |
| — | Vendored MinHook (BSD-2) | Not needed by Ox; would require adding a notice for no benefit. |
| MS-042 | "Integration tests" that are skipped stubs | Anti-pattern: a skipped test reads as coverage. Ox must not create any. |

---

## 4. MultiSeat regression history — lessons that apply to Ox

These are the bugs Ms actually shipped and fixed; they are the best evidence of what Ox should guard.

| Commit | Bug | The lesson for Ox |
|---|---|---|
| `bd623ad` | Stale process identity after the streaming host restarted; healthy process reported dead **and** teardown killed the wrong PID | **Same class exists in Ox today** (`SunshineManager._sunshinePid`). |
| `c704e3e` | PID reused between verify and kill | Keep one handle across verify→kill; fail closed if identity is unreadable. |
| `b4389ea` | Ownership predicate duplicated; the killing copy lacked a guard | One predicate, shared by report **and** kill paths. |
| `201d683` | Interleaved per-seat operations orphaned the client and the host | Per-seat lifecycle gate. |
| `4544429` | A state-transition table that was only called by its own tests, with four wrong rows | Enforce tables in production logs at minimum; never "decorate". |
| `6ea9aeb` | Duplicate provisioning per *account* (per-seat locks can't protect a per-account resource) | Lock the resource that is shared, not the object you happen to hold. |
| `09510c1` | Reconnect discarded the new session id ⇒ seat aimed at a dead session, stuck in error | Persist the id the recreate call returned. |
| `65d5bca` | Atomic rename lost per-file ACEs ⇒ silent, delayed "access denied" | **Not latent in Ox** — Ox hardens before the move. Only the create-then-harden window remains (MS-014). |
| `98b5cfa` / `1a81388` | Zip-install destroyed host configuration | Installer upgrades must back up and stage. |
| `e2a3abf` | Upgrade stopped the service before checking a loaded DLL | Pre-flight file-held probe. |
| `c6141ce` | Launch "landed in session X" was claimed, never checked | Verify postconditions. |
| `f23117e` | A feature that logged success but was a complete no-op (invented CLI args) | Probe must distinguish denied from absent. |
| `28b58ca` / `d77c4c2` | Device detection by name failed three times | Detect hardware by hardware id. |
| `1857e0b` | `AddWindowsService()` silently dropped Information logs | Verify the Event Log rule. |
| `3edcea0` | Service shutdown blocked by a long-lived dashboard WebSocket | Cancel, don't await, long-lived connections. |

---

## 5. What OpenStreamMS does better (keep; do not "simplify" to match MultiSeat)

1. Session creation is server-side; no `termsrv.dll` patch, no NLA-off requirement, no machine-wide RDP
   warning suppression.
2. Own IddCx display + RDS protocol provider (documented-API approach) instead of display workarounds.
3. Persistent `seats.json` (Ms loses seats on restart).
4. First-class i18n: 22 locales across dashboard, backend, tray **and** installer, with generator
   idempotency enforced by CI (`tests/installer-generator.test.cjs`, `RUN` 3/3).
5. Journal-then-revert for machine mutations with restore on start **and** uninstall.
6. Exact-version NuGet pinning.
7. Native driver tests actually wired into the build (Ms has none for its shim).

---

## 6. Licence verification for reuse

| Source artefact | Licence | Evidence | Reusable in Ox (MIT)? |
|---|---|---|---|
| MultiSeat repository | MIT — `Copyright (c) 2025 MultiSeat Contributors` | `LICENSE` | **Yes**, with attribution notice on substantial ports |
| `src/MultiSeat.SteamIsolation/third_party/minhook` | BSD-2-Clause (Tsuda Kageyu; HDE32/64 also BSD-2) | `third_party/minhook/LICENSE.txt` | Yes **only** with notice; not needed |
| Apollo/Sunshine (separate process) | GPL-3.0 upstream | external | Config-generation code only; never link |
| **OpenStreamMS's own modified Sunshine fork**, already redistributed as `Sunshine/sunshine.exe` (`OpenstreamCo/Sunshine-Web-RTC` @ `6ef9cd38`) | GPL-3.0 — **modified binary, so source + licence text must be offered** | `THIRD_PARTY_NOTICES.md:5-12,20-24` | Not a reuse question — an existing obligation. The notice calls these binaries "unmodified", which is wrong and must be corrected (see `PROJECT_STATE.md` §1, ROADMAP I-11). |
| RDPWrap, HidHide, ViGEmBus, VB-CABLE, VoiceMeeter, SudoVDA, usbip-win2, MttVDD | installed/downloaded by scripts, not vendored | scripts | Do not vendor; Ox already ships ViGEmBus/HidHide installers with their own licences |
| Byte-for-byte **copy** of Ms source files | MIT | — | Allowed with notice, but **not recommended**: their types/architecture do not fit Ox. Port the logic and re-implement. |

Required notice format for adapted code (also in `AGENTS.md` §8):

```
Portions of <destination path> are adapted from MultiSeat
(https://github.com/vibesoftwarecoder/MultiSeat, commit <sha>),
Copyright (c) 2025 MultiSeat Contributors, MIT License.
```

---

## 7. Unresolved questions from this audit

1. How much of MultiSeat's `BootSessionId`/`CreateProcessAsUser` path could be reused if Ox ever needs
   *non-RDP* interactive sessions? (Out of scope for Phase 0.) `UNRESOLVED`
2. ~~Is Ox's `LaunchInSession` able to return a process handle?~~ **Resolved by review:** it already receives
   `PROCESS_INFORMATION` and deliberately closes `hProcess` (`ProcessInSession.cs:214,228-229`). Returning a
   handle is a small additive change, so MS-005 can be ported at full strength. Not a blocker.
3. Does Ox's seat agent/host pair have any equivalent of Ms's "keepalive desktop" requirement, or does the
   DDA-based capture make it unnecessary? `UNRESOLVED` (needs hardware).
4. Which MultiSeat candidates beyond §3.3 are blocked only on the VM availability (ROADMAP R-1)?
