# ساخت/انتشار (برای توسعه‌دهنده)

دستورها را از ریشهٔ مخزن اجرا کنید. فایل‌های صوتی در `assets/sounds/` هستند و هنگام ساخت کنار فایل اجرایی کپی می‌شوند.

## پیش‌نیازها

- Windows x64
- .NET SDK 10 (پروژه‌ها `net10.0-windows`)
- Inno Setup 6 برای ساخت نصب‌کننده (اختیاری برای ساخت سورس)
- برای restore/build: اینترنت یا نسخهٔ بستهٔ NuGet

## Build

```powershell
dotnet build Pezhvak.slnx -c Release
```

## SelfTest

```powershell
dotnet run --project tools/Pezhvak.SelfTest/Pezhvak.SelfTest.csproj -c Release
```

تست‌های Playback دستگاه صوتی روی Windows اجرا می‌شوند؛ در Linux برخی تست‌های وابسته به دستگاه با `SKIP` هستند. برای نسخهٔ نهایی، build/test را روی Windows و با دستگاه صوتی واقعی اجرا کنید.

## Publish (self-contained، non-single-file)

```powershell
dotnet publish src/Pezhvak.App/Pezhvak.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o release/publish
```

برای انتشار، پوشهٔ خروجی را از نو بسازید و تمام فایل‌های آن را کنار هم نگه دارید. نصب‌کننده از همین پوشه ساخته می‌شود.

## نصب‌کننده

Inno Setup 6 را نصب کنید. مسیر معمول:

```powershell
& "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe" "tools/installer/install.iss"
```

نصب‌کنندهٔ خروجی در `release/Pezhvak-Setup-x64.exe` ساخته می‌شود. این فایل نهایی را در GitHub Releases به‌عنوان asset بارگذاری کنید (نه در Git؛ باینری ۵۴ مگابایتی و build outputs را در مخزن سورس نهایی نکنید).

## مخزن سورس و .gitignore

- `bin/`, `obj/`, `publish-new/`, `release/publish/` و خروجی‌های build نباید کامیت شوند.
- نصب‌کنندهٔ نهایی/asset های باینری در Releases است؛ اگر فایل باینری در مخزن باشد، ممکن است repo را بزرگ/تکراری کند.
- فایل‌های حساس/رمز/توکن/لاگ/دادهٔ کاربری نباید در Git باشند.

## نسخه

نسخه در `src/Pezhvak.App/Pezhvak.App.csproj` و `tools/installer/install.iss` یکسان باشد. برای 2.0.1 هر دو 2.0.1 هستند.
قبل از بسته‌بندی وجود هر ۱۳ فایل WAV از جمله `Copy.wav` و `Paste.wav` را در خروجی بررسی کنید.
تم‌ها و نمایش متحرک جزو منابع WPF هستند؛ به دانلود فونت، ویدئو یا کتابخانهٔ نمایش خارجی نیاز نیست. شمارهٔ کنار منو از نسخهٔ اسمبلی گرفته می‌شود.

برای بررسی نصب تازه، از حساب آزمایشی بدون `settings.json` استفاده کنید. پیش از اولین اجرای برنامه، مقصد `Pezhvak.lnk` را در `shell:startup` بررسی کنید. سپس اجرای خودکار را در «رفتار» خاموش کنید و پس از ارتقا مطمئن شوید میان‌بر دوباره ساخته نشده است. مقدار SHA-256 فایل نصب نهایی را در `docs/SHA256SUMS.txt` به‌روز کنید.