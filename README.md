<p align="center">
  <img src="assets/icon.png" alt="Xuthenticator icon" width="112" height="112">
</p>

<h1 align="center">Xuthenticator</h1>

<p align="center">
  A secure, lightweight, local-first authenticator and password vault for Windows.
</p>

<p align="center">
  <a href="https://github.com/MRXXXGMRYT/Xuthenticator/actions/workflows/ci.yml"><img src="https://github.com/MRXXXGMRYT/Xuthenticator/actions/workflows/ci.yml/badge.svg" alt="CI status"></a>
  <a href="https://github.com/MRXXXGMRYT/Xuthenticator/releases/latest"><img src="https://img.shields.io/github/v/release/MRXXXGMRYT/Xuthenticator" alt="Latest release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D6.svg" alt="Windows x64">
</p>

---

**Xuthenticator** keeps your one-time codes, everyday passwords, recovery files and backup codes in a single encrypted vault that never leaves your PC. No account, no telemetry, no cloud sync, no subscriptions — just a fast native Windows app with a premium interface, a system tray companion and a proper installer.

> [!NOTE]
> **OS-wide password-field prompts are optional and off by default.** When enabled in Settings, clicking a password field in another app or browser shows a small non-activating card with matching saved logins while the vault is unlocked; while the vault is locked, a floating master-password window unlocks prompts for 30 seconds first. It uses Windows UI Automation to detect the field and `SendInput` to type the account and password you choose — no keyboard or mouse hooks, no process injection, no screen reading and no clipboard use. It cannot detect or fill elevated windows, games/anti-cheat, or fields that apps do not expose to UI Automation; see [Password-field prompts](#password-field-prompts-optional) for the full behavior and limits.

## Features

### Authenticator
- **Codes hidden by default** — every code is masked as dots. One global eye button reveals or hides all codes at once; hovering a single code with the mouse briefly reveals only that code, and the copy button still copies the code while it stays masked. Revealed state resets when you leave the page or lock the vault.
- **TOTP** (time-based) and **HOTP** (counter-based) accounts.
- SHA-1, SHA-256 and SHA-512; 6 or 8 digits; 15, 30 or 60 second periods; HOTP counter with a one-click **Next code** action.
- Editable entries with **Name** (optional), **Account** (required) and **Key** (required, Base32).
- Live refresh ring, one-click copy (with clipboard auto-clear), search and All / TOTP / HOTP filters.
- **Drag to reorder** — grab the grip handle on any account card and drop it on the insertion line to move it; the new order is saved inside the encrypted vault. Reordering is available when no search or filter is active.
- Per-account **QR code** window with a copyable `otpauth://` setup link and PNG export.
- **Entry icons** — every account card and password row shows an icon tile. Keep the default Lucide **user-round** mark, pick one of 60+ built-in service logos from Simple Icons, or upload your own image (converted to a compact PNG and stored inside the encrypted vault).

### Passwords
- Store **Name** (optional), **Account** (required) and **Password** (required) for each login.
- **Hidden by default** — every password is masked with asterisks until you click the eye icon. Revealed values hide again when you switch pages or lock the vault.
- Built-in **suggested password generator**: adjustable length, uppercase / lowercase / digits / symbols, exclude look-alikes, strength meter, regenerate, copy and apply.
- **Drag to reorder** — grab the grip handle on the left of a password row and drop it between rows; the order is persisted in the encrypted vault and is available when no search is active.
- Copy, reveal, edit, delete and search.

### Recovery
- Store recovery **files** (PDF, text, images, binary key files — any file type up to 16 MiB) or **recovery text** for an account, so the original file stays available inside the vault even after you delete the downloaded copy.
- Each entry has a **Name**, **Account** and **Content**. Uploaded files keep their original file name and bytes; text is extracted when possible (PDF via PdfPig, plain text and Markdown with automatic encoding detection) so it can be copied.
- **Get file** saves the original file in its original format and extension byte-for-byte (or a `.txt` file for manual text entries); **Copy** puts the extracted or typed text on the clipboard.
- Edit, delete (with the 5-second confirmation) and search; manual or extracted text is limited to 2,000,000 characters.
- **Drag to reorder** — use the grip handle on the left of a card and drop it on the insertion line; the order is saved in the encrypted vault when no search is active.
- Export and import recovery entries as `Xuthenticator-Recovery.json`, including the original file bytes.

### Backup codes
- Store one-time backup codes for an account by **uploading a file** (`.pdf`, `.txt`, `.md` and other text files) or **typing or pasting them manually** — one code per line.
- Each entry has a **Name**, **Account** and **Codes**. Uploaded PDF and text files are scanned for code-like lines (bullets, numbering, `Code N:` prefixes, quotes, commas, semicolons, tabs and pipes are cleaned up, and prose is skipped) and shown for review before saving.
- Cards are **collapsed by default** — click the chevron to expand the codes downward and click it again to collapse.
- Copy a single code or **Copy remaining** to copy every unused code at once; remove a used code with its **×** button (saved immediately, no confirmation dialog) so the card always shows only codes that are still unused.
- Edit, delete (with the 5-second confirmation) and search; up to 500 codes per entry (128 characters each, exact duplicates removed).
- **Drag to reorder** — grab the grip handle on the left of a card and drop it on the insertion line; the order is persisted in the encrypted vault when no search is active.
- Export and import backup codes entries as `Xuthenticator-BackupCodes.json`.

### Password-field prompts (optional)
Turn on **Settings → Password Prompts → Offer saved passwords in other apps** (off by default). While the vault is unlocked — or for 30 seconds after **Unlock for 30 seconds** in the tray menu, or after unlocking from the floating prompt below — clicking a password field in another Windows app or browser shows a compact card next to the field with matching saved logins.

- **Floating unlock while locked** — when the feature is on and the vault is locked, clicking a password field in another app automatically shows a floating master-password window next to the field. After the correct master password, the fill card replaces it and prompts stay unlocked for 30 seconds (the main app window stays locked).
- **Non-activating card** — it never takes focus from the field, so typing still goes to the app you clicked. It sits below the focused field (above, or inside the monitor work area, when there is no room below) and hides as soon as focus leaves the field, the vault locks or the setting is turned off.
- **Saved logins only, always masked** — rows show the saved name, account and `********`; the password itself is never placed in the prompt UI. Rows are ranked by matching entry names and accounts against the foreground window title, app/process name and field label (up to 8 entries; passwords are never used for matching). When nothing matches, saved logins are listed alphabetically so you can still pick one.
- **Click a row to fill account and password** — Xuthenticator re-checks the foreground window and focused field, fills the saved account/username when the page has an account field next to the password field and the entry has an account, then selects any existing text in the password field and types the password as Unicode keystrokes with `SendInput`. **Shift+click** fills only the password and leaves the account field untouched. Browser and custom fields use `Ctrl+A`; native `Edit`, `RichEdit` and WinForms text boxes are selected with `EM_SETSEL`. Nothing is written to or read from the clipboard. If Ctrl, Alt or the Windows key is held, or focus moves mid-fill, it stops and shows an inline message instead.
- **Dismiss or exclude** — closing the card (or filling a password) keeps it hidden for that field until focus leaves and returns. **Don't prompt in <app>** excludes that app; excluded apps are listed in Settings and can be removed there at any time. Only the excluded app names are stored, in `settings.json`.
- **Quiet detection** — Windows UI Automation focus events plus a low-frequency check of the focused element while active. No global keyboard or mouse hooks, no process injection, no screen reading or keystroke logging, and no network traffic.

**Limits:** prompts only work where Windows UI Automation reports the focused element as a password field.

- Elevated (administrator) windows cannot be detected or filled from the standard-privilege app, and some secure or protected fields reject synthetic input.
- Games, anti-cheat-protected titles, canvas/custom-drawn interfaces and legacy or embedded apps that do not expose their fields to UI Automation are not supported.
- Browsers and apps must expose their password fields to Windows UI Automation; a field that does not report itself as a password field is invisible to the prompt.
- Filling is interactive only: the card never submits a form and never reads back what was typed.

### Import & export
- Paste `otpauth://` links, Google Authenticator migration links, `https://` QR image URLs or a Xuthenticator JSON export — one per line.
- Import from QR image files, `.txt`, `.json` or encrypted `.xbackup` files, paste a QR image straight from the clipboard, or fetch a QR image from a URL.
- **Review before adding:** every imported item — account, password, recovery entry or backup codes entry — is parsed locally, listed with its type, duplicates are flagged (`ALREADY IN VAULT` / `DUPLICATE`) and unchecked by default. Nothing is written until you press **Import selected**.
- Export authenticator accounts as **Google Authenticator migration QR codes** (PNG images, up to 10 accounts per code, plus a migration link list), a Xuthenticator JSON file, or a plain-text `otpauth://` list.
- Export passwords as **CSV** or **JSON**, with a clear warning that these files are not encrypted.
- Export **recovery entries** and **backup codes** as re-importable JSON files, or add either kind directly from the Import & Export page.
- Create and restore **encrypted backups** (`.xbackup`) protected by a separate backup password. Backups contain all accounts, passwords, recovery entries and backup codes.

### Automatic updates
- **Automatic updates** (on by default, can be turned off in Settings): shortly after startup and every six hours, Xuthenticator checks the latest public GitHub release. When a newer version is available, it downloads the Windows installer to a temporary folder and verifies its SHA-256 against the release's `SHA256SUMS.txt`.
- When the download is verified, Settings shows **Install update**. Installing runs the silent per-user installer and reopens Xuthenticator (normal or minimized); the encrypted vault, settings and saved files are kept untouched in their existing data folder.
- **Check for updates** in Settings runs the same check on demand. If the check fails or the checksum does not match, nothing is installed and the temporary file is deleted.

### Security
- **Everything is encrypted locally** with **Argon2id** (64 MiB memory, 3 iterations, 2 lanes, 16-byte salt) and **AES-256-GCM** (12-byte nonce, 16-byte authentication tag). The header (format, version, KDF parameters, salt) is bound as additional authenticated data.
- Your master password is never stored. A wrong password or tampered vault cannot be decrypted.
- **Optional master-password hints** (off by default): save up to three one-line hints (32 characters each) in Settings. The lock screen starts with no hints; each incorrect master password attempt reveals one more — one after the first wrong attempt, two after the second, all three after the third (or as many as you saved). Hints reset whenever the vault is unlocked. They are stored **unencrypted** in `settings.json` so they can be shown before the vault is unlocked — never put your master password, or an obvious part of it, in a hint.
- **5-second delete confirmation:** deleting an authenticator, password, recovery entry or backup codes entry asks *Are you sure? / This action can't be undone* with **No** as the default choice. **Yes** stays disabled while it counts down `5 → 4 → 3 → 2 → 1`, and only becomes clickable once the button reads **Yes**. Removing a single used backup code does not ask, and saves immediately.
- **Auto-lock** after inactivity (default 5 minutes; configurable: Never, 1, 5, 15, 30 or 60 minutes), and immediately when Windows is locked, the session is disconnected, or the PC suspends. Auto-lock is silent: the vault locks in the background without opening the window from the tray or restoring it from minimized; the next time you open the app it shows the lock screen.
- **Clipboard auto-clear** (default 30 seconds): copied codes and passwords are wiped automatically, but only if the clipboard still contains the value Xuthenticator put there.
- **Atomic saves** — every change is written to a temporary file and swapped in with `File.Replace`, keeping the previous encrypted vault as `vault.xvault.bak`. The backup is only used if the main vault is missing or structurally corrupt, never when password authentication fails.
- **Optional OS-wide password prompts** are strictly opt-in, off by default and active only while the vault is unlocked. They use Windows UI Automation, a non-activating card and `SendInput` only — no keyboard or mouse hooks, no process injection, no clipboard use, no screen reading and no keystroke logging. Only explicitly excluded app names are stored, in `settings.json`.
- **No account, analytics or telemetry.** The only outbound requests Xuthenticator makes are the optional automatic update check/download against the public GitHub Releases API (on by default, can be turned off in Settings; installers are SHA-256 verified before installation) and fetching a QR image from a URL you explicitly paste.
- Master password change re-encrypts the vault with a fresh key and salt (and rewrites the backup snapshot with the new password).
- Vault data unlocked from the tray waits behind the lock screen; the tray **Unlock for 30 seconds** action unlocks password-field prompts only, never the app window.
- **Test build isolation:** a Debug build (or any build with `-p:TestBuild=true`) compiles as `XuthenticatorTest.exe`, uses `%LOCALAPPDATA%\XuthenticatorTest`, its own single-instance mutex/events and its own `XuthenticatorTest` startup value, so it can run side by side with the real app without touching the real vault.

### Tray, startup and desktop integration
Right-click the tray icon for:

| Tray item | Behaviour |
| --- | --- |
| **Open Xuthenticator** | Shows and focuses the main window. |
| **Unlock for 30 seconds** | Asks for the master password, then enables password-field prompts for exactly 30 seconds without opening the app window. The tray tooltip counts down; when time expires the vault locks again silently. Disabled while the vault is unlocked or when password prompts are off (a tray notification points to Settings). Any other tray action or opening the app locks it immediately. |
| **Add new... → Authenticator** | Opens *only* the add-authenticator window (the main window stays hidden). |
| **Add new... → Password** | Opens *only* the add-password window (the main window stays hidden). |
| **Get code** | Opens the app on the **Authenticator** tab only. |
| **View passwords** | Opens the app on the **Passwords** tab only. |
| **Quit Xuthenticator** | Exits cleanly. |

- Closing the window hides it to the tray (first time shows a short notification); **Keep running in the tray** can be turned off in Settings.
- **Launch at sign-in** registers `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Xuthenticator` with `"Xuthenticator.exe" --minimized`. On sign-in the app starts quietly in the tray on the lock screen. No administrator rights are required.
- Single instance: launching Xuthenticator again brings the existing hidden window back instead of starting a second copy.
- The tray menu is custom-rendered to match the active theme — dark or light surface, rounded hover pills, high-contrast text and arrows — for both the main menu and the **Add new...** submenu, replacing Windows' default blue selection highlight.
- Themes: **Dark**, **Light** and **System**. Dark is the default.
- Interface icons come from **[Lucide](https://lucide.dev)**; the optional entry-logo catalog comes from **[Simple Icons](https://simpleicons.org)** (CC0 1.0). **Inter** and **JetBrains Mono** fonts are bundled.

## Screenshots

| Authenticator — codes hidden by default | Authenticator — all codes revealed |
| --- | --- |
| ![Authenticator page with codes masked by default](docs/screenshots/auth.png) | ![Authenticator page with all codes revealed by the eye button](docs/screenshots/auth-visible.png) |
| **Hovering reveals one code** | **Add account** |
| ![Hovering an auth card reveals only that code](docs/screenshots/auth-hover.png) | ![Add authenticator window](docs/screenshots/add-account.png) |
| **QR code** | **Lock screen — one hint after a wrong attempt** |
| ![Account QR code window](docs/screenshots/qr-code.png) | ![Lock screen after one wrong password showing one hint](docs/screenshots/lock.png) |
| **Lock screen — all three hints** | **5-second delete confirmation** |
| ![Lock screen after three wrong passwords showing all three hints](docs/screenshots/lock-hints.png) | ![Delete confirmation dialog counting down before Yes is enabled](docs/screenshots/delete-confirm.png) |
| **Passwords (hidden by default)** | **Passwords (revealed)** |
| ![Passwords page with masked passwords](docs/screenshots/passwords.png) | ![Passwords page with one password revealed](docs/screenshots/passwords-revealed.png) |
| **Add password and generator** | **Import review with duplicate detection** |
| ![Add password window with suggested password generator](docs/screenshots/add-password.png) | ![Import review window with shield-check tiles and duplicate badges](docs/screenshots/import-review.png) |
| **Import & export** | **Authenticator export formats** |
| ![Import and Export page](docs/screenshots/transfer.png) | ![Export authenticator formats](docs/screenshots/transfer-export.png) |
| **Password export** | **Settings — appearance and security** |
| ![Export passwords formats](docs/screenshots/transfer-passwords.png) | ![Settings page showing theme, auto-lock, clipboard and master password](docs/screenshots/settings.png) |
| **Settings — password hints** | **Settings — startup, tray and about** |
| ![Settings page showing the optional password hints fields and the plaintext storage note](docs/screenshots/settings-hints.png) | ![Settings page scrolled to startup, tray and about](docs/screenshots/settings-advanced.png) |
| **Settings — password prompts and excluded apps** | **Password-field prompt over another app (dark)** |
| ![Settings page showing password prompts enabled with an excluded app row](docs/screenshots/settings-prompts.png) | ![Dark non-activating password prompt card with masked saved logins over a sign-in page](docs/screenshots/prompt-dark.png) |
| **Password-field prompt (light)** | |
| ![Light non-activating password prompt card with masked saved logins over a sign-in page](docs/screenshots/prompt-light.png) | |
| **Tray menu** | **Tray menu — Add new submenu** |
| ![Dark tray context menu with Get code hovered](docs/screenshots/tray-menu.png) | ![Dark tray context menu with the Add new submenu open and Authenticator hovered](docs/screenshots/tray-submenu.png) |

## Download & install

Grab the latest build from the [**Releases page**](https://github.com/MRXXXGMRYT/Xuthenticator/releases/latest).

| Asset | What it is |
| --- | --- |
| `Xuthenticator-Setup-<version>.exe` | Recommended. Per-user installer — no administrator rights needed. |
| `Xuthenticator-<version>-portable.zip` | Portable build. Extract anywhere and run `Xuthenticator.exe`. |
| `Xuthenticator-<version>.exe` | Single-file portable build. Self-contained; extracts its runtime on first launch, which takes a few extra seconds once. |
| `SHA256SUMS.txt` | SHA-256 checksums for every asset. |

The installer:
- Installs into `%LOCALAPPDATA%\Programs\Xuthenticator` (you can choose another folder).
- Creates **Desktop** shortcuts and top-level **Start Menu** shortcuts (`Xuthenticator` and `Uninstall Xuthenticator`), so the app appears directly in the Windows Start Menu app list and search.
- Offers an optional **"Start Xuthenticator when I sign in to Windows"** task (equivalent to the *Launch at sign-in* switch in Settings).
- Registers a standard uninstaller in **Apps & features**. Uninstalling keeps your encrypted vault in `%LOCALAPPDATA%\Xuthenticator` so you never lose codes or passwords; delete that folder manually if you want to remove everything.

The app is self-contained — you do not need to install .NET separately.

**Verify a download** (PowerShell):

```powershell
Get-FileHash .\Xuthenticator-Setup-1.4.1.exe -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

**Run from source or portable:**

```powershell
Xuthenticator.exe --data-dir D:\MyVault
```

By default the vault lives in `%LOCALAPPDATA%\Xuthenticator`. `--data-dir <path>` or the `XUTHENTICATOR_DATA_DIR` environment variable points it elsewhere.

### System requirements
- Windows 10 (64-bit) or Windows 11.
- x64 processor.
- No internet connection required.

## First run

1. Launch Xuthenticator and choose a strong **master password**. It cannot be recovered — there is no backdoor and no password reset.
2. Add authenticator accounts with **Add account** (issuer/account name, secret key, or import from a QR code / Google Authenticator).
3. Optionally add logins on the **Passwords** page, or let the generator suggest one.
4. Optionally save recovery files or recovery text on the **Recovery** page, and one-time backup codes on the **Backup codes** page.
5. Optionally turn on **Offer saved passwords in other apps** in Settings to get a prompt next to password fields in other windows while the vault is unlocked; exclude any app you do not want prompts in.
6. Optionally turn on **Password hints** in Settings and save up to three short one-liners that the lock screen will reveal one at a time after wrong master-password attempts.
7. Turn on **Launch at sign-in** in Settings if you want codes a click away from the tray after you log in to Windows.

## Vault data

Everything sensitive is stored in a single encrypted file:

| File | Purpose |
| --- | --- |
| `%LOCALAPPDATA%\Xuthenticator\vault.xvault` | Encrypted vault (authenticator accounts, passwords, recovery entries and backup codes). |
| `%LOCALAPPDATA%\Xuthenticator\vault.xvault.bak` | Previous encrypted vault snapshot for crash/corruption recovery. |
| `%LOCALAPPDATA%\Xuthenticator\settings.json` | Preferences: theme, auto-lock minutes, clipboard seconds, tray behaviour, automatic updates on/off, password-prompt on/off and excluded app names (normalized process names only), and — only if you enable them — up to three password hints stored **in plain text** so the lock screen can show them before unlocking. |

The vault file format (`xuthenticator-vault`) and encrypted backup format (`xuthenticator-backup`) are JSON envelopes:

```json
{
  "format": "xuthenticator-vault",
  "version": 1,
  "kdf": { "algorithm": "argon2id", "memoryKiB": 65536, "iterations": 3, "parallelism": 2, "salt": "<base64>" },
  "cipher": { "algorithm": "AES-256-GCM", "nonce": "<base64>", "tag": "<base64>", "ciphertext": "<base64>" }
}
```

Encryption keys derive from your master password (or a backup password for `.xbackup` files) using Argon2id and are zeroed from memory after use. Plaintext exports (Google Authenticator QR PNGs, JSON, `otpauth://` lists, password CSV/JSON) are **not encrypted** — the export page warns you; delete those files when you are done. Optional password hints are also stored unencrypted in `settings.json`; do not put your master password in a hint. Excluded app names for password prompts are stored unencrypted in `settings.json` as preferences; no app usage history is kept.

## Build from source

**Prerequisites:** [.NET SDK 11](https://dotnet.microsoft.com/download) and Windows x64. [Inno Setup 6.7.3](https://jrsoftware.org/isdl.php) is only needed to compile the installer.

```powershell
# Restore, build and test
dotnet build Xuthenticator.slnx -c Release
dotnet test tests/Xuthenticator.Core.Tests/Xuthenticator.Core.Tests.csproj -c Release

# Run the app
dotnet run --project src/Xuthenticator.App -c Release

# Build portable + installer + checksums into artifacts\v<version>\
powershell -ExecutionPolicy Bypass -File build/build-release.ps1 -Version 1.4.1

# Build the isolated test flavor (XuthenticatorTest) into artifacts\test\
powershell -ExecutionPolicy Bypass -File build/build-test.ps1
```

The release script publishes a self-contained `win-x64` folder build, a single-file portable exe and a portable zip, compiles the Inno Setup installer if `ISCC.exe` is found (override the path with `-IsccPath`), and writes `SHA256SUMS.txt`. CI runs the build and tests on every push and pull request; pushing a `v*` tag runs the same steps on GitHub Actions and attaches the artifacts to a GitHub Release.

**Test build vs. actual build:** the test flavor is fully isolated so you can keep both installed/running at once:

| | Actual build | Test build |
| --- | --- | --- |
| Executable | `Xuthenticator.exe` | `XuthenticatorTest.exe` |
| Default data folder | `%LOCALAPPDATA%\Xuthenticator` | `%LOCALAPPDATA%\XuthenticatorTest` |
| Data-dir env override | `XUTHENTICATOR_DATA_DIR` | `XUTHENTICATOR_TEST_DATA_DIR` |
| Launch-at-sign-in value | `HKCU\...\Run\Xuthenticator` | `HKCU\...\Run\XuthenticatorTest` |
| Single-instance mutex | `Xuthenticator.SingleInstance` | `Xuthenticator.Test.SingleInstance` |

`build\build-test.ps1` publishes the test flavor to `artifacts\test` as a folder build, a single-file portable exe and a portable zip. Debug builds default to the test flavor; Release builds default to the actual app. Pass `-p:TestBuild=true` to force the test flavor or `-p:TestBuild=false` to force the actual flavor.

## Project structure

```
Xuthenticator.slnx
src/
  Xuthenticator.Core/            UI-independent core library (net11.0-windows)
    Security/                    VaultCrypto (Argon2id + AES-256-GCM), VaultService, PasswordGenerator
    Otp/                         TOTP/HOTP engine, Base32, otpauth URI + Google migration codecs, validation
    Qr/                          QR generation and decoding (QRCoder, ZXing.Net)
    ImportExport/                Import service and export models (URIs, JSON, CSV, recovery, backup codes, backups, QR images)
    Models/                      AuthEntry, PasswordEntry, RecoveryEntry, BackupCodeEntry, VaultData
    Icons/                       IconValue format + IconCatalog built-in service logos (Simple Icons)
    Updates/                     GitHub release manifest, installer asset and SHA-256 checksum parsing
    Services/                    QR image URL fetcher, recovery content extraction, backup code parsing, password-prompt matcher
  Xuthenticator.App/             WPF desktop app (net11.0-windows)
    Views/                       MainWindow, onboarding, lock, shell, pages, dialogs, icon picker and password prompt cards
    ViewModels/                  Shell, settings and password-prompt row view models
    Controls/                    Lucide icon control, EntryIcon tile renderer, insertion marker, embedded icon geometry
    Theme/                       Dark/Light resource dictionaries and control styles
    Services/                    Tray, clipboard, startup, settings, theme, paths, export, icon image processing, password-field prompt, SendInput fill, updates
    Assets/                      App icon and embedded Inter / JetBrains Mono fonts
tests/
  Xuthenticator.Core.Tests/      xUnit test suite (crypto, OTP, URIs, migration, import/export, prompt ranking, icons, update manifests)
installer/
  Xuthenticator.iss              Inno Setup script
build/
  build-release.ps1              Reproducible release packaging script (actual build)
  build-test.ps1                 Isolated test-flavor packaging script (XuthenticatorTest)
docs/screenshots/                Screenshots used in this README
.github/workflows/               CI and release workflows
```

## Tests

```powershell
dotnet test tests/Xuthenticator.Core.Tests/Xuthenticator.Core.Tests.csproj -c Release
```

The suite covers vault encryption/decryption, tamper detection, wrong-password handling, backup recovery rules, key derivation parameters, TOTP/HOTP generation against RFC test vectors, Base32, `otpauth://` parsing and formatting, Google Authenticator migration protobuf encoding/decoding (including the 10-account chunking limit), QR encoding, password generator policy, import parsing (paste, files, JSON, backups, QR images), duplicate detection, export contents, recovery content extraction and storage, backup code parsing/validation/removal, recovery and backup code export/import, entry icon format/catalog validation, update manifest/checksum parsing and password-prompt matching/ranking.

## License

[MIT](LICENSE) © Xuthenticator contributors.

Third-party components (Lucide icons, Simple Icons logos, Inter and JetBrains Mono fonts, Konscious Argon2, PdfPig, QRCoder, ZXing.Net, .NET) are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
