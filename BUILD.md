# ساخت/انتشار (برای توسعه‌دهنده)

## پیش‌نیازها

- Windows x64
- .NET SDK 10 (پروژه‌ها `net10.0-windows`)
- Inno Setup 7 برای ساخت نصب‌کننده (اختیاری برای ساخت سورس)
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

این مسیر اجراکننده و runtime را جدا منتشر می‌کند. نسخهٔ single-file در این بسته پیش‌فرض/توصیه‌شده نیست؛ اگر نیاز شد، از اسکریپت `tools/installer/install-single-file.iss`/تنظیمات پروژه استفاده کنید و asset را جداگانه بسازید.

## نصب‌کننده

Inno Setup 7 را نصب کنید. مسیر معمول:

```powershell
& "${env:LOCALAPPDATA}\Programs\Inno Setup 7\ISCC.exe" "tools/installer/install.iss"
```

نصب‌کنندهٔ خروجی در `release/Pezhvak-Setup-x64.exe` ساخته می‌شود. این فایل نهایی را در GitHub Releases به‌عنوان asset بارگذاری کنید (نه در Git؛ باینری ۵۴ مگابایتی و build outputs را در مخزن سورس نهایی نکنید).

## مخزن سورس و .gitignore

- `bin/`, `obj/`, `publish-new/`, `release/publish/` و خروجی‌های build نباید کامیت شوند.
- نصب‌کنندهٔ نهایی/asset های باینری در Releases است؛ اگر فایل باینری در مخزن باشد، ممکن است repo را بزرگ/تکراری کند.
- فایل‌های حساس/رمز/توکن/لاگ/دادهٔ کاربری نباید در Git باشند.

## نسخه

نسخه در `src/Pezhvak.App/Pezhvak.App.csproj` و `tools/installer/install.iss` یکسان باشد. برای 1.2.4 هر دو 1.2.4 هستند.
