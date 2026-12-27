# بررسی‌های این بسته — 1.2.4

## Build

- `dotnet build Pezhvak.slnx -c Release`: **0 warning / 0 error**.

## SelfTest

- `dotnet run --project tools/Pezhvak.SelfTest/Pezhvak.SelfTest.csproj -c Release`: **159 passed / 0 failed**.
- موارد پوشش داده‌شده: predicate تایپ/Backspace/Space/Enter/keypad، filter modifier left/right/generic Ctrl/Alt/Win، ترکیب دو طرف، release-one-while-other-held، `LLKHF_ALTDOWN`، Win+1/2، Alt+Tab، A/Shift/digits/punctuation، focus/layout snapshot tests، mixer idle/full read، audio imports/custom sounds.

## تست ویندوزی/رفتاری (نیمه‌اتمیک)

- نسخهٔ 1.2.4 نصب per-user شد و با ارسال کلیدهای Win32 از PowerShell تست شد:
  - `Ctrl+W`، `Ctrl+T`، `Alt+F`، `Win+1`: بدون رویداد `typing` تازه.
  - تایپ `a`: یک رویداد `typing` فارسی و پخش درست.
  - بدون `language-change` اضافی.
- این تست با `keybd_event`/Win32 است، نه کیبورد واقعی کاربر. یعنی:
  - trace/کلید واقعی برای AltGr، Win+Alt/Shift و ترکیب‌های Alt+Tab/Win+Tab هنوز نهایی نیست.
  - تست دستگاه صوتی/تأخیر واقعی/Defender/SmartScreen/آیکون Tray در این محیط کامل اجرا نشده است.
- برای تأیید نهایی، نسخهٔ نصب‌شده را روی Windows با کلید واقعی و چند اپ (Notepad/Explorer/Chrome) تست کنید؛ لاگ محلی و نسخه/برنامه را با سازنده/share کنید.

## محدودیت‌های مستند

- تأخیر صوتی به سخت‌افزار/درایور/دستگاه خروجی بستگی دارد.
- پشتیبانی codec/فرمت به Windows/codec وابسته است.
- فقط Windows 10/11 x64.
- این بسته telemetry/ابزار ابری ندارد؛ تست شبکه/سرور هم در دسترس نیست.
