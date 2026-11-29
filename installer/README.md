# Vyxum installer

`VyxumSetup-<version>.exe` is a single setup program built with [Inno Setup 6](https://jrsoftware.org/isinfo.php) (decision V-36). Inno Setup is only needed on the build machine and in CI; it is not part of the product.

## Build locally

Prerequisites (Windows x64):

- .NET 10 SDK (see `global.json`)
- Node.js 22
- Inno Setup 6 (`ISCC.exe` in `Program Files (x86)\Inno Setup 6` or on `PATH`)

```powershell
./installer/build-installer.ps1
```

Result: `artifacts/installer/VyxumSetup-<version>.exe`.

Options:

| Option | Meaning |
|---|---|
| `-Version 1.2.3` | Product version. Default: `<Version>` in `Directory.Build.props` (single version source). |
| `-OutputDir <path>` | Where the setup program is written. |
| `-SkipCompile` | Only publish the applications into `artifacts/publish`; do not run Inno Setup. |
| `-ModulesRepo <path>` | A checkout of an add-on modules repository. Default: `../vyxum-pro` next to this repository, when it exists. |
| `-CoreOnly` | Build the setup program with the open core only, even when `../vyxum-pro` exists. |

The script builds the web UI (`npm ci`, `npm run build`), publishes Host, Agent and Desktop (Release, win-x64, self-contained, folder publish) into `artifacts/publish/{web,agent,desktop}`, checks the result (`wwwroot/index.html`, `WebView2Loader.dll`) and runs `ISCC`.

Add-on modules: every `src/*/Vyxum.Modules.*/Vyxum.Modules.*.csproj` of the modules repository is published into `web/modules/<name>`. Files the host already ships are left out of the module folder. The host loads every `modules/<name>/<name>.dll` at start, each in its own load context that takes shared assemblies from the host, so no setting is needed. A module that needs a license stays locked until one is loaded. The modules repository must have a `THIRD-PARTY-NOTICES.txt`; it is appended to the core's notices in the setup program.

## What the installer does

- Requires Windows 10 or 11, 64-bit. `MinVersion=10.0.14393` (Windows 10 version 1607, the oldest Windows that .NET 10 supports) and `ArchitecturesAllowed=x64compatible` stop the setup on Windows 7, 8, 8.1 and on 32-bit Windows before anything is copied; the message (Turkish and English) is set in `[Messages]`.
- Installs to `Program Files\Vyxum` (`Web\`, `Agent\`, `Vyxum.exe`); needs administrator rights; Turkish and English (chosen from the Windows language).
- Creates `%ProgramData%\Vyxum\vyxum.json` only if it does not exist (default address `http://localhost:5000`), then runs `Vyxum.Host.exe --ensure-agent-key`, which adds a random agent key for the web application and the agent unless one is set.
- Registers the Windows services **Vyxum Web** and **Vyxum Agent** (automatic start), each running as its own virtual account (`NT SERVICE\Vyxum Web`, `NT SERVICE\Vyxum Agent`) instead of LocalSystem.
- Limits `%ProgramData%\Vyxum` to SYSTEM, administrators, the web service (change) and the agent service (read); it no longer inherits the ProgramData rights that let every user read it. Failure recovery: restart after 5 seconds, three times; also applied when the process exits with an error code on its own (the web host does this on purpose after the database is changed in the setup wizard).
- **Local network access (optional task, off by default):** "Allow phones and other computers on the local network to open Vyxum". When ticked, the installer runs `Vyxum.Host.exe --set-network-access on` (writes `Urls` as `http://0.0.0.0:<port>` in `vyxum.json`, keeps the port) and adds the Windows Firewall rule "Vyxum" (inbound TCP 5000, `remoteip=localsubnet`, domain and private profiles). Unticked: `Urls` is `http://localhost:<port>` and the rule is removed. An update keeps the earlier choice (remembered task, or the current `Urls`). Uninstall deletes the rule. The agent's `ServerUrl` stays on localhost.
- Creates desktop and start-menu shortcuts and offers to open Vyxum at the end.
- **Update:** run the newer setup. It stops both services, copies `vyxum.db` (and `-wal`/`-shm`) to `%ProgramData%\Vyxum\backups\vyxum-<date>-before-setup-<old version>.db`, replaces the files and starts the services. Existing settings in `vyxum.json` are never changed; only a missing agent key is added.
- **Uninstall:** stops and deletes the services and removes the program files. Data in `%ProgramData%\Vyxum` is kept unless the user answers "Yes" to the question asked at the end (default "No").

## Files

- `vyxum.iss` Inno Setup script (UTF-8 with BOM; keep it that way).
- `vyxum.default.json` default shared settings.
- `THIRD-PARTY-NOTICES.txt` licenses of bundled components.
