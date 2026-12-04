# Hardened copy of OpenStreamMultiSeat 2.3.2 — what was changed

Base: archive OpenStreamMultiSeat-2_3_2.zip, SHA-256
b9c365ac4d64e9df9c2e6a6e5f2dddf28ddd82ecfdc48770dd790ecae870b8a5

NOT compiled or tested (no .NET / Inno Setup in the environment where it was edited).
Build it yourself (GitHub Actions in your fork, see .github/workflows/build-release.yml)
and test in a VM before using it on your main PC. This is NOT a security guarantee.

## Changes
1. Program.cs: web panel / REST API now listens on 127.0.0.1 only (was 0.0.0.0, reachable
   from the whole LAN). It can only be opened on this PC (http://localhost:5000).
   If you need it from another device, set the address back to 0.0.0.0 in Program.cs.
2. Program.cs: the installer no longer opens the API port in Windows Firewall
   (profile=any) and removes the old "OpenStreamMS - Web API" rule if one exists.
   Function AddApiFirewallRule was deleted (it became unused).
3. Removed Sunshine/scripts/ (install-service.bat, add-firewall-rule.bat, update-path.bat,
   migrate-config.bat, sunshine-setup.ps1, ...): Sunshine's own helper scripts that install
   a system service, open firewall ports and edit PATH. OpenStreamMS never calls them.
4. Removed Sunshine/tools/sunshinesvc.exe (Sunshine's Windows-service wrapper; not used).
5. Removed deploy-h264.ps1 (developer deploy script; not referenced by the build).

## NOT changed (needed for the program to work, review them yourself)
- The installer still installs the RemoteIdd and OsmsPad drivers and imports their
  one-off self-signed test certificates into LocalMachine\Root and TrustedPublisher
  (Core/Installer/setup.iss, Native/*/install.ps1). The seat feature needs them.
  Uninstall removes the certificates. Check certlm.msc afterwards.
- TermService is modified via RDP Wrapper components; PowerShell runs with
  -ExecutionPolicy Bypass inside the installer.
- DLL injection hooks (Native/SteamHook, Native/NetHook) are part of the isolation.
- Sessions' RDP passwords are stored in sessions.json (admin-only ACL).
- Prebuilt binaries are kept as they were: Sunshine/sunshine.exe, Sunshine/zlib1.dll,
  Sunshine/tools/audio-info.exe, Sunshine/tools/dxgi-info.exe, FreeRDP/wfreerdp.exe
  (SHA-256 in the original archive: sunshine.exe 461ddd3d...8a5fef,
  dxgi-info.exe 416cf276...a5add, wfreerdp.exe 0128ceef...50618).
