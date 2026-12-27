# پژواک / Pezhvak

‏‫Pezhvak یک ابزار محلی ویندوز است که صدای اختصاصی هر چیدمان/زبان صفحه‌کلید را پخش می‌کند. رابط فارسی و راست‌به‌چپ دارد و برای کاربران فارسی‌زبان ساخته شده است.

- نام فارسی رابط: **پژواک**
- نام لاتین فایل/محصول: **Pezhvak**
- نسخهٔ این بسته: **1.2.4**
- پلتفرم: **Windows 10/11، ۶۴ بیتی**
- لایسنس: **MIT** (آزاد برای استفاده، تغییر و توزیع، تجاری و غیرتجاری؛ بدون ضمانت)

> این مخزن سورس باز است. نصب‌کنندهٔ نسخهٔ نهایی در **Releases** قرار دارد. برای راهنمای کاربر به `docs/USER-GUIDE-fa.md` و برای حریم خصوصی/امنیت به `docs/PRIVACY-fa.md` و `SECURITY.md` مراجعه کنید.

## نصب (از Releases)

1. به صفحهٔ **[Releases](releases/latest)** بروید.
2. فایل **`Pezhvak-Setup-x64.exe`** را دانلود کنید.
3. فایل **`SHA256SUMS.txt`** را هم دانلود کنید و هش فایل را با آن مقایسه کنید.
4. نصب‌کننده را اجرا کنید. نصب **per-user** است و Administrator لازم نیست.
5. از Start Menu/Desktop یا System Tray برنامه را باز کنید. بستن پنجره به‌صورت پیش‌فرض برنامه را در Tray نگه می‌دارد؛ برای خروج کامل از Tray → «خروج» استفاده کنید.


## اولین اجرا

1. هر دو detector را در Home روشن بگذارید؛ می‌توانید فقط یکی را انتخاب کنید.
2. صدای پیش‌فرض هر زبان را ببینید و اگر لازم بود صدای شخصی اضافه/تغییر دهید.
3. در «چیدمان‌ها» mapping هر HKL به پروفایل زبان را چک کنید. چیدمان ناشناخته یا بی‌صدا بی‌صدا می‌ماند تا صدای اشتباه پخش نشود.
4. «پخش نمونهٔ صدا» را بزنید؛ preview مستقل از background detection است.
5. حجم صدا را تنظیم کنید؛ اگر نمی‌بینید چیزی، دستگاه خروجی و Volume ویندوز را بررسی کنید.

## محدودیت‌های مشخص

- فقط ویندوز ۱۰/۱۱ ۶۴ بیتی پشتیبانی می‌شود.
- تأخیر صوتی به سخت‌افزار/درایور/دستگاه خروجی بستگی دارد؛ این برنامه تأخیر داخلی را کم می‌کند اما تضمین تأخیر مطلق در همهٔ سخت‌افزارها نیست.
- پشتیبانی فرمت/کدک صوتی به نسخهٔ Windows و codecs نصب‌شده بستگی دارد؛ فایل unsupported/خراب با خطا رد می‌شود.
- Pezhvak یک Text Expander/تایپ‌ر است؛ متن تایپ‌شده را نمینویسد/تزریق نمی‌کند.
- همگام‌سازی ابری، نسخهٔ موبایل/لینوکس و پشتیبانی از نصب Administrator در این نسخه نیست.
- تست رسمی روی کیبورد واقعی/AltGr/ترکیب‌های Win+Alt/Shift و دستگاه صوتی در این مخزن به‌عنوان محدودیت مستند شده است؛ برای تست کامل از `docs/VERIFICATION.md` استفاده کنید.

## ساخت از سورس (برای توسعه‌دهنده)

- Windows x64 و .NET SDK 10 (پروژه `net10.0-windows`) لازم است.
- Build: `dotnet build Pezhvak.slnx -c Release`
- SelfTest: `dotnet run --project tools/Pezhvak.SelfTest/Pezhvak.SelfTest.csproj -c Release`
- Publish self-contained/non-single-file:
  `dotnet publish src/Pezhvak.App/Pezhvak.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o release/publish`
- نصب‌کننده با Inno Setup 7: `ISCC.exe tools/installer/install.iss` (مسیر ISCC بر اساس نصب شما ممکن است متفاوت باشد).
- خروجی‌های build (`bin/obj`) و `release/publish` را در Git کامیت نکنید؛ نصب‌کنندهٔ نهایی در GitHub Releases قرار می‌گیرد. جزئیات: `BUILD.md`.

## لایسنس

این پروژه تحت **MIT License** است. نسخهٔ کامل در `LICENSE` است. استفاده/تغییر/توزیع تجاری و غیرتجاری مجاز است، به‌شرط حفظ مقرر حقوقی؛ بدون ضمانت.

## خلاصهٔ انگلیسی

Pezhvak is a local Windows app that plays a selected sound per keyboard layout/language, with optional typing sounds. It has a Persian RTL UI, custom sounds in several formats, independent language/typing controls, low-latency audio output, and no built-in telemetry/network/account features. Download the final installer from **Releases**; the source is here. See `docs/USER-GUIDE-fa.md`, `docs/PRIVACY-fa.md`, and `LICENSE`.
