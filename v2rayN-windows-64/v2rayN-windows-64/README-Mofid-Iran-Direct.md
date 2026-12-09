# Mofid + Iran Direct

## مسیر مستقیم TSETMC

در پروفایل فعال **Mofid + Iran Direct**، قاعدهٔ `domain:tsetmc.com` با خروجی `direct` باید بالاتر از قاعدهٔ عمومی `proxy` باشد. این قاعده `www`، `old` و `cdn` را هم پوشش می‌دهد. اگر قاعده از قبل در پروفایل است، همان را نگه دارید. [نمونهٔ قاعده](tsetmc-direct.json)

در **System Proxy Exceptions**، میزبان‌های زیر را به فهرست فعلی اضافه کنید. هر میزبان HTTP و HTTPS را پوشش می‌دهد.

```text
www.tsetmc.com;old.tsetmc.com;cdn.tsetmc.com
```

برای دستورهایی که از Claude Code اجرا می‌شوند، `tsetmc.com` را به فهرست جداشده با کامای `env.NO_PROXY` در تنظیمات همان کاربر اضافه کنید. [سورس اعمال تنظیمات در Setup](../../setup/Setup.ps1)

برای بررسی نتیجه، قیمت پایانی یا زنجیرهٔ آپشن را از `cdn.tsetmc.com` درخواست کنید. کشور IP یک سایت دیگر مسیر TSETMC را مشخص نمی‌کند.
