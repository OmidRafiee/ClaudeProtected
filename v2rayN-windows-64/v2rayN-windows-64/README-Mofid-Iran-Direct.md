# Mofid + Iran Direct

## مسیر مستقیم TSETMC

در پروفایل فعال **Mofid + Iran Direct**، قاعدهٔ `domain:tsetmc.com` با خروجی `direct` باید بالاتر از قاعدهٔ عمومی `proxy` باشد. این قاعده `www`، `old` و `cdn` را هم پوشش می‌دهد. اگر قاعده از قبل در پروفایل است، همان را نگه دارید. [نمونهٔ قاعده](tsetmc-direct.json)

در **System Proxy Exceptions**، میزبان‌های زیر را به فهرست فعلی اضافه کنید. هر میزبان HTTP و HTTPS را پوشش می‌دهد.

```text
www.tsetmc.com;old.tsetmc.com;cdn.tsetmc.com
```

برای دستورهایی که از Claude Code اجرا می‌شوند، `tsetmc.com` را به فهرست جداشده با کامای `env.NO_PROXY` در تنظیمات همان کاربر اضافه کنید. [سورس اعمال تنظیمات در Setup](../../setup/Setup.ps1)

برای بررسی نتیجه، قیمت پایانی یا زنجیرهٔ آپشن را از `cdn.tsetmc.com` درخواست کنید. کشور IP یک سایت دیگر مسیر TSETMC را مشخص نمی‌کند.

## DNS خارجی روی پراکسی HTTP

وقتی سرور فعال v2rayN از نوع HTTP است، در قالب‌های DNS مربوط به sing-box فقط عضو `servers` با تگ `remote` را به DNS over HTTPS تغییر دهید. در [نمونهٔ DNS خارجی](sing-box-remote-doh.json)، مقدار `normal` برای قالب عادی موجود با ساختار قدیمی و `tun` برای قالب TUN با ساختار جدید است. قواعد DNS و resolverهای داخلی را در همان قالب نگه دارید. بعد از ذخیره، v2rayN را دوباره بارگذاری کنید و یک نام خارجی و یک نام داخلی را تست کنید.
