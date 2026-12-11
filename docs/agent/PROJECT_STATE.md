# PROJECT_STATE — OpenStreamMS verified state

> **Audit baseline:** commit `9fb8c5e65f0d7fa90e97af42a7867efbf19a9391` (`origin/master` and
> `upstream/master` were identical at audit time), 2026-12-11. 491 tracked files, 127 `.cs`
> (≈30,520 lines), `net10.0-windows`.
> **Labels:** `VERIFIED` = read in source at that commit · `RUN` = actually executed during this audit ·
> `DOC-ONLY` = stated in repo documentation, not confirmed in code · `INFERRED` = reasoned consequence ·
> `UNRESOLVED` = needs a Windows runtime/VM to settle.
> **Static inspection is never proof of Windows runtime behaviour.** No driver, service, installer,
> RDP session or seat was executed during this audit (see §10 for exactly what *was* run).

---

## 1. Identity, licensing and version

- **Product:** a Windows service that creates isolated Windows sessions (each with its own Sunshine
  streaming host) plus local "seats", administered through an authenticated web dashboard and REST API.
  `VERIFIED` `PROJECT_SCOPE.md:7`, `Program.cs:23-104`.
- **Own licence:** MIT, `Copyright (c) 2026 The OpenStreamMS Authors`. `VERIFIED` `LICENSE:1-3`.
- **Redistributed binaries (not MIT):** `VERIFIED` `THIRD_PARTY_NOTICES.md:10-24`
  | Component | Licence | Ships as |
  |---|---|---|
  | Sunshine (custom `OpenstreamCo/Sunshine-Web-RTC` build, commit `6ef9cd38…`) | GPL-3.0 | `Sunshine/sunshine.exe` + source offer |
  | FreeRDP / SlimFreeRDP `v3.33.0-slim.1` (`wfreerdp.exe`, one local patch) | Apache-2.0 | `FreeRDP/` |
  | OpenSSL 3.6.5 (static into `wfreerdp.exe`), zlib | Apache-2.0 / zlib | bundled |
  | `libvirtualgamepad`-derived Xbox HID descriptor + hardware IDs in `Native/OsmsPad` | MIT (Chase Payne) | source, attributed |
  | `Nefarius.ViGEm.Client` 1.21.256, MinHook (where used) | MIT / BSD-2 | NuGet / vendored |
  | Inno Setup language files | Inno licence | `Core/Installer/Languages` |
- **Licence finding, not just wording:** the preface says the repo redistributes "**unmodified**"
  third-party binaries, yet Sunshine is **OpenStreamMS's own modified GPL-3.0 fork**
  (`OpenstreamCo/Sunshine-Web-RTC` @ `6ef9cd38`) and FreeRDP is patched. `VERIFIED`
  `THIRD_PARTY_NOTICES.md:5-6` vs `:12-13`. Obligations for a redistributed modified GPL binary are to
  ship the licence text, provide the corresponding source, and **stop calling it unmodified**. A
  corresponding-source offer exists (`THIRD_PARTY_NOTICES.md:20-24`), so this is a compliance-wording gap
  rather than a missing offer — but it is a licence duty, not a typo (ROADMAP I-11).
- **Version:** `<Version>2.0.0</Version>` is the checked-in default (`OpenStreamMS.csproj:6`); CI passes
  `-p:Version` from the tag (`Core/Installer/build-installer.bat:14-20`). A local build therefore reports
  `2.0.0+9fb8c5e6` while the newest release is **`v2.3.2`**. `RUN` (assembly `FileVersion` = `2.0.0.0`).

---

## 2. Toolchain and build (`RUN` on 2026-12-11)

| Item | Result |
|---|---|
| `dotnet build -c Release` (SDK 10.0.405) | **0 errors, 17 warnings** in 1 m 41 s |
| Warning mix | `MSB3277` WindowsBase conflicts (WebView2), `CS8604`×4 `IsolatedUserManager.cs:299,356,513,514`, `AD0001`×4 ASP.NET route-analyzer `NullReferenceException`, `CS8625`, `xUnit2008` |
| `dotnet publish -c Release -r win-x64 --self-contained true` | **succeeded** |
| `dotnet test` via VSTest | **aborts in this audit sandbox** — `Win32Exception (5)` from `Process.set_EnableRaisingEvents`; environmental (test host cannot open its parent's handle), not a product defect |
| C# tests via in-process xUnit runner | **287 cases discovered, 287 passed, 0 failed, 0 skipped** |
| `node --test tests/i18n.test.cjs` | **18/18 pass** |
| `node --test tests/i18n-backend.test.cjs` | **20/20 pass** |
| `node --test tests/installer-generator.test.cjs` | **3/3 pass** |
| `node tests/verify-http.cjs` against generated validation host | **22/22 locale checks pass, exit 0** |
| `node tests/verify-package.cjs` | **fails (expected)** — native payload (`steam/`, `remoteidd-pkg/`, `drivers/`) is produced only by `build-installer.bat` |
| Native `build.cmd` tests, Inno Setup, installer, drivers, service install, seats, RDP | **NOT RUN** (no VC++ toolchain / no disposable VM) |

`PROJECT_SCOPE.md:99` claims "compile without warnings"; reality is **17 warnings**. `VERIFIED`.

- **Native build chain is part of every release:** `build-installer.bat` compiles SteamHook, downloads
  ViGEmBus/HidHide, builds + signs RemoteIdd and OsmsPad with a **one-use test certificate**, then runs
  Inno Setup. `VERIFIED` `Core/Installer/build-installer.bat:33-106`.
- **Native tests are real and wired:** `RemoteIdd/build.cmd` compiles and runs `SharedFrameTest`
  (and, unless `RIDD_NOPERF=1`, `PerfTest`) and `ProviderTest` with `|| exit /b 1`; `OsmsPad/build.cmd`
  runs `XboxSeriesTest`. `VERIFIED` `Native/RemoteIdd/build.cmd:34-48`, `Native/OsmsPad/build.cmd:32-39`.

---

## 3. Runtime topology and component map

### 3.1 Process model — one executable, many roles `VERIFIED` `Program.cs:23-104`

| Mode | Identity | Purpose |
|---|---|---|
| `--run` | Windows service **LocalSystem** | Kestrel + REST API + dashboard + all background services |
| `--install` / `--uninstall` / `--remove-deps` / `--purge-data` | elevated console | `sc create/delete`, firewall, driver install, registry, data purge |
| `--tray` | interactive user (console) | WinForms tray + WebView2 window; console-only API bypass |
| `--hud` | inside a streaming session | WebView2 HUD (`Ctrl+Alt+H`) |
| `--seat-agent` | SYSTEM **inside** the seat's session | Desktop Duplication capture → D3D11 shared textures, WASAPI loopback, `SendInput` injection |
| `--seat-host` | console presenter | Presents shared textures on the seat monitor, plays audio, routes raw input |
| `--display`, `--identify`, `--audio-relay`, `--input-relay`, `--diagnostics` | helper | display enumeration/identification, relays, diagnostic zip |

### 3.2 Layer map

```
Program.cs  ── composition root, CLI, auth/CSRF/security-header middleware, IsPublicPath, tray/HUD bypass
   │
   ├── Core/Api/*            endpoints (Seat, Session, Composite, Driver, Extension, Hud, Power, Settings,
   │                         Diagnostics, RdpWrapper, Update, Auth) + StreamSessionService* (lifecycle)
   ├── Core/Helpers/*        WTS, RDP loopback, isolated users/LSA, ACL, policy journals, ServiceConfig,
   │                         SecureFile, DeviceTopology, DiagnosticsBundle, PanelNetworkAccess, DataPurge
   └── Services/*
        Seats/      SeatManager, Seat, SeatAgent, SeatHost, SeatHud, SeatIpc, SeatHid, SeatInput,
                    SeatAudio, SeatDeviceAccess, SeatUsbCapture, VirtualDisplay, DisplayTopology, HandleBroker,
                    ConsoleShare/ConsoleLockGuard/ConsoleWindows/ConsoleDisplay, GuideButtonGuard,
                    SeatIdentify, SeatLatency, SingleSessionPerUser
        Sunshine/   SunshineManager, SunshineConfigurator, SunshineCrashDetector, SunshineCapabilities
        OpenStream/ OpenstreamService (5 s monitor loop), ActiveStreamsMonitor
        Gamepad/    GamepadSessionIsolation, HidHide, ViGEmPads, OsmsPad(+Client), PadCapture, SteamXboxFilter
        Session/    RdpWrapperManager (RemoteIdd install/self-heal), AudioSessionMuter
        Drivers/    NefariusDriverManager (ViGEmBus/HidHide)
        Extensions/ ExtensionManager, ExtensionManifest, GitHubSource
        Updates/    UpdateChecker, UpdateInstaller, UpdateEndpoints
        Hud/, Mosaic/, Metrics/, Logger/, Localization/, TrayApp/
Native/
   RemoteIdd/   UMDF IddCx "remote" display (frames over SharedFrame) + OsmsRdsProvider.dll (RDS protocol
                provider replacing RDP-Tcp LoadableProtocol_Object) + PerfTest/ProviderTest
   OsmsPad/     UMDF HID upper filter (ROOT\OSMSPAD), Xbox Series descriptor, 16 pads
   SteamHook/, NetHook/   in-process hooks (Steam isolation, per-session networking)
Core/wwwroot/  dashboard (vanilla JS), 22 locales, HUD
Core/Installer/ Inno Setup + generated locales/messages + art
tests/         xUnit (C#), Node .cjs suites, PowerShell probes
```

### 3.3 Session lifecycle (streaming) `VERIFIED` `Core/Api/StreamSessionService.cs:1248-1458`

1. Guards: port availability (`:493-498`, `SunshinePorts.cs:77-114`) and one Windows user per session
   (`FindSameWindowsUser:1674-1678`).
2. Ensure a Windows session: loopback RDP to **`127.0.0.2`** with `wfreerdp.exe`, `mstsc` + `cmdkey`
   fallback (`RdpSessionCreator.cs:104-133,486-521,634-731`).
3. Prepare per-session Sunshine folder; merge `sunshine.conf` (managed keys forced, user keys kept)
   (`SunshineConfigurator.cs:504-592`).
4. Provision Sunshine credentials via `sunshine.exe --creds` while preserving `root.named_devices`
   (`SunshineManager.cs:511-665`).
5. Start `sunshine.exe` **inside the session** (`ProcessInSession.LaunchInSession`,
   `SunshineManager.StartSunshineProcess:268-317`); confirm a hardware encoder in the log or relaunch once
   (`VerifyHardwareEncoderOrRelaunch:322-357`).
6. Add firewall rules for Moonlight (`port-5..port+21` TCP+UDP) and WebRTC ports
   (`StreamSessionService.cs:2088-2119`, `SunshinePorts.cs:44`).

### 3.4 Seat lifecycle `VERIFIED` `Services/Seats/SeatManager.cs:289-387`

start session → optional Sunshine pause → activate seat monitor (`:308-314`) → reconnect RDP at the
monitor's mode + microphone (`:316-334`) → reserve USB devices (`:343`) → launch `--seat-agent` (SYSTEM,
in-session) and `--seat-host` (console) over named pipes with duplicated D3D11 shared handles
(`OpenPresentation:439-503`) → capture keyboard/mouse/gamepads → console-lock guard (`:362`) →
guide-button guard (`:366`) → extension hook (`:374-376`).

### 3.5 Hard-coded couplings (change-impact map) `VERIFIED`

| Coupling | Value | Where |
|---|---|---|
| Loopback host | `127.0.0.2` | `RdpSessionCreator.cs:104-109` |
| RemoteIdd provider CLSID | `{8B0F3C51-2D7A-4F6E-A1C9-5E4D2B7F0A36}` | `RdpSessionCreator.cs:116`, `RdpWrapperManager.cs` |
| Sunshone firewall formula | `streamPort-5 … streamPort+21` | `Core/Api/SunshinePorts.cs:44` |
| Isolated username prefix | `osms-` | `IsolatedUserManager.cs`, `DataPurge.cs:81` |
| Registry root | `HKLM\SOFTWARE\OpenStreamMS` | `ServiceConfig.cs:150` |
| Data dir | `%ProgramData%\OpenStreamMS` | `Program.cs:129-131` |
| State files | `service.config.json`, `sessions.json`, `seats.json` **next to the exe** | `ServiceConfig.cs:94-95`, `StreamSessionService.cs:35`, `Seat.cs:136` |
| Logs | `openstream.log`, `openstream-<guid>.log` next to the exe (temp fallback) | `Logger.cs:27-131,187-214` |

---

## 4. Feature inventory by area

`I` = implemented in code, `R` = verified on real hardware, `U` = implemented but **unverified on hardware**.

| Area | State | Evidence |
|---|---|---|
| Session create/update/delete, ports, conflicts | I | `StreamSessionService.cs:52-135,481-507` |
| Moonlight **and/or** WebRTC per session, hot switch | I | `SetStreamProtocol:509-538` |
| Per-session Sunshine config/state/certs, pairing retention | I | `SunshineConfigurator.cs:504-592`, `SunshineManager.cs:511-665` |
| Isolated Windows users `osms-*`, LSA-kept passwords | I | `IsolatedUserManager.cs:160-240`, `IsolatedUserSecret.cs` |
| Per-session stream profile (`_OpenStreamMS_Stream`, USERPROFILE/APPDATA/XDG) | I | `Core/Helpers/StreamProfileSetup.cs:14-123` |
| Composite sessions / mosaic | I | `CompositeEndpoints.cs:48-66`, `Services/Mosaic/*`, `MosaicLayoutTests` |
| Seat model, validation rules, monitor grid | I | `Seat.cs:15-131`, `SeatManager.Validate:240-262` |
| Seat agent/presenter (DDA + shared textures + WASAPI + SendInput) | **U** | `SeatAgent.cs`, `SeatHost.cs`, `SeatIpc.cs` |
| Console lock guard, shutdown-right removal, device SDDL | **U** (journaled) | `ConsoleLockGuard.cs`, `ShutdownRight.cs`, `SeatDeviceAccess.cs` |
| WinUSB keyboard/mouse/gamepad capture per seat | **U** | `SeatHid.cs`, `SeatUsbCapture.cs` |
| HidHide session jail / ViGEm serials / OsmsPad | **U** | `GamepadSessionIsolation.cs`, `OsmsPad.cs` |
| Virtual display (SudoVDA, optional) and RemoteIdd (own driver) | **U** (driver built + test-signed) | `VirtualDisplay.cs`, `Native/RemoteIdd/*` |
| RemoteIdd availability fallback + self-heal | I | `StreamSessionService.cs:1804-1831`, `RdpWrapperManager.cs:186-273` |
| Audio routing/isolation (`AudioSessionMuter`, `SeatAudio`, composite audio) | **U** | `Services/Session/AudioSessionMuter.cs`, `SeatAudio.cs` |
| Dashboard (22 locales) + Scalar/OpenAPI | I | `Program.cs:362-399`, `Core/wwwroot`, `Core/Localization/locales.json` |
| Auth: PBKDF2-210k, HMAC cookie 30 d, Basic, lockout, CSRF | I | `AuthService.cs:15-220`, `Program.cs:204-225` |
| Extensions (GitHub/zip, commit+SHA pin, SYSTEM hooks) | **U** | `Services/Extensions/*` |
| Update from dashboard (SHA-256 vs GitHub API, silent run as SYSTEM) | **U** | `Services/Updates/*` |
| Diagnostics bundle + `--diagnostics` | I | `DiagnosticsBundle.cs`, `DiagnosticsEndpoints.cs` |
| Driver management (ViGEmBus/HidHide) | I | `DriverEndpoints.cs:26-47`, `NefariusDriverManager.cs` |
| Data purge (`--purge-data`) | **U** | `DataPurge.cs:45-199` |
| Per-session IP / VLAN (NetHook) | design only | `ROADMAP.md:55-115` |

**Not implemented (known gaps, from `ROADMAP.md`):** Ctrl+Alt+Del injection on password seats, keyboard
LEDs over WinUSB, hot-plug into a running seat, hub-level USB assignment, Bluetooth/receiver attribution,
per-session IP. `DOC-ONLY`

---

## 5. Machine mutations (what installing/running changes) — `VERIFIED`

This table is mandatory reading before touching install/uninstall code.

| Mutation | Journal / revert | Evidence |
|---|---|---|
| **RemoteIdd driver**: `pnputil /add-driver … /install`; device `ROOT\…` created by TermService on first seat | `uninstall.ps1` (removes driver + device) | `Native/RemoteIdd/Provider/install.ps1:128-132`; `setup.iss:102-111` |
| **RemoteIdd certificate**: test cert imported into `LocalMachine\Root` **and** `LocalMachine\TrustedPublisher` | `uninstall.ps1` | `install.ps1:87-101` |
| **RemoteIdd COM provider**: `OsmsRdsProvider.dll` copied to `%ProgramFiles%\OpenStreamMS\RemoteIdd` and registered with `regsvr32` (writes `HKLM\SOFTWARE\Classes\CLSID\{8B0F…}`) | uninstall script unregisters | `install.ps1:134-141` |
| **`RDP-Tcp` rewrite**: `LoadableProtocol_Object` ← provider CLSID; `OsmsInnerProtocol_Object` ← original; `OsmsRefreshHz`; `OsmsRemoteIddAllConnections` | `[UninstallRun]` restores from `$done.OriginalProtocol`; service self-heal calls `LeaveRemoteIdd` if RDP-Tcp stops listening | `install.ps1:163-170`; `setup.iss:134-159`; `RdpWrapperManager.cs:223-230` |
| **Provider/driver log ACLs**: `remoteidd-provider.log` grants `S-1-5-20` (NETWORK SERVICE) modify; `remoteidd-driver.log` grants `S-1-5-19` (LOCAL SERVICE) modify; both grant Users read | tracked in `$done`, removed with the folder | `install.ps1:143-152` |
| **OsmsPad**: device `ROOT\OSMSPAD` + **its own test certificate** | OsmsPad uninstall script | `Native/OsmsPad/*`, `setup.iss:113-121` |
| **ViGEmBus + HidHide** drivers installed at install time (not an option) | `--remove-deps` (optional) | `Program.cs:594-602` |
| Service registered **LocalSystem, auto-start** (`sc create … start= auto`, no `obj=`) | `--uninstall` | `Program.cs:582` |
| `fSingleSessionPerUser` written to `…\Terminal Server` **and** `SOFTWARE\Policies\…\Terminal Services` | original saved to `HKLM\SOFTWARE\OpenStreamMS\SingleSessionPerUser` | `SingleSessionPerUser.cs:26-33,91-119` |
| `SeShutdownPrivilege` **removed from Users** *or* **granted to a user** (two directions) | `shutdown-right-removed` **and** `shutdown-right-granted` in `%ProgramData%\OpenStreamMS` | `ShutdownRight.cs:25-32,73`, `LsaPolicy.cs` |
| `DisableLockWorkstation` (HKCU policy) | journal in `%ProgramData%` | `Services/Seats/ConsoleLockGuard.cs:23-81` |
| Per-device SDDL (seat USB access) | journal + restore | `SeatDeviceAccess.cs:48-86,232-255` |
| `fDenyTSConnections=0`, `fEnableWinStation=1`; `TermService` `Start` raised from Disabled(4) to Manual(3) | not journaled (intentional) | `RdpSessionCreator.cs:1494-1502,1521-1527` |
| **Panel firewall rule `OpenStreamMS - Web API`** (TCP, `profile=any`, `remoteip` per mode) | replaced per mode; removed on uninstall | `PanelNetworkAccess.cs:27,155-165` |
| Firewall: Moonlight + WebRTC ranges, **profile=any** | removed with session/uninstall | `StreamSessionService.cs:2088-2119` |
| `HKLM\…\Run\OpenStreamMSTray` | removed on uninstall | `Program.cs:609-614,675-678` |
| `HKLM\SOFTWARE\OpenStreamMS` (config root) | removed with uninstall/purge | `ServiceConfig.cs:150` |
| Isolated local users + profiles `osms-*` | `--purge-data` | `IsolatedUserManager.cs`, `DataPurge.cs:45-199` |
| **Always requires restart** after install | — | `setup.iss:219-224` |

---

## 6. Security boundary — current verified posture

Severity is the coordinator's judgement on verified code; **runtime exploitability is `UNRESOLVED`**.

| ID | Finding | Sev | Evidence |
|---|---|---|---|
| S1 | Panel defaults to **LAN over plain HTTP** (`PanelAccess="lan"` → `http://0.0.0.0:{port}`), firewall allow on all profiles; cookie `Secure` only under HTTPS | High | `PanelNetworkAccess.cs:23,43-44,147-176`; `AuthService.cs:197` |
| S2 | `sessions.json` stores **plaintext** Windows + Sunshine passwords and sits next to the exe in `{app}`, where any local user can read it unless the ACL holds. `SecureFile.RestrictToAdmins` returns immediately when not SYSTEM and swallows failures. The ACL *is* applied to the temp file before `File.Move` (the order is correct), but it is inherited-rights-created first and never re-verified on read | **Critical** | `StreamSessionService.cs:1044-1069,1075-1078,2186-2208`; `SecureFile.cs:16-20,44-47` |
| S3 | Secrets on command lines: `wfreerdp /p:<pw>`, `cmdkey /pass:<pw>`, `sunshine --creds <u> <pw>`. These processes run as the **unprivileged session user**, so the command line is readable by *any* local user via `Win32_Process.CommandLine` / Process Explorer — no admin needed | **High** | `RdpSessionCreator.cs:521,655`; `SunshineManager.cs:554-556` |
| S4 | Installer installs test-signed RemoteIdd + OsmsPad **unconditionally** with `-SkipTestSigningCheck`, importing a **trusted root**; README/docs call the driver "optional" | **High** | `setup.iss:95-121`; `install.ps1:89-101`; `README.md:279-282` |
| S5 | Failing provider can leave `RDP-Tcp` not listening (mitigated post-hoc by service self-heal) | High | `install.ps1:10-14`; `RdpWrapperManager.cs:199-241` |
| S6 | Extensions run PowerShell from third-party GitHub/zips **as SYSTEM** (`runAs` default `"system"`) ⇒ dashboard admin = SYSTEM | High (by design) | `ExtensionManifest.cs:73`; `ExtensionManager.cs:894-914` |
| S7 | Auto-update runs downloaded installer as SYSTEM with API-provided SHA-256 but **no Authenticode/publisher check** | Medium | `UpdateInstaller.cs:97-183`; `UpdateChecker.cs:225-231` |
| S8 | Firewall opens the whole Moonlight range (`port-5…port+21`, which includes the HTTPS panel at `+1`) plus WebRTC signalling, on `profile=any`. The code comment claims the panel "solo escucha en localhost", but **no bind address is ever written** to `sunshine.conf`. If Sunshine's default is to listen on all interfaces, panel and stream ports are reachable from the LAN | **High if it binds `0.0.0.0`** (`UNRESOLVED` — must be measured on the VM, ROADMAP R-1) | `StreamSessionService.cs:2082,2099-2100`; `SunshineConfigurator.cs:504-592` |
| S9 | Sunshine proxy accepts **any** TLS certificate | Low | `SunshineProxy.cs:23` |
| S10 | Seat pipe default ACL = `AuthenticatedUser` RW; safety rests on **exact client PID** check + session-0 requirement (implemented well) | Low | `SeatIpc.cs:121-179`; `SeatManager.cs:398,449` |
| S11 | Auth internals are sound: PBKDF2-210k with legacy migration, lockout, constant-time compare, HMAC nonce/signature validation, `Secure` cookie only under HTTPS, CSRF/cross-site POST block, console-only setup | Positive | `AuthService.cs:20-29,32-50,63-68,73-104,116-139,197`; `Program.cs:204-225,328-340` |
| S12 | Journals are not crash-atomic (power loss between journal write and system change) | Low | `INFERRED` from `SingleSessionPerUser.cs`, `ShutdownRight.cs` |
| S13 | Diagnostic bundle redacts credentials but includes logs/registry/process lists | Low | `DiagnosticsBundle.cs:348-595` |
| S14 | Auth is a **global path-based middleware**, not per-endpoint authorisation. Every endpoint is protected unless a path exemption matches (`IsPublicPath`, tray, HUD, composite-Steam). `/api/metrics` and `/scalar/v1`+`/openapi` are therefore protected only by that middleware; a future addition to `IsPublicPath` would silently expose them. This works today but is fragile by construction | Low (design risk) | `Program.cs:231-289,363-369,402,470-482` |
| S15 | Driver IOCTL surface is validated (unknown codes rejected, `SessionId != 0`, size + mode ranges) | Positive | `Native/RemoteIdd/Driver.cpp:688-739` |
| S16 | **`sessions.json`, `seats.json` and `service.config.json` are not covered by `.gitignore`** (`git check-ignore` → exit 1). They are written next to the executable at runtime and `sessions.json` holds plaintext passwords, so a stray `git add -A` after running a local build would commit credentials. Mitigation is procedural only (`AGENTS.md` §11) | Medium | `.gitignore` (no rule); `git check-ignore` `VERIFIED` |
| S17 | **The trusted-root import outlives the driver.** Because the one-use test certificate is installed into `LocalMachine\Root` **and** `TrustedPublisher`, *any local user* can sign code that Windows treats as trusted while it is present. This widens S6 and S7 (a SYSTEM-executed extension or update no longer needs to defeat signature checks, only to run) and is a machine-wide trust change that no uninstall path can safely leave behind | **High** | `install.ps1:89-101`; `THIRD_PARTY_NOTICES.md`; `INFERRED` consequence, `UNRESOLVED` exploitability |

---

## 7. Do-not-regress list (condensed; invariants in `AGENTS.md` §5)

1. `127.0.0.2` loopback identity + RemoteIdd CLSID + "only loopback gets the custom display".
2. RemoteIdd self-heal and `IsRemoteIddUsable` = false while a restart is pending.
3. Journal-then-revert for every machine mutation (§5) — restored on service start *and* `--uninstall`.
4. Sunshine pairing preservation across `--creds`; `credentials_file` kept separate from `file_state`.
5. Start guards (ports, same Windows user).
6. Sunshine config merge semantics (managed vs user keys).
7. Local-only bypass = loopback **and** TCP-owner PID in expected session.
8. Auth hardening and migration path; cross-site POST rejection; console-only `/setup`.
9. Seat pipe PID validation + session-0 server requirement.
10. Atomic file writes + corrupt-file quarantine.
11. Output escaping in dashboard/HUD; i18n HTML restricted to dictionaries.
12. `StreamSession.Password` stays `internal`.
13. Diagnostics redaction.
14. Driver IOCTL validation.
15. Backward-compatible loading of `sessions.json` / `seats.json` / `service.config.json`.

---

## 8. Test and regression reality

- **C# suite:** 24 files, **287 executed cases** (`RUN`), xUnit 2.9.3 + `Microsoft.AspNetCore.TestHost`.
  Scope = **pure logic and in-memory HTTP only**: panel-access ranges, update hash/redirect logic,
  extension manifest/endpoints, settings endpoints, culture middleware, mosaic layout, start guards,
  shutdown-right, RemoteIdd-off state, Sunshine log/level parsing. `VERIFIED` (run) + file names.
- **Not covered by any automated test:** WTS/RDP loopback, Sunshine provisioning and capture, seat start
  sequence, agent/host presentation, WinUSB input, HidHide/ViGEm, audio, drivers, installer,
  `--purge-data`, backup/restore, effective ACLs. `VERIFIED` (absence).
- **Node suites** (`RUN`): 18 + 20 + 3 pass. **`verify-http.cjs`** (not in CI) passes against a generated
  validation host. **`i18n-browser.cjs`** requires Playwright + Edge, not installed here — `NOT RUN`.
- **CI** (`.github/workflows/build-release.yml`): runs `installer-generator.test.cjs`, regenerates installer
  locales with a no-diff gate, builds the release installer. **Never runs `dotnet test`, `i18n*.test.cjs`,
  `verify-package.cjs` or the browser suite.** `VERIFIED`
- **Misleading-test warning:** none of the OpenStreamMS "integration-ish" tests are end-to-end; the
  repo documentation says so honestly (`tests/README.md:3-4,63-64`).

---

## 9. Documentation drift (code is canonical)

| Doc claim | Code reality |
|---|---|
| `docs/SEAT-AGENT-TODO.md:1-16` "seat agent/presenter pending, TODO hooks" | fully implemented (`SeatAgent.cs`, `SeatHost.cs`, `SeatManager.cs:345-503`) |
| `README.md:279-282` RemoteIdd "Optional in the installer" | installed unconditionally (`setup.iss:95-111`) |
| `build-installer.bat:64-66` RemoteIdd is an uncheckable task | no task exists |
| `setup.iss:95-100` claims RemoteIdd swaps the TermService DLL | `install.ps1:10-14` explicitly does not touch TermService |
| `ROADMAP.md:128-130` "first real-seat test passed" | `Native/RemoteIdd/README.md:1,76` + `TASKS.md:93-103`: D2 unchecked (`DOC-ONLY`, conflicting) |
| `ROADMAP.md:41-43` "update from dashboard still to do" | implemented (`Services/Updates/*`) |
| `ROADMAP.md:46-47` "tests run in CI" | CI never runs them |
| `ServiceConfig.cs:56-57` "SHA-256 hash" | PBKDF2-SHA256 (`AuthService.cs:18-51`) |
| `StreamSession.cs:132-134` "password rotates every start" | rotates only when the LSA secret fails (`IsolatedUserManager.cs:186-198`) |
| `StreamSessionService.cs:2082` "Sunshine panel only listens on localhost" | no bind address is written |
| `PROJECT_SCOPE.md:52-54,83` "RDP Wrapper/ViGEmBus management", layout | RDP Wrapper is detected only; drivers in `Services/Drivers` |
| `PROJECT_SCOPE.md:99` "compile without warnings" | 17 warnings |
| `SKILLS.md` (Spanish) | human-skills list, not agent instructions |
| `ROADMAP.md` "Automated tests … run in CI" | false as of this audit |

---

## 10. Evidence of what was actually run (this audit)

Executed 2026-12-11 on the audit host (Windows, .NET SDK 10.0.405 installed locally under
`C:\Projects\_tools`, Node v26.15.0, git 2.56.0):

- `dotnet build -c Release`, `dotnet publish -c Release -r win-x64 --self-contained true`
- `dotnet test` (VSTest — aborted, environmental) and the in-process xUnit runner — **287/287 pass**
- `node --test tests/i18n.test.cjs`, `tests/i18n-backend.test.cjs`, `tests/installer-generator.test.cjs`
- `tests/prepare-validation-host.ps1` + `dotnet build` + host run + `node tests/verify-http.cjs`
- `node tests/verify-package.cjs <publish>` (fails: native payload absent — expected)

**Not run:** installer, native builds/tests, drivers, service install/uninstall, `--purge-data`, any RDP
session, any seat, any Sunshine process, browser suite. **All runtime behaviour remains `UNRESOLVED` until
a disposable Windows VM pass is done** (see `ROADMAP.md` R-1 and `QUALITY_GATES.md` §6).

---

## 11. Open questions for humans

1. Is unconditional RemoteIdd + OsmsPad install with a **test certificate trusted at machine root**
   acceptable for a default install? Should it become opt-in, or move to a signed driver?
2. Should the panel default to `ThisPc` (loopback) instead of `lan`, and/or require HTTPS before allowing
   LAN access?
3. Are plaintext Windows + Sunshine passwords in `sessions.json` acceptable until a migration lands
   (DPAPI/LSA/Credential Manager)? Which store?
4. Which statement is authoritative for RemoteIdd release status: `ROADMAP.md`/`GUIA.md` ("passed") or
   `README.md`/`TASKS.md` ("D2 unverified")?
5. Should CI run the C# suite, the i18n suites and `verify-package` before packaging?
6. Who reviews extension catalogs, given extensions run as SYSTEM?
7. Is the Sunshine panel meant to be reachable from the LAN? If not, enforce a bind address.
8. Which stale docs should be deleted vs. rewritten (`SEAT-AGENT-TODO.md`, `RemoteIdd/TASKS.md`, `GUIA.md`,
   `PROJECT_SCOPE.md`)?
9. Is `StreamUser` (`streamuser` / `ChangeMe123!`) in `service.config.json` still meaningful? No code
   creates that account (`VERIFIED`), so it only suggests a default credential.
