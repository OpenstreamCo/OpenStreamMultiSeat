# AGENTS.md — OpenStreamMS operating instructions for coding agents

This file is the **single source of truth** for any coding agent (Claude Code, DeepSeek, Codex, Copilot,
Cursor, or a human contributor acting with an agent) working on **OpenStreamMS**
(`OpenstreamCo/OpenStreamMultiSeat`). `CLAUDE.md` only points here.

Everything below marked **[V]** was verified in this repository at commit `9fb8c5e6` on
2026-12-11. **[P]** marks a project policy or proposal, not a fact about the code.
Where a claim could not be verified without a Windows runtime, it says so.

---

## 1. What this product is (verified)

OpenStreamMS is a **Windows 10/11 x64** multi-seat game-streaming system: one Windows service
(ASP.NET Core + WinForms, `net10.0-windows`) creates isolated Windows sessions, runs **one Sunshine
instance per session/seat**, and exposes an authenticated **web dashboard + REST API**.

- Entry point and CLI modes: `Program.cs:23-104` (service `--run`, `--tray`, `--hud`, `--seat-agent`,
  `--seat-host`, `--install`, `--uninstall`, `--purge-data`, `--diagnostics`, …). **[V]**
- Session lifecycle: `Core/Api/StreamSessionService*.cs` (≈2,240 lines in the main file). **[V]**
- Seats: `Services/Seats/*` (`SeatManager`, `SeatAgent`, `SeatHost`, `SeatIpc`, `SeatHid`). **[V]**
- Sunshine control: `Services/Sunshine/*` (`SunshineManager`, `SunshineConfigurator`, `SunshineProxy`). **[V]**
- Native drivers: `Native/RemoteIdd` (IddCx remote display + RDS protocol provider), `Native/OsmsPad`
  (virtual HID pad), `Native/SteamHook`, `Native/NetHook`. **[V]**
- Dashboard: `Core/wwwroot/*` (vanilla JS, 22 locales), installer: `Core/Installer/` (Inno Setup 6). **[V]**
- Licence: **MIT** (`LICENSE`, `Copyright (c) 2026 The OpenStreamMS Authors`). Bundled binaries are
  **not** MIT — see §8. **[V]**

Architecture detail, component map and the full evidence index live in
[`docs/agent/PROJECT_STATE.md`](docs/agent/PROJECT_STATE.md). Read it before changing anything structural.

---

## 2. Non-negotiable safety rules

These exist because this product **runs as LocalSystem, installs kernel/UMDF drivers, rewrites
`RDP-Tcp` and changes machine policy**. A mistake here can break Remote Desktop on a user's PC.

1. **Never test drivers, services, RDP, seats or the installer on a machine you do not own.**
   Hook/ACL/driver/policy work must be done in a disposable Windows VM. `tests/README.md:63-64` states
   this as project policy. **[P, from repo doc]**
2. **Never weaken a security control to make a test pass** — auth, pipe ACLs, `SecureFile`, driver IOCTL
   validation, journal-then-revert restores, certificate checks. **[P]**
3. **Never remove or bypass the journals** (`%ProgramData%\OpenStreamMS`) that restore
   `fSingleSessionPerUser`, `SeSheShutdownPrivilege`, console-lock policy and device SDDLs on
   start/uninstall (`Program.cs:663-673`). Losing them leaves a machine permanently altered. **[V]**
4. **Never claim a test, build or runtime check passed unless you ran it and saw the result.** **[P]**
5. **Static inspection is not proof of Windows behaviour.** Mark runtime claims `UNVERIFIED`. **[P]**
6. **Git safety:** no force-push, no history rewrite, no commits to `master`, no branch deletion,
   no changes to `main`/`master` protection, never commit secrets or logs. See §11. **[P]**

---

## 3. Build & test — the exact commands

Toolchain: **.NET SDK 10.x** (project targets `net10.0-windows`, `OpenStreamMS.csproj:5`), **Node.js**
(tests only, no `package.json`), **Inno Setup 6** for the installer, **WDK via NuGet** for native
builds, **Visual Studio Build Tools (C++)** for native `.cmd` scripts. **[V]**

| Purpose | Command | Notes |
|---|---|---|
| Build | `dotnet build -c Release` | Verified 2026-12-11: **0 errors, 17 warnings**. **[V]** |
| Unit tests (C#) | `dotnet test tests/OpenStreamMS.Tests/OpenStreamMS.Tests.csproj -c Release` | 287 test cases. **[V]** |
| Frontend/i18n | `node --test tests/i18n.test.cjs` | 18 tests. **[V]** |
| Backend i18n | `node --test tests/i18n-backend.test.cjs` | 20 tests. **[V]** |
| Installer generator | `node --test tests/installer-generator.test.cjs` | 3 tests; also run by CI. **[V]** |
| Package check | `node tests/verify-package.cjs <publish-dir>` | Needs native payload; **fails** on a bare `dotnet publish`. **[V]** |
| Public-path HTTP | `tests/prepare-validation-host.ps1` → `node tests/verify-http.cjs <url>` | Out-of-repo host. **[V]** |
| Browser i18n | `node tests/i18n-browser.cjs` | Requires Playwright + Microsoft Edge; **not installed in this repo**. **[V]** |
| Full installer | `call Core\Installer\build-installer.bat` | Builds native drivers with a one-use test cert. **[V]** |

**Docker/CI/agents without a .NET 10 SDK:** `dotnet build` fails with `NETSDK1045`. Install SDK 10 with
`dotnet-install.ps1 -Channel 10.0 -InstallDir <local dir>`; do not change the target framework. **[V]**

**Known environment trap (verified):** `dotnet test` (VSTest) aborts on hardened/sandboxed Windows
with `Win32Exception (5) … Process.set_EnableRaisingEvents` because the test host cannot open its parent
process. This is **not a product failure**. In such an environment run the suite in-process
(`xunit.runner.utility` `AssemblyRunner`, see `docs/agent/QUALITY_GATES.md`); the same commit gives
**287/287 passing**. **[V]**

---

## 4. Repository layout — where things belong

```
Program.cs                 CLI dispatch + host composition + auth middleware (+ IsPublicPath, tray/HUD bypass)
Core/Api/                  HTTP endpoints, StreamSessionService (lifecycle), auth, SunshineProxy
Core/Helpers/              WTS/RDP/users/LSA/ACL/policy journals, ServiceConfig, SecureFile
Core/Installer/            Inno Setup setup.iss, build-installer.bat, locales, messages
Core/wwwroot/              dashboard JS/CSS/locales
Services/Seats|Sunshine|   seat runtime, streaming host control, gamepad, driver mgmt, hud, tray, logger
Services/Gamepad|…         (see PROJECT_STATE.md §3)
Native/RemoteIdd|OsmsPad|  C++ drivers, each with build.cmd that also compiles and runs its tests
Native/SteamHook|NetHook
tests/OpenStreamMS.Tests/  xUnit (C#) — pure logic + in-memory HTTP
tests/*.cjs, *.ps1         Node PowerShell-driven suites
docs/                      existing product docs + docs/agent/ (agent operating docs)
```

- **Match the existing architecture; do not introduce a new framework** (no MVC, no React, no new ORM,
  no second logger) unless an ADR in `docs/agent/DECISIONS.md` approves it. **[P]**
- New code goes in the folder that matches its existing responsibility. If you are unsure whether
  something is `Core/Helpers` or `Services/*`, look for the closest existing sibling first. **[P]**

---

## 5. Hard invariants — do not regress these

Each item is enforced by the code or a test named in the evidence column. Breaking one is a P1 defect.
Full rationale: `docs/agent/PROJECT_STATE.md` §7.

| # | Invariant | Evidence |
|---|---|---|
| 1 | Loopback RDP identity is **`127.0.0.2`**, not `127.0.0.1` | `Core/Helpers/RdpSessionCreator.cs:104-133` **[V]** |
| 2 | RemoteIdd provider CLSID `{8B0F3C51-2D7A-4F6E-A1C9-5E4D2B7F0A36}` and "only `127.0.0.2` connections" rule | `RdpSessionCreator.cs:111-133` **[V]** |
| 3 | RemoteIdd self-heal: if RDP-Tcp is down after install, remove provider + restart TermService | `Services/Session/RdpWrapperManager.cs:186-273` **[V]** |
| 4 | Journal-then-revert for global machine state (single-session, shutdown right, console lock, device SDDL) | `SingleSessionPerUser.cs`, `ShutdownRight.cs`, `Services/Seats/ConsoleLockGuard.cs`, `SeatDeviceAccess.cs` **[V]** |
| 5 | Sunshine pairings (`root.named_devices`) survive `--creds` provisioning | `SunshineManager.cs:511-665` **[V]** |
| 6 | Sunshine config merge: managed keys forced, user keys preserved | `SunshineConfigurator.cs:504-592` **[V]** |
| 7 | Start guards: port availability + one Windows user per session | `StreamSessionService.cs:481-507,1641-1678` **[V]** |
| 8 | Local-only API bypass needs loopback **and** TCP-owner PID in the expected session | `Program.cs:484-551`, `Core/Helpers/LocalCaller.cs:40-90` **[V]** |
| 9 | Auth hardening: PBKDF2-210k + legacy migration, lockout, constant-time compare, cross-site POST block | `Core/Api/AuthService.cs`, `Program.cs:204-225` **[V]** |
| 10 | Session Windows password stays `internal` (never serialised to API) | `Core/Api/StreamSession.cs:87` **[V]** |
| 11 | Seat pipe: session-0 server + exact client PID validation | `Services/Seats/SeatIpc.cs:121-179` **[V]** |
| 12 | Atomic JSON writes (tmp + move) and corrupt-file quarantine | `ServiceConfig.cs:132-144`, `StreamSessionService.cs:1069-1198`, `Seat.cs:157-163` **[V]** |
| 13 | Dashboard output escaping (`esc()`), i18n HTML restricted to dictionaries | `Core/wwwroot/app.js:929-933`, `i18n.js:134` **[V]** |
| 14 | Diagnostics redaction of credentials | `Core/Helpers/DiagnosticsBundle.cs:430-432,565-595` **[V]** |
| 15 | Driver IOCTL validation: unknown codes rejected, `SessionId != 0`, size/mode range checked | `Native/RemoteIdd/Driver.cpp:688-739` **[V]** |

---

## 6. Known open defects (verified 2026-12-11) — fix with care, never "clean up" blindly

- **`SecureFile.RestrictToAdmins` is a no-op outside SYSTEM** (`Core/Helpers/SecureFile.cs:16-20`), and it
  silently swallows failures (`:44-47`) — a lockdown that fails is only a warning in the log. The *order*
  is correct: the `.tmp` file is hardened **before** `File.Move` (`StreamSessionService.cs:1075-1078`,
  `ServiceConfig.cs:139-142`). Two residual gaps remain: `File.WriteAllText` creates the temp file with
  inherited rights before hardening runs, and nothing re-verifies the ACL on read (only at service start,
  `Program.cs:127-131`). **[V]**
- **`sessions.json` persists Windows + Sunshine passwords in plaintext** (`StreamSessionService.cs:1044-1069`). **[V]**
- **Sunshine process identity is PID-only** (`Services/Sunshine/SunshineManager.cs:45,93-107,500-508`),
  the kill path swallows every failure (`KillProcessTree` `:405-414`, `Stop()` `:427-438`), and the manager
  object is discarded on restart (`StreamSessionService.cs:785`). A PID that is stale, reused or zeroed can
  therefore mis-kill or orphan a Sunshine instead of reporting it. **Do not "fix" this with a start-time
  check alone** — read `docs/agent/DECISIONS.md` D-05 first. The previously stated "relaunch every 5 s"
  and "duplicate Sunshine" chains were **refuted** by review; they are not the defect. **[V for the code
  facts; the failure scenario is `UNRESOLVED` pending the VM test in ROADMAP R-2]**
- **Panel auth middleware is path-based**; its exemptions (`IsPublicPath`, tray, HUD, composite-Steam)
  are the only unauthenticated surface (`Program.cs:231-289`). Every exemption is PID-session checked
  **except `/ext/`**, which relies on an unguessable token (`Program.cs:470`). **[V]**
- **Panel defaults to LAN over plain HTTP** (`Core/Helpers/PanelNetworkAccess.cs:23,43-44`); the cookie's
  `Secure` flag is only set on HTTPS (`AuthService.cs:197`). **[V]**
- **CI does not run `dotnet test`, `i18n*.test.cjs`, `verify-package.cjs` or the browser suite**
  (`.github/workflows/build-release.yml:33-79`). **[V]**
- **Documentation drift:** `ROADMAP.md`, `PROJECT_SCOPE.md`, `docs/SEAT-AGENT-TODO.md`,
  `Native/RemoteIdd/GUIA.md|TASKS.md|README.md` and `README.md` contradict the code (14 concrete
  conflicts listed in `PROJECT_STATE.md` §9). **The code is canonical; do not trust prose docs about
  status.** **[V]**

---

## 7. Change discipline

**Small, reversible, evidence-carrying changes.** One logical change per PR.

1. **Read before you write:** open the file you will edit, plus its callers (`grep` the symbol), plus any
   invariant in §5 tied to it. **[P]**
2. **Update all coupled surfaces together.** A new session/seat property must be updated in: the model,
   the DTO, the API endpoint, `sessions.json`/`seats.json` with a backward-compatible default, the
   dashboard JS, the locales (`Core/wwwroot/locales/*.json` **and** `Services/Localization/Locales/*.json`),
   and a test. `PROJECT_SCOPE.md` states this as a quality criterion. **[V, from repo doc]**
3. **Backward compatibility:** persisted JSON must load old files. Add defaults; never rename a persisted
   property without a read-migration. **[V, from repo doc + code pattern]**
4. **Never overwrite user-editable Sunshine config** except the managed keys listed in
   `SunshineConfigurator.cs:504-592`. **[V]**
5. **Localisation is not optional:** user-visible strings in the backend go through `BackendText`,
   in the dashboard through `I18n`, in the installer through `Core/Installer/messages/*.json`. Adding a
   key requires all 22 locales; `node --test tests/i18n.test.cjs` enforces parity. **[V]**
6. **Comment language:** existing code comments are **Spanish**; new comments may be English or Spanish.
   Keep public API/XML docs consistent with the file you extend. **[V for existing, P for new]**
7. **Do not reformat untouched code.** Line-ending: `.gitattributes` normalises text; keep LF. **[V]**

---

## 8. Licensing — what you may copy

| Source | Licence | May copy into OpenStreamMS? |
|---|---|---|
| OpenStreamMS (this repo) | MIT | Yes |
| MultiSeat (`vibesoftwarecoder/MultiSeat`) | MIT, `Copyright (c) 2025 MultiSeat Contributors` | **Yes, but port manually and carry the notice** (see below) |
| Sunshine / `Sunshine-Web-RTC` binaries | GPL-3.0 | **No code copying.** Separate process only; config generation is fine. **[V]** |
| **The modified Sunshine build this repo redistributes** (`OpenstreamCo/Sunshine-Web-RTC` @ `6ef9cd38`, `THIRD_PARTY_NOTICES.md:5-12`) | GPL-3.0 — **this is a modified GPL binary, not an unmodified upstream one** | Keep the corresponding-source offer (`THIRD_PARTY_NOTICES.md:20-24`) and ship the GPL text. Do **not** describe these binaries as "unmodified": `THIRD_PARTY_NOTICES.md:5` currently does and is wrong. **[V]** |
| FreeRDP `wfreerdp.exe`, OpenSSL | Apache-2.0 | Redistribution only, with notices. No code. **[V]** |
| libvirtualgamepad-derived parts in `Native/OsmsPad` | MIT (Chase Payne) | Already attributed in `THIRD_PARTY_NOTICES.md`. **[V]** |
| MultiSeat `third_party/minhook` (BSD-2-Clause) | BSD-2-Clause (permissive) | Allowed **only** if the BSD notice is added to `THIRD_PARTY_NOTICES.md`; not needed today. **[V in reference repo]** |
| MultiSeat dashboard npm stack | third-party licences | Do not vendor. **[P]** |

**Rule for any code derived from MultiSeat:** copy **concepts and algorithms**, re-implement against
OpenStreamMS types, and when the port is substantial, add to `THIRD_PARTY_NOTICES.md`:

> Portions of `path/to/file` are adapted from MultiSeat (`vibesoftwarecoder/MultiSeat`, commit `<sha>`),
> Copyright (c) 2025 MultiSeat Contributors, MIT License.

Never copy MultiSeat files wholesale without that notice. Full analysis:
[`docs/agent/REFERENCE_AUDIT.md`](docs/agent/REFERENCE_AUDIT.md).

---

## 9. Security expectations for new code

- **Privilege:** the service is **LocalSystem**. `Program.cs:582` proves it **by implication** — `sc create`
  passes no `obj=` account, so Windows defaults to LocalSystem; there is no explicit account in the code.
  Anything that runs there is a privilege boundary. Do not add a new "run this script/executable as SYSTEM"
  path without an ADR. **[V]**
- **Input at a trust boundary** (HTTP, named pipe, IOCTL, JSON from disk, extension manifest) must be
  validated: path canonicalisation, size caps, enum/range checks, and identity checks (PID + session). **[P]**
- **Secrets:** never put a secret on a command line (existing code does; do not add more), never log a
  password or cookie, never widen `sessions.json`/`SecureFile` permissions. Prefer existing LSA/DPAPI
  helpers. **[P, with V examples in §6]**
- **Dashboard admin == machine root** on this product. Treat every dashboard input as hostile. **[P]**
- **New listener/port?** Add firewall rules with the narrowest profile and range possible, and document
  the exposure in `docs/agent/PROJECT_STATE.md` §6. **[P]**

---

## 10. Documentation rules

- **Verified | Assumption | Proposal | Unresolved.** Every claim in `docs/agent/*` carries one of these
  labels. Never present an assumption as fact. **[P]**
- **Cite evidence:** `path:line` for code claims, commit SHA for history claims, and say when something
  was *run* versus *read*. **[P]**
- **Keep `docs/agent/PROJECT_STATE.md` current** when you change architecture, an invariant, a machine
  mutation, or a security boundary. **[P]**
- **Record decisions** in `docs/agent/DECISIONS.md` (ADR-lite: ID, status, context, decision,
  consequences). Do not silently reverse an accepted ADR. **[P]**
- **Append to `docs/agent/WORKLOG.md`** at the end of every substantial session; update
  `docs/agent/HANDOFF.md` if you stop mid-task. **[P]**

---

## 11. Git workflow and safety

```powershell
git fetch --all --prune
git switch -c <type>/<short-slug> origin/master    # feat/, fix/, docs/, chore/, i18n/
# … work …
dotnet build -c Release                            # must be 0 errors
dotnet test tests/OpenStreamMS.Tests/OpenStreamMS.Tests.csproj -c Release
node --test tests/i18n.test.cjs
git add <only your files>
git commit -m "<type>(<scope>): <what changed and why>"
```

- **Branch from `origin/master`**, never work on `master`. Default branch is `master`; do not change it. **[V]**
- **One logical change per commit/PR**; the PR body must list *what was run* and *what was not verified*. **[P]**
- **Never** force-push, rewrite history, delete branches you do not own, or merge your own PR to
  `master` without human approval. **[P]**
- **Never commit** build output (`bin/`, `obj/`), logs (`openstream*.log`), driver test certificates or
  `.pfx`. Those are git-ignored. **[V for ignore list]**
- **`sessions.json`, `seats.json` and `service.config.json` are NOT git-ignored** (verified with
  `git check-ignore`). They are created next to the executable at runtime and `sessions.json` holds
  **plaintext Windows and Sunshine passwords**. Never `git add .` / `git add -A` at the repository root —
  stage explicit paths only — and never copy a runtime data directory into the repo. **[V]**
- **Do not touch unrelated uncommitted changes.** If the tree is dirty when you arrive, stop and report. **[P]**
- **Worktree hygiene (observed in this repo):** linked worktrees under `C:\Temp\...` are frequently left
  behind and show as `prunable`. Cleaning them is a human action, not an agent action. **[V]**

---

## 12. When to stop and ask a human

Stop and escalate (do not guess) when a change would:

1. modify any `Native/*` driver, its INF, signing, or the RDS protocol provider;
2. change installer behaviour (drivers installed, certificates, `NeedRestart`, uninstall order);
3. change authentication, cookies, firewall rules or default bind addresses;
4. alter a machine-wide policy (`fSingleSessionPerUser`, shutdown rights, LSA, RDP-Tcp, certificates);
5. add a new SYSTEM-executed script/executable path (extensions, updates);
6. change the secrets-at-rest format (`sessions.json`, LSA secrets, DPAPI);
7. re-license, vendor a third-party component, or copy GPL code.

Also stop when: the repo state contradicts `docs/agent/PROJECT_STATE.md`; a test fails that you did not
cause; or you cannot verify a claim and the change depends on it being true.

---

## 13. Role guide (multi-agent development)

| Role | Responsibility | Must read |
|---|---|---|
| **Coordinator** | Assign work, prevent duplicate analysis, resolve conflicts with evidence, own `ROADMAP.md` | all of `docs/agent/` |
| **Implementer** | Change code + tests + localisation for one issue; run the gates | §3, §5, §7 |
| **Reference analyst** | Compare MultiSeat behaviour to OpenStreamMS; record candidate IDs | `REFERENCE_AUDIT.md` |
| **Reviewer** (independent) | Challenge claims, check invariance/security/licence, verify diff scope | §5, §6, §11, `QUALITY_GATES.md` |
| **Release owner** | Version, CI, installer, release notes; **human only** | `QUALITY_GATES.md` |

An implementer must not approve their own change; a reviewer must not rewrite the change; only a human
merges. **[P]**

---

## 14. Pointers

| File | Contents |
|---|---|
| [`docs/agent/PROJECT_STATE.md`](docs/agent/PROJECT_STATE.md) | Verified architecture, components, machine mutations, security, tests, doc drift, do-not-regress list |
| [`docs/agent/REFERENCE_AUDIT.md`](docs/agent/REFERENCE_AUDIT.md) | MultiSeat architecture and the feature-by-feature comparison table |
| [`docs/agent/DECISIONS.md`](docs/agent/DECISIONS.md) | ADRs (ADOPT/ADAPT/REJECT/INVESTIGATE) with rationale and evidence |
| [`docs/agent/ROADMAP.md`](docs/agent/ROADMAP.md) | Prioritised roadmap + GitHub Issues proposals |
| [`docs/agent/WORKFLOW.md`](docs/agent/WORKFLOW.md) | Task lifecycle, branch/PR rules, multi-agent coordination |
| [`docs/agent/QUALITY_GATES.md`](docs/agent/QUALITY_GATES.md) | Exact gates, commands, evidence rules |
| [`docs/agent/HANDOFF.md`](docs/agent/HANDOFF.md) | Start-here state for a new agent |
| [`docs/agent/WORKLOG.md`](docs/agent/WORKLOG.md) | Chronological record of agent work |
