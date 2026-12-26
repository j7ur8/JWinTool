# JWinTool

A single Windows tray utility that bundles everyday power tools, and the Windows
counterpart of [JMacTool](https://github.com/j7ur8/JMacTool):

- **Clear Screen** — covers every display with a black curtain and swallows all
  keyboard input, so the screen and keyboard can be wiped physically. Click
  **Restore System** to exit.
- **IJKL → Arrow Keys** — system-wide arrow-key navigation on the letter keys, armed by a
  layer key you choose (I/J/K/L are the arrows, N/M jump by word), a built-in replacement
  for the common Karabiner rule. Alt is left entirely alone, and only the six chords are
  touched.
- **Proxy** — a native port of [jpmanager](https://github.com/j7ur8/jpmanager):
  manage proxy profiles and apply them to npm, git, pip, curl, wget, yarn, maven,
  gradle, conda, go, Docker, NuGet, the Windows user environment, PowerShell, and
  the Windows system proxy. Compatible with existing `~/.jpmanager` data, so
  profiles can be copied straight over from a Mac.

Nothing here needs administrator rights to run: no registry key outside
`HKEY_CURRENT_USER` is touched at runtime, no service is installed, and no
machine-wide setting is changed. (Installing *into* `Program Files` needs
elevation, which the setup asks for — the tray app itself stays unelevated.)

## Build

```powershell
pwsh -File bootstrap-sdk.ps1   # once: fetches the .NET SDK into %LOCALAPPDATA%\dotnet
pwsh -File build.ps1           # build, test, package to dist\JWinTool
```

`bootstrap-sdk.ps1` downloads the official .NET SDK zip and unpacks it into a
portable folder (`%LOCALAPPDATA%\dotnet` by default; override with
`-InstallDir`). It runs no installer, writes nothing outside its target
directory, and can be removed by deleting that folder.

`build.ps1` produces `dist\JWinTool\`, which runs by double-click on a machine
with no .NET installed (the runtime is published alongside the two entry points).
It also produces `dist\JWinTool-setup-<version>.exe`, a single-file installer
with the whole program embedded — that is the artifact you hand out.
Useful switches: `-SkipTests`, `-Configuration Debug`, `-FrameworkDependent`.

CI runs in `.github/workflows/ci.yml`: it builds every project and runs the test
suite on a Windows runner. GitHub Releases are built by the workflows described
under [Release](#release).

### Two executables, on purpose

`JWinTool.exe` is the tray application and `JWinTool.Cli.exe` is the command
line. They cannot be one file the way JMacTool is: the console-versus-GUI
distinction is a subsystem flag fixed at compile time, and a GUI binary launched
from a terminal cannot report output to the shell that started it. This is the
same split Visual Studio and Windows Terminal use. Both share one engine.

`dist\JWinTool\` also contains `jp.cmd` and `jpmanager.cmd`, which forward to the
CLI so `jp list` works.

## Install and Uninstall

Double-click `JWinTool-setup-<version>.exe` (accept the elevation prompt):

- **Not installed** — setup copies the program to `C:\Program Files\JWinTool`,
  registers a machine-wide entry under *Settings → Apps* (so Windows knows how
  to uninstall it), creates an all-users Start Menu shortcut, and can launch
  the tray app when done.
- **Already installed** — setup asks whether to overwrite. Overwriting replaces
  the program files in place; your settings (`%APPDATA%\JWinTool\settings.json`)
  and profiles are kept. If you decline, setup asks to run the uninstaller
  first — a normal Windows install only ever replaces, never duplicates.
- **JWinTool is running** — setup asks to close it before replacing files
  (a polite close first, then a forced one after three seconds). An existing
  *Launch at login* entry is repointed to the new location if it needs to be.

Uninstall from *Settings → Apps*, or run `Uninstall.exe` in the install folder.
It removes the program, the shortcut, the Apps entry, and the autostart entry —
and keeps your settings and profiles.

For scripts: `JWinTool-setup-<version>.exe /quiet` installs without prompts;
`JWinTool-setup-<version>.exe --uninstall /quiet` uninstalls without them.

## Proxy Management

Proxy profiles support `http_proxy`, `https_proxy`, `socks5_proxy`, and
`no_proxy`. Profiles are stored one per file in `%USERPROFILE%\.jpmanager\profiles\`,
in the same format the macOS build uses:

```yaml
# ~/.jpmanager/profiles/office.yaml
version: 1
profile:
  name: office
  http_proxy: http://127.0.0.1:7890
  https_proxy: http://127.0.0.1:7890
  socks5_proxy: ""
  no_proxy: localhost,127.0.0.1
```

Two mapping rules apply when a profile is written to environment-style targets
(the user environment, the PowerShell profile block, and go env):

- `socks5_proxy` is written as the `ALL_PROXY` environment variable — the name
  tools actually read. A stray `all_proxy` in a terminal therefore belongs to
  this field, and unsetting or switching profiles rewrites/deletes it.
- When `https_proxy` is left empty, `HTTPS_PROXY` falls back to the
  `http_proxy` value.

Note that a `socks5://` value in `ALL_PROXY` requires SOCKS support from the
HTTP client: `requests` needs `PySocks`, while `httpx` needs `socksio`
(`pip install httpx[socks]`) — otherwise it fails with an `ImportError` the
first time it reads the environment.

### Built-In Targets

| App | Config location | Notes |
| --- | --- | --- |
| `environment` | `HKCU\Environment` | writes `HTTP_PROXY`, `HTTPS_PROXY`, `ALL_PROXY` (from `socks5_proxy`), `NO_PROXY`; affects every process started afterwards |
| `powershell` | `~/Documents/PowerShell/profile.ps1` | managed `# >>> jpmanager proxy >>>` block; hidden from the dashboard |
| `npm` | `~/.npmrc` | `proxy` / `https-proxy` |
| `git` | `~/.gitconfig` | `[http]` / `[https]` `proxy` |
| `pip` | `%APPDATA%\pip\pip.ini` | `[global] proxy` |
| `curl` | `~/.curlrc` | `proxy` / `noproxy` |
| `wget` | `~/.wgetrc` | toggles `use_proxy` |
| `yarn` | `~/.yarnrc` | space-separated `key "value"` form |
| `maven` | `~/.m2/settings.xml` | managed `<proxy id="jpmanager">` node |
| `gradle` | `~/.gradle/gradle.properties` | `systemProp.*` host/port/user entries |
| `conda` | `~/.condarc` | `proxy_servers` section |
| `go` | `%APPDATA%\go\env` | `HTTP_PROXY`, `HTTPS_PROXY`, `ALL_PROXY`, `NO_PROXY`; mirrored into the user environment — see below |
| `nuget` | `%APPDATA%\NuGet\NuGet.Config` | `http_proxy` / `no_proxy` under `<config>` |
| `docker` | `~/.docker/config.json` | Docker Desktop `proxies` section |
| `system` | WinINET registry | what browsers and most desktop apps honour; applied per user, no admin |

Extra file-backed targets (or overrides of the built-ins, merged by `name`) can be
added in `%USERPROFILE%\.jpmanager\targets\<target-name>.yaml`:

```yaml
version: 1
target:
  name: npm
  wayLabel: ~/.npmrc
  path: ~/.npmrc
  handler: ini-root
```

Supported handlers: `ini-root`, `ini-section`, `managed-ps-profile`, `line-kv`,
`yarnrc`, `maven-settings`, `condarc-proxy-servers`, `docker-json`,
`nuget-config`, `user-env-vars`, `system-proxy`. A malformed override file is
reported and the built-in definitions are used instead of disabling everything.

### Commands

```powershell
$JW = "$PWD\dist\JWinTool\JWinTool.Cli.exe"   # or the jp.cmd shim next to it
```

```text
JWinTool.Cli proxy                       # interactive profile browser (TTY)
JWinTool.Cli proxy add --name <name> [--http-proxy <url>] [--https-proxy <url>] [--socks5-proxy <url>] [--no-proxy <value>] [--force]
JWinTool.Cli proxy edit --name <existing-name> [--rename <new-name>] [--http-proxy <url>] [--https-proxy <url>] [--socks5-proxy <url>] [--no-proxy <value>] [--force]
JWinTool.Cli proxy remove <name> [--force]
JWinTool.Cli list [--json] [--show-secrets]
JWinTool.Cli set <app> <profile-name>
JWinTool.Cli unset <app> [--force]
JWinTool.Cli test <app> <profile-name>   # exit 0 on match, 1 on mismatch
JWinTool.Cli config                      # interactive app selector (TTY)
JWinTool.Cli shell-init powershell       # prints a PowerShell wrapper for instant session updates
JWinTool.Cli shell-apply powershell      # prints assignments for the current session
JWinTool.Cli login <enable|disable|status> [--json]
JWinTool.Cli keys [--seconds <n>] [--out <file>]   # print every key the hook sees
```

`unset environment` and `unset powershell` refuse to clear settings that match no
saved profile unless `--force` is passed (or confirmed interactively in a TTY),
because those two hold shared state that other tooling may depend on.

`list --json` masks credentials by default; `--show-secrets` includes them. The
macOS build printed them unconditionally.

To make `set environment` apply to the shell you are already in:

```powershell
Invoke-Expression (& jp shell-apply powershell)
```

Add `Invoke-Expression (& jp shell-init powershell) | Out-String | Invoke-Expression`
to your profile to have that happen automatically after `set`/`unset`.

### Menu Bar

The tray menu shows:

- **Clear Screen**
- **IJKL → Arrow Keys** (the layer key's name leads the row, e.g. `CapsLock+IJKL → Arrow Keys`)
- a **Managed Apps** section: every managed app with its matched profile, and a
  submenu to switch it to any saved profile (or `None`)
- a **Profiles** section: saved profiles with their values and an `Edit…` action,
  plus `Add Profile…`
- a **Launch at Login** toggle backed by `HKCU\...\Run`, grouped with **Quit**

## Windows specifics

These are the places where the Windows behaviour genuinely differs from the macOS
build, rather than being a port of it.

### No permissions to grant

macOS needs Accessibility and Input Monitoring grants, and a stable code-signing
identity to keep them across updates. Windows has no equivalent for anything here:
the low-level keyboard hook, the foreground-change hook, and the per-user registry
all work without elevation. The one thing elevation would buy is the ability to
*inject* into elevated windows, and that is handled rather than required — see
below.

### Proxy

- **The system proxy is the WinINET registry**, not `netsh winhttp`. WinINET is
  the per-user store browsers and most desktop apps read, and it needs no admin.
  The machine-wide WinHTTP proxy (Windows Update, BITS, services) is deliberately
  left alone because changing it requires elevation.
- **A profile with no `no_proxy` keeps the existing bypass list.** That list
  routinely carries entries no profile knows about, such as `<local>`, and wiping
  it would silently route local traffic through the proxy. Clearing the system
  proxy disables it but keeps the stored server and bypass values, which is what
  the Internet Options checkbox does.
- **Environment variables only reach newly started processes.** Each process owns
  the environment block it inherited at launch, so a running terminal keeps the
  old values until it restarts. The CLI says so and offers `shell-apply` for the
  current session.
- **The `go` target mirrors its values into the user environment.** cmd/go reads
  `HTTP_PROXY`, `HTTPS_PROXY`, and `NO_PROXY` from the process environment only —
  keys with those names in `%APPDATA%\go\env` show up in `go env` but never
  affect a download. Setting `go` therefore writes both the env file (so `go env`
  displays the intent) and the shared user environment (so `go` commands actually
  fetch through the proxy), and `list`/`test` report the user-environment state.
  Clearing `go` clears both, with the same shared-state guard as
  `unset environment`, because the two targets write the same variables.
- **INI-shaped targets lose comments.** `~/.npmrc`, `~/.gitconfig`,
  `~/.gradle/gradle.properties` and friends are parsed into a document model and
  re-serialized, so full-line comments and blank lines are not preserved. This is
  inherited from the original design; the line-based and marker-block handlers
  (`go`, `yarn`, `curl`, `wget`, `conda`, `powershell`, `maven`, `nuget`,
  `docker`) do preserve everything outside the region they own.
- **A malformed XML target file is refused, not replaced.** The macOS build
  rebuilt `settings.xml` from scratch when it could not be parsed, which deleted
  every unrelated element of a file that merely had a typo.

### IJKL → Arrow Keys

- **The chords are armed by a layer key, not by Alt.** Hold the layer key down and
  I/J/K/L become the four arrows while N/M jump by word. Alt used to arm them, as the
  macOS build's Option key does, and that is exactly what does not work on Windows: Alt
  there is a menu key — mnemonics, menu mode, `Alt+Tab`, `Alt+F4` — and a remap riding on
  it collides with all of it. Alt is now untouched by this feature.
- **Which key the layer is** comes from `remapLayerKey` in the settings file:
  `fn` on a keyboard that sends one,
  otherwise `capslock`, `scrolllock` or `menu`, each of which keeps its own function.
  A key code of your own can be given for a keyboard that sends something unusual.
  A modifier cannot be a layer key: its whole job is what it does *while* it is held,
  and a remap that swallowed it could not give that back on release.
- **The layer key is swallowed while it is held, and a tap is given back as itself.**
  A CapsLock press must not toggle the caps state on the way to a chord, so both the press
  and the release are consumed; a hold that armed no chord was an ordinary CapsLock press,
  so it is re-sent as one, and CapsLock keeps toggling. The same applies to ScrollLock and
  the menu key. A key whose release the keyboard never reports is not replayed this way —
  a tap whose end is never seen is not a tap.
- **The layer key's own events are the only source for a vendor key.** The remap asks the
  system's keyboard state whether the layer key is still down, as a guard against a release
  that never arrived — but `0xFF`, where every key without a standard code lands, is not
  part of that state, and asking about it always answers "not down". For a key like that the
  remap trusts the events, which is sound because a keyboard that sends Fn reports its
  release (measured: four presses, four releases, none left hanging).
- **Only the six mapped chords are touched**, and only while the layer key is down:
  everything else, Alt included, reaches the application exactly as it does without
  JWinTool.
- **N/M produce Ctrl+Arrow**, because that is the Windows idiom for a word-wise jump.
  Set `useControlForWordJump` to `false` in the settings file to send a plain arrow
  instead, which moves by one character.
- **The word-wise jump needs the arrow to travel behind the Ctrl press.** Ctrl is pressed
  for real, the arrow is sent as input, and the release waits: a keystroke cannot carry
  modifier state, because applications read it from the keyboard. It also has to *arrive*
  behind the press — measured: an arrow that reached the application ahead of
  the Ctrl key-down, with the target's own keyboard state still lacking Ctrl, moved the
  caret one character instead of a word. The arrow is given 50 ms before Ctrl is let go, so
  an application whose UI thread is that busy moves by one character instead of a word.
  Everything about this is measured against a stock edit control rather than assumed.
- **The replacement is sent as input, not posted as a message.** Posting was the right call
  while Alt armed the chords: an application that had already been given an Alt key-down was
  in menu mode, and in that state Windows drops a synthesized key-down. The layer key is
  swallowed and never reaches the application, so that reason went with Alt — and posting
  turned out to cost the word-wise jump, because a posted message is retrieved *ahead* of
  injected input. The arrow now goes the way a key goes; a program that reads the keyboard
  as input rather than as messages receives it, and one that filters synthetic input can
  still ignore it, which is its own decision to make.
- **In an elevated window the keystroke is passed through unchanged**, and the layer key
  is left alone there too. Sending input into an elevated window is blocked by UIPI, so
  consuming the chord would just lose the keypress; swallowing CapsLock in an
  administrator terminal, where nothing could be delivered anyway, would only cost the
  user its ordinary function. (Fn is swallowed even there — it has no function of its own
  to lose, and doing nothing would disable the remap without a word.) JWinTool says so once
  per window rather than doing it silently.
- IJKL → Arrow Keys is off by default; the tray row toggles it, one click on and
  the next off, and its tooltip carries the remap's description and any failures.

### The layer key: what a keyboard actually sends

Most keyboards handle the Fn key **inside themselves**: the keyboard applies the
combination and Windows is never told a key was pressed, so nothing running on the machine
can bind it — not this tool, not any other. A keyboard that *does* send it, on the other
hand, can be bound exactly like any other key, and then the remap rides on Fn itself.

Which of the two you have is a measurement, not a guess:

```powershell
JWinTool.Cli keys --seconds 40 --out keys.txt   # press Fn, Fn+I, I, CapsLock while it runs
```

It installs the same hook the tray application uses and observes without consuming, so
nothing typed while it runs is altered. Anything that appears in its output can be bound
with its own code — `remapLayerKey: "0xff:0x63"` — and a key that produces no line at all
is handled inside the keyboard and cannot be bound. The output also calls out any key that
was pressed without ever being released, because such a key cannot stay down for a whole
chord: the remap drops it again after the first key it arms.

A keyboard that sends the Fn key reports, for Fn:

```text
  down vk=0xFF scan=0x78 flags=ext
  up   vk=0xFF scan=0x78 flags=ext
```

so Fn is bindable there, and the scan code is what identifies it: `0xFF` is where every
key a keyboard has no standard code for lands, so the code alone would not say which key
it was. Held down, Fn stays reported until it is let go, and the letter keys keep sending
their ordinary codes underneath it — which is exactly what the remap needs, since the
letter it replaces never reaches the application on its own.

### Clear Screen

- Exit with the on-screen **Restore System** button, or the **Ctrl+Alt+Shift+J**
  hotkey. The hotkey is registered with the shell rather than handled in the
  keyboard hook, because a hook can be removed by the system without notice.
- All keyboard input is swallowed while the curtain is up, including Alt+Tab,
  Alt+F4 and Ctrl+Esc. Some Windows-key combinations may still reach the shell —
  that part of the shell sits above a user-mode hook — and **Ctrl+Alt+Del always
  works**, since no user-mode process can intercept it. This is a soft cover for
  wiping a screen, not a security boundary, exactly as on macOS.
- No Task Manager or Windows-key policy registry values are written: leaving those
  behind after a crash would be user-hostile.

### Settings

Feature toggles live in `%APPDATA%\JWinTool\settings.json`, deliberately separate
from `~/.jpmanager` so the profile store stays interchangeable with the tools that
read it.

```json
{
  "arrowKeyRemapEnabled": false,
  "useControlForWordJump": true,
  "remapLayerKey": "fn"
}
```

`remapLayerKey` names the key that arms the arrow remap: `fn` on a keyboard that sends one,
otherwise `capslock`, `scrolllock` or `menu`, or a key code of your own as `"0x14"` or
`"0xff:0x78"` (the virtual-key code, and the scan code when two keys share one). A name
this build does not know falls back to the default rather than switching the remap off, and
the tray tooltip says which key is in use.

## Project Layout

```
src/JWinTool.Core/        the engine — references no UI assembly, enforced by a test
  Proxy/                  jpmanager engine: store, targets, handlers, CLI
  Features/               keyboard hook, remap table, layer key, arrow delivery
  Settings/               feature toggles
  Interop/                every P/Invoke the project uses, in one file
src/JWinTool.App/         tray application (WinForms)
  Features/               clear screen
  Menu/                   profile form
src/JWinTool.Cli/         command line entry point
tests/JWinTool.Core.Tests/  xUnit coverage for the engine and the decision logic
```

The engine has no dependency on a UI framework, which is what lets the CLI run
without a message loop and keeps the proxy engine testable without a desktop. On
macOS that boundary is maintained by convention; here it is asserted by a test.

## Automatic updates

The tray application checks for a new release shortly after launch and offers
to install it when one is published. The check itself is automatic; installing
is not: nothing is downloaded or run until you choose **Install**, and the
installer then runs the same interactive setup described above (closing the
running tray app, asking about elevation, keeping settings). **Check for
Updates…** in the tray menu runs the check on demand and reports its outcome
either way — the automatic check stays quiet about being up to date and about
failing.

An update is only installed if its manifest, `latest.json`, carries a signature
from the update key compiled into the application and the installer matches the
SHA-256 named in that manifest. The manifest is published with each release and
verified against the public key in `JWinTool.Core.Updates.UpdateSignature`; the
private key lives only in the repository secret `UPDATE_SIGNING_PRIVATE_KEY`.
Without a matching signature the check fails and nothing named by the manifest
is downloaded. The first build with the updater is installed by hand once;
after that it updates in place.

### Update proxy

**Proxies…** in the tray menu sets the proxy the update check goes through — the
same idea as AI SSH's update proxy. The scheme is `http`, `https` or `socks5`,
and the address is `host:port` or `user:pass@host:port`. The setting lives in
`%APPDATA%\JWinTool\update-proxy.json`; the password is protected with DPAPI
(CurrentUser), not stored in plaintext. It is used only for the update check and
changes nothing else — not the Managed Apps targets, not the system proxy.

An empty address means a direct connection, and the check then bypasses system
proxy settings and environment variables too. A damaged or unreadable setting
is reported as an error rather than silently falling back to a direct
connection, and a proxy that cannot be reached fails the check rather than
trying to connect directly.

## Release

Releases are cut from a tag, and the tag workflow keeps the version and the tag
in step.

1. Run the **Tag** workflow from the Actions tab (or `workflow_dispatch`) with
   the version to release, for example `1.0.1`. Use `dry_run` first to see the
   diff without pushing.
2. That run validates the version, confirms it is newer and the tag is free,
   runs the tests, writes the version into `VERSION`, commits, creates the
   annotated tag, and pushes it.
3. It then invokes the **Release** workflow, which checks that the tag matches
   the declared version in `VERSION`, builds the installer on a Windows runner
   with `build.ps1`, generates and signs `latest.json`, and publishes a GitHub
   Release.

A release publishes `JWinTool-setup-<version>.exe`, its `.sha256` file, and the
update manifest `latest.json` with its signature `latest.json.sig`. The manifest
is written by `scripts/generate-update-manifest.ps1` and signed by
`scripts/sign-update-manifest.ps1` (ECDSA P-256 / SHA-256, IEEE P1363, Base64),
which also verifies it against the public key in the source before upload.
Pushing a `v*` tag by hand also starts the Release workflow, so tagging locally
with `git tag -a v1.0.0 && git push origin v1.0.0` works too. In that case bump
`VERSION` first, or the tag check will fail on purpose. The workflow can also be
run manually for an existing tag; it refuses to replace a release that already
exists.

The installer is unsigned, so Windows SmartScreen warns on first run.

## What is not here

- `JWinTool.exe` is unsigned, so Windows SmartScreen will warn on first run from
  a downloaded copy.
- No machine-wide WinHTTP proxy target, no Windows-key or Task Manager policy
  changes, and no code signing.
