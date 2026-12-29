# Respond Changer

Aplikasi Windows untuk mengubah fungsi tombol keyboard dan mouse. Misalnya tombol samping mouse
(Back/Forward) dijadikan `Ctrl + C` / `Ctrl + V`, hanya di Excel, atau di semua aplikasi.

![Tampilan Respond Changer](docs/screenshot.jpg)

## Unduh

Ambil `RespondChanger.exe` dari halaman [Releases](../../releases/latest). Tidak perlu instal: simpan di
folder mana saja lalu klik dua kali. Butuh Windows 10/11 64-bit.

Kalau muncul "Windows protected your PC", klik **More info** → **Run anyway**
(aplikasi ini belum ditandatangani secara digital).

## Cara pakai

1. Jalankan `RespondChanger.exe`.
2. Pilih tab:
   - **Tombol → Shortcut** (tampilan awal): sekali tekan, shortcut dijalankan (mis. `Ctrl + C`).
   - **Ganti Tombol**: tombol asli berfungsi sebagai tombol lain. Tahan/lepasnya ikut terbawa.
3. Klik kolom kiri, tekan tombolnya. Klik kolom kanan, tekan tombol atau shortcut pengganti. Klik **Tambah**.

Contoh: tab *Tombol → Shortcut*, kiri tekan tombol samping mouse (**Mouse Back**), kanan tekan `Ctrl + C`.

- **Berlaku di**: pilih di aplikasi mana aturan jalan. "Semua Aplikasi", "Tidak Ada" (aturan disimpan tapi
  tidak jalan), atau centang aplikasi tertentu (bisa lebih dari satu, ada kolom cari). Aplikasi yang tidak
  ada di daftar bisa ditambah lewat "Pilih file .exe lain…".
  Satu tombol boleh punya fungsi berbeda per aplikasi; aturan untuk aplikasi tertentu didahulukan
  daripada aturan "Semua Aplikasi".
- Kolom di daftar aturan bisa diklik untuk diubah. Saklar di kiri menyalakan/mematikan satu aturan.
- **Ctrl + Alt + F12** menyalakan/mematikan semua aturan (tombol darurat).
- Menutup jendela tidak menghentikan aplikasi: ia tetap berjalan di system tray.
  Klik kanan ikon tray, pilih **Keluar** untuk benar-benar berhenti.
- **Export / Import**: simpan aturan ke file `.json` untuk dibagikan.
- Aturan tersimpan otomatis di `%APPDATA%\RespondChanger\config.json`.

## Keterbatasan

- Di aplikasi yang berjalan sebagai Administrator, aturan hanya berlaku jika Respond Changer juga
  dijalankan sebagai Administrator (tombol **Jalankan sebagai Admin**).
- Tombol mouse ke-6 dan seterusnya hanya terbaca bila software bawaan mouse mengubahnya jadi tombol
  keyboard (mis. F13). Setelah itu, F13 bisa diatur di sini.
- `Ctrl + Alt + Del` tidak bisa dikirim oleh aplikasi mana pun.
- Pilihan "Berlaku di" mengenali aplikasi dari file `.exe`-nya. Aplikasi Microsoft Store (mis. Kalkulator,
  Foto) belum bisa dipilih satu per satu.
- Game dengan anti-cheat bisa memblokir atau mencurigai input buatan.

## Build dari kode

Butuh .NET SDK 10.

```powershell
cd RespondChanger
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o ..\dist
```

## Struktur kode

- `Core/InputEngine.cs`: pembaca input (low-level hook), logika remap/shortcut, mode rekam, tombol darurat.
- `Core/InputSender.cs`: pengirim input pengganti (SendInput).
- `Core/InputId.cs`: daftar tombol dan namanya.
- `Core/Config.cs`: aturan, cakupan aplikasi ("Berlaku di"), dan penyimpanan JSON.
- `Core/ForegroundApp.cs`: mencari aplikasi yang sedang aktif.
- `UI/CaptureBox.cs`: kolom perekam tombol.
- `UI/AppScopePicker.xaml`: tombol "Berlaku di" beserta popup pilihan aplikasi.
- `UI/AppCatalog.cs`: daftar aplikasi terpasang beserta ikonnya.
- `MainWindow.xaml`: tampilan utama. `App.xaml.cs`: tray, satu instance, status ON/OFF.

---

Created by Ambaru Labs
