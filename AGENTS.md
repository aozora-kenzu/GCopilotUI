# AGENTS.md — GCopilotUI Project Rules

File ini berisi spesifikasi dan aturan khusus untuk project **GCopilotUI** (melengkapi standar global `apps_build/AGENTS.md`).

## Tujuan & Lingkup Aplikasi

**GCopilotUI** adalah aplikasi desktop portable single-file Windows (`.exe`) untuk menjalankan, mengonfigurasi, dan mengelola **GitHub Copilot CLI** secara visual tanpa terminal melalui protokol resmi **Agent Client Protocol (ACP)** (`copilot --acp --stdio` dan mode opsional `--port`).

## Aturan Khusus GCopilotUI

- **Portabilitas Penuh (`data/` di sebelah `GCopilotUI.exe`):**
  - Seluruh biner portable (`data/bin/copilot.exe`), state CLI (`data/copilot-home/`), pengaturan (`data/settings.json`), kredensial terenkripsi (`data/secrets.dat`), state jendela (`data/window-state.json`), sesi percakapan (`data/sessions/`), gambar tempel (`data/pasted-images/`), dan log (`data/logs/`) wajib berada di folder `data/` di sebelah executable.
  - Setiap proses `copilot.exe` yang dijalankan wajib menerima variabel environment `COPILOT_HOME=<exe_dir>\data\copilot-home` dan `COPILOT_AUTO_UPDATE=false` agar tidak menulis ke `%AppData%` dan tidak melakukan auto-update diam-diam.
  - **Single-Instance (Named Mutex):** `SingleInstanceGuard` menggunakan *named mutex* unik berbasis lokasi folder portable; instance kedua memfokuskan instance aktif lalu keluar bersih, dan mutex dilepaskan lebih awal saat *Update & Restart* (dengan rollback `.bak` otomatis bila penimpaan `.exe` gagal).
  - **Override Notifikasi Desktop WinRT Toast:** Seluruh data, konfigurasi, cache, kredensial, dan log aplikasi tetap 100% portable di `data/` tanpa kunci Registry kustom maupun file konfigurasi di `%AppData%`. Pengecualian eksplisit diberikan untuk `WindowsNotificationService` yang menggunakan `CommunityToolkit.WinUI.Notifications` (WinRT Toast Notifications) agar notifikasi tampil di Windows Notification Center dengan logo `GCopilotUI` dan dapat diklik untuk memfokuskan jendela — registrasi AUMID / shortcut standar Windows untuk aplikasi *unpackaged* oleh pustaka tersebut diizinkan (dengan fallback aman ke audio WAV in-memory dan *taskbar flash* bila WinRT Toast tidak tersedia).
- **Startup Preflight Check Wajib:**
  - Saat aplikasi pertama kali dibuka, `StartupPreflightService` wajib memeriksa keberadaan biner `copilot.exe`, status autentikasi/login (OAuth pada `COPILOT_HOME`, Fine-Grained PAT, atau BYOK), serta ketersediaan PowerShell 7 (`pwsh`) secara asinkron tanpa memblokir UI.
  - Jika status `CliMissing` atau `AuthRequired`, tampilkan `SetupChecklistModal` (dan banner pengingat di tab *Chat* bila ditutup) dengan aksi 1-klik untuk instalasi portable atau login tanpa terminal.
- **Keamanan Kredensial & Privasi:**
  - Seluruh token (`GH_TOKEN` / Fine-Grained PAT) dan kunci API BYOK (`COPILOT_PROVIDER_*`) wajib dienkripsi lokal memakai **Windows DPAPI (`CurrentUser` scope)** melalui `DpapiSecretStore`.
  - Secret disuntikkan hanya melalui environment variable child process — **jangan pernah** menaruh token di argumen command-line, `settings.json`, atau log.
  - Seluruh output log UI, `stderr` ACP, dan file log wajib melewati `SecretMasker` sebelum ditampilkan atau ditulis ke disk.
- **Keamanan Unduhan Biner & Eksekusi Tool:**
  - Unduhan biner portable `copilot-win32-x64.zip` dari rilis resmi `github/copilot-cli` wajib diverifikasi dengan `SHA256SUMS.txt` sebelum diekstrak ke `data/bin/copilot.exe`.
  - Kebijakan persetujuan tool default (`session/request_permission`) adalah **Ask Every Time**; opsi *Read-Only Auto* dan *Auto-Approve* bersifat opt-in eksplisit dari pengguna.
  - Proses anak `copilot --acp` wajib dihentikan dengan bersih saat engine di-restart atau aplikasi ditutup.
- **Arsitektur & Pengujian:**
  - Seluruh layanan inti (parser ACP NDJSON, preflight check, binary manager, secret store, MCP config, session store) ditempatkan di `GCopilotUI.Core` di balik abstraksi interface agar dapat diuji secara deterministik lewat `GCopilotUI.Core.Tests` tanpa ketergantungan jaringan atau biner eksternal.
