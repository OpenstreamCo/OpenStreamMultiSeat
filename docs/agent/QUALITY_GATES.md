# QUALITY_GATES — what must pass, and how to prove it

> Every gate below was executed during the Phase 0 audit unless marked otherwise. Results are recorded
> with the commit they were run against. **Never report a gate as passing without pasting the output you
> actually saw** (`AGENTS.md` §2.4).

Baseline reference: commit `9fb8c5e6`, 2026-12-11, SDK 10.0.405, Node v26.15.0.

---

## 0. Gate matrix

| Gate | Command | Required for | Baseline result |
|---|---|---|---|
| G1 Build | `dotnet build -c Release` | every change | **PASS** — 0 errors, 17 warnings |
| G2 Unit tests (C#) | `dotnet test tests/OpenStreamMS.Tests/OpenStreamMS.Tests.csproj -c Release` | every change | **PASS (287/287)** — via in-process runner; VSTest blocked in this environment, see §2 |
| G3 Frontend i18n | `node --test tests/i18n.test.cjs` | dashboard/UI text changes | **PASS** 18/18 |
| G4 Backend i18n | `node --test tests/i18n-backend.test.cjs` | backend strings | **PASS** 20/20 |
| G5 Installer generator | `node --test tests/installer-generator.test.cjs` | `Core/Installer/**` | **PASS** 3/3 |
| G6 Publish | `dotnet publish -c Release -r win-x64 --self-contained true` | packaging | **PASS** |
| G7 Package contents | `node tests/verify-package.cjs <publish-dir>` | packaging | **FAIL (expected)** on a bare publish — native payload produced only by `build-installer.bat` |
| G8 Public-path HTTP | `tests/prepare-validation-host.ps1` → `node tests/verify-http.cjs <url>` | `Program.cs` routing/auth, locales | **PASS** 22/22 locales |
| G9 Browser i18n | `node tests/i18n-browser.cjs` | UI text changes | **NOT RUN** — Playwright/Edge not installed |
| G10 Native build + self-tests | `Native/RemoteIdd/build.cmd`, `Native/OsmsPad/build.cmd` | any `Native/**` change | **NOT RUN** — no C++/WDK toolchain here |
| G11 Installer build | `call Core\Installer\build-installer.bat` | installer changes | **NOT RUN** |
| G12 VM verification | see `WORKFLOW.md` §6 | drivers, RDP, seats, installer, ACLs, firewall | **NOT RUN** — no VM |

**A change that touches a G10–G12 area cannot be merged on static inspection alone.** It is `UNRESOLVED`
until the VM block exists in the PR.

---

## 1. G1 — Build

```powershell
dotnet build -c Release
```

Pass criteria: `0 Error(s)`. **Warnings must not increase.** Baseline warnings (17), by kind:
`MSB3277` WindowsBase/WebView2 version conflicts, `CS8604`×4 (`IsolatedUserManager.cs:299,356,513,514`),
`AD0001`×4 (ASP.NET Core route analyzer `NullReferenceException`), `CS8625`, `xUnit2008`.

If the machine lacks .NET 10 (`NETSDK1045`): install the SDK privately, do **not** retarget:

```powershell
dotnet-install.ps1 -Channel 10.0 -InstallDir C:\Projects\_tools\dotnet10
$env:DOTNET_ROOT='C:\Projects\_tools\dotnet10'; $env:PATH="$env:DOTNET_ROOT;$env:PATH"
```

---

## 2. G2 — C# unit tests

```powershell
dotnet test tests/OpenStreamMS.Tests/OpenStreamMS.Tests.csproj -c Release
```

Pass criteria: all tests discovered and passed, 0 failed, 0 skipped. Baseline: **287 passed**.

**Known environment trap (verified).** On hardened/sandboxed Windows, VSTest aborts with:

```
Testhost process exited with error: Unhandled exception.
System.ComponentModel.Win32Exception (5): Access is denied. at System.Diagnostics.Process.set_EnableRaisingEvents
```

This is the test host being unable to open its **parent process handle** — an environment restriction, not a
product failure (reproduced independently: `EnableRaisingEvents` fails for the same reason). Do **not**
"fix" it by changing product code.

**In-process fallback** (what this audit used to get a real 287/287 result): a tiny console app that
references `xunit.runner.utility` 2.9.3 and runs the built test assembly without `AppDomain`:

```csharp
var runner = new XunitFrontController(AppDomainSupport.Denied, asmPath,
                                     configFileName: null, shadowCopy: false);
using var sink = new MySink();                    // ITestFrameworkExecutionFinished
var discovery = new TestDiscoverySink();
runner.Find(includeSourceInformation: false, discovery, new TestFrameworkOptions());
new ExecutionOptions().SetSynchronous(true);
runner.Run(omitVisualStudioSourceInfo: true, sink, new TestFrameworkOptions());
```

Requirements: run from the test project's `bin` directory, give the runner the **same `runtimeconfig`** as
the test assembly (`Microsoft.NETCore.App` + `WindowsDesktop.App` + `AspNetCore.App`). Treat this as an
**audit workaround**, not a supported gate: a normal `dotnet test` on a normal CI runner is the real gate
(G2 must be wired into CI — `ROADMAP.md` F-4).

---

## 3. G3/G4/G5 — Node suites

```powershell
node --test tests/i18n.test.cjs          # 18
node --test tests/i18n-backend.test.cjs  # 20
node --test tests/installer-generator.test.cjs  # 3
```

G3 enforces parity of the **22 locales** across dashboard, backend, tray and installer; a new key added to
fewer than all locales fails here. G5 asserts installer generator idempotency and that same-version
upgrades exclude mutable config from wildcard copying.

Pass criteria: `# fail 0` for each.

---

## 4. G6/G7 — Publish and package contents

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -o C:\Projects\_build\osms-publish
node tests/verify-package.cjs C:\Projects\_build\osms-publish
```

G6 passes today. **G7 fails on a bare publish** with `Missing package file: steam/osms-steamhook.dll`
(and the same for `remoteidd-pkg/`, `drivers/`) because those are produced by `build-installer.bat:33-106`.
A G7 pass therefore requires the installer build (G11). Until G11 is available, G7's expected result is
`FAIL` — record it as *not applicable* rather than as a pass.

---

## 5. G8 — Public-path HTTP verification

Catches auth-middleware regressions: every public path must answer 200 and every private path must answer
401/an redirect *before* login.

```powershell
tests/prepare-validation-host.ps1 -Dest C:\Projects\_build\vh
dotnet build C:\Projects\_build\vh\ValidationHost\*.csproj -c Release
# start the host, then:
node tests/verify-http.cjs http://127.0.0.1:<port>
```

Baseline: all locale JSONs 200, exit 0. This test is **not** in CI (`ROADMAP.md` F-4).

---

## 6. G9–G12 — What static gates cannot prove

| Gate | Why it cannot be replaced by reading code |
|---|---|
| G9 | Rendered DOM/locale switching and `data-i18n` coverage are runtime facts. |
| G10 | Driver IOCTL validation, IddCx frame paths and UMDF lifetime are kernel-adjacent behaviour; `build.cmd` also runs `SharedFrameTest`, `ProviderTest`, `PerfTest`, `XboxSeriesTest` with `\|\| exit /b 1`. |
| G11 | Inno Setup compiles `setup.iss` + generated locales/messages; only a compile proves the script is valid. |
| G12 | Everything in `WORKFLOW.md` §6: RDP-Tcp provider swap, session creation, seat capture, HidHide/ViGEm, audio, ACLs, firewall, Event Log, uninstall/`--purge-data`. |

VM evidence block (paste into the PR):

```markdown
### VM evidence
- OS: Windows 11 24H2 (build …) — disposable VM snapshot before run
- Build: commit <sha>, installer <name>, version …
- Steps: 1) … 2) …
- Observed: <paste>
- Not exercised: <list>
```

**Never claim Windows runtime behaviour from a static read** (`AGENTS.md` §2.5). This audit is itself subject
to that rule: `PROJECT_STATE.md` §10 lists exactly what was run and §4 marks every hardware-dependent
feature `UNRESOLVED`.

---

## 7. Documentation gates (for doc-only changes like Phase 0)

- [ ] Every `path:line` citation resolves at the stated commit (spot-check each one; `grep` the symbol).
- [ ] Every relative link resolves (each markdown link target file exists).
- [ ] Claims carry a label: verified / assumption / proposal / unresolved.
- [ ] `git diff --stat` contains only intended files; no source, test, installer or config file modified.
- [ ] No secrets, logs, session files or build output staged.

---

## 8. Pre-merge checklist (reviewer-run)

- [ ] G1, G2, G3–G5 pass locally on the PR head.
- [ ] Any change under `Core/Installer/**`, `Native/**`, `Program.cs` routing or auth also shows G7–G12 as
      applicable/not-applicable **explicitly** — silence is not a pass.
- [ ] Diff matches the issue scope.
- [ ] `AGENTS.md` §5 invariants untouched, or the PR explains why the invariant still holds.
- [ ] New persisted field has a backward-compatible default.
- [ ] New user-visible string in all 22 locales.
- [ ] Licensing/attribution complete for any ported code.
- [ ] `WORKLOG.md` entry present.
