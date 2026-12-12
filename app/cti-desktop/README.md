# CTI Desktop preview

The desktop reader opens directly in a window. It does not start ASP.NET,
bind to localhost, or keep the desktop window running after it closes. Clicking a publisher link
deliberately opens that HTTPS URL in the system browser.

Run with the .NET 10 SDK from the repository root:

```sh
dotnet run --project app/cti-desktop/CtiDesktop.csproj
```

Stop the browser preview first. Both programs use the same per-user Core
data directory (on Windows, `%LOCALAPPDATA%\Emecworks\CTI-Core`). No import,
reset, or copying is needed. First-use choices never change an existing archive. When Desktop
creates a brand-new archive, it offers a one-time **Başlangıç konuları**
chooser on first launch after installation. Selected groups enable their
reviewed publishers for manual collection only; nothing is downloaded and
automatic collection stays off. **Şimdilik geç** retains the defaults.
The desktop preview reads the SQLite archive
and saved summaries. In **Kaynakları yönet**, choose a topic, turn on a
publisher and select **Haberleri getir**. The source card reports the latest
attempt. Turning a source off stops further collection without removing its
saved news. Turn on **Günde bir kez otomatik kontrol** per publisher for
opt-in collection while Desktop is open. The app checks which sources are due
at startup and then with a local SQLite query every 30 minutes. Only a due,
enabled publisher receives a network request, one publisher at a time. An
automatic attempt waits at least 24 hours after the previous attempt,
including a failed or manual attempt. Manual refresh remains available without
waiting. RSS collection never calls Gemini.
In **Ayarlar**, you can edit, hide
or restore the sidebar subtitle and choose the theme. The moon/sun shortcut
changes the same saved preference. **Yerel verileri sıfırla** requires
typing `SIFIRLA` before clearing the shared Core archive, cached summaries,
source preferences and appearance. It forgets the active Gemini key and
turns off daily collection. It does not change a Self-Hosted installation,
the private VPS, or backups.

**Ayarlar → Türkçe AI özeti · Gemini** accepts a session-only API key. It
does not validate the key with a network request when you save it. After
activation, **Türkçe özet oluştur** appears on news cards with an RSS excerpt
and no saved summary. Each deliberate click sends the headline and RSS
excerpt only. Summaries are cached locally; closing the app or turning Gemini
off forgets the key but does not delete existing summaries.

The publisher selector is scoped to the selected subtopic
(or to the whole group when **Tümü** is selected). The legacy n8n edition
and private VPS are separate.

## Release downloads

Plan **one Desktop release** with clearly labeled assets for **Windows**,
**macOS**, and **Linux**, not separate public repositories or a combined
download. When more than one CPU architecture is supported on an OS,
label each asset accordingly (for example `macOS — Apple Silicon` versus
`macOS — Intel`). Bundle the .NET runtime so users do not have to install it.

Target a full Windows installer (no second application download), a macOS
app bundle in a DMG, and a Linux desktop package. Start with local topic
selection; do not require separate category downloads in the first release.
Publish checksums with the assets. Do not advertise an OS or CPU
architecture as supported until the packaged app has been installed and
started on that target. Public installers should cover platform signing
requirements, including macOS notarization. This preview does not publish
a release.

### Local Windows x64 installer preview

Use .NET 10, PowerShell 7 and the [Inno Setup](https://jrsoftware.org/inno-setup/)
command-line compiler. From the repository root:

```powershell
./scripts/build-cti-desktop-windows.ps1 -Version 0.1.0-preview.3 -OutputDirectory ./dist/CTI-Desktop-Windows-Setup -VerifyInstall -VerifyScheduler
```

Pass `-InnoCompiler` if `ISCC.exe` is not on PATH. The builder creates a
versioned setup EXE and SHA-256 file, without uploading anything. The local
preview is unsigned. It embeds the Windows x64 application and its .NET
runtime; it does not download files during setup or request administrator
access. Install files default to `%LOCALAPPDATA%\Programs\Emecworks\CTI`;
the existing `%LOCALAPPDATA%\Emecworks\CTI-Core` data directory is separate
and is not removed by the uninstaller. The installer offers an optional
desktop shortcut. Initial topics are chosen when the installed application
first opens, not in the installer.

`-VerifyInstall` additionally compiles a temporary installer with a separate
identity and no public shortcuts or uninstall registration, installs in a
temporary location, starts the installed app with synthetic test data, and
tests uninstall. It does not install the public preview into your profile.

Interactive Windows setup shows a separate **Start CTI in the background
at sign-in** checkbox, checked on a first install. It remembers the last
choice, including changes from **Ayarlar → Windows başlangıcı**. Silent setup
does not add or change this permission. Uninstall removes the scheduled task
without deleting the archive. Resetting the archive clears all source-level
automatic collection choices but does not change the Windows startup permission.

Windows Task Scheduler starts a short, windowless RSS check after sign-in
and at four-hour intervals while the user is signed in. It does not wake the
computer or start on battery. No CTI process waits in memory between checks.
Only a publisher explicitly configured for automatic collection can be
contacted, at most once per 24 hours automatically and one publisher at
a time. The scheduled worker and the open app share a lease to avoid
overlapping scheduled sweeps. No Gemini requests are made in the background.
The setting is currently available only for the installed Windows app.

`-VerifyScheduler` registers a separate test task, verifies that its status
can be enabled, and removes it. The real startup choice is not written;
the worker refuses to fetch from a test location.

### Ubuntu 24.04 x64 package preview

On Ubuntu 24.04 x64 with the .NET 10 SDK, Python 3 and `desktop-file-utils`:

```bash
bash scripts/build-cti-desktop-linux.sh 0.1.0-preview.4 ./dist/CTI-Desktop-Linux
```

The resulting `.deb` includes .NET, the CTI launcher and an application-menu
entry. It installs through the system package manager, which may fetch system
libraries if they are missing. On the target desktop, verify the companion
SHA-256 and use `sudo apt install ./CTI-Desktop-0.1.0-preview.4-Ubuntu-24.04-x64.deb`,
then open **CTI** from the application menu. Removing `emecworks-cti` does not
remove the current user's Core archive. This package does not register a login
or background service. It is not intended for other distributions or ARM.

In addition to the disposable window tests on all three runner operating systems,
Linux CI installs and removes the actual `.deb`, checks the launcher and
menu entry, and runs a synthetic RSS/archive smoke test on the installed program.
If all those steps pass, the CI run stores a temporary package with its checksum;
this does not publish a GitHub Release or replace testing in a real desktop session.

### macOS 15+ Apple Silicon disk image preview

On an Apple Silicon Mac with macOS 15 or later, select the .NET 10 SDK and use
the native Apple packaging tools (Command Line Tools for `lipo`) and Python 3:

```bash
bash scripts/build-cti-desktop-macos.sh 0.1.0-preview.5 ./dist/CTI-Desktop-macOS
```

The `.dmg` includes a self-contained `CTI.app`, an Applications shortcut, and a
companion SHA-256. There is no separate .NET download. The preview is **Apple
Silicon only** and uses an **ad hoc signature for CI**, not a Developer ID and
not notarization. It is not a public installer and the instructions do not
ask users to weaken Gatekeeper. Before external distribution, sign and
notarize with Apple and test the downloaded build on the target hardware.

macOS CI verifies the disk image and checksum, mounts the image read-only,
copies the application to a temporary directory, then opens that copy with a
synthetic window/RSS fixture. It verifies the code signature, architecture,
bundle icon and notices, and checks that removing the test app does not change
an independent archive sentinel. The package does not register launch-at-login.

The icon source is [Assets/cti.svg](Assets/cti.svg). To regenerate the
checked-in window PNG and Windows ICO after editing it, run
`node scripts/build-cti-desktop-icon.cjs` from the repository root with
Sharp available (optionally set `CTI_SHARP_MODULE` to the local module path).
