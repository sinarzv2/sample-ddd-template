# الگوی معماری پاک و DDD برای .NET 11

این الگو یک API نسخه‌دار، مدل دامنه، زیرساخت EF Core و مجموعهٔ آزمایش‌های قابل اجرا فراهم می‌کند. [فهرست قابلیت‌ها و نقاط سفارشی‌سازی](docs/template-capabilities.md)

## نصب و تغییر نام

SDK مشخص‌شده در `global.json`، PowerShell 7.2 یا جدیدتر و Docker با کانتینرهای Linux را نصب کنید. از ریشهٔ مخزن الگو اجرا کنید.

```powershell
dotnet new install .
dotnet new ddd-clean --name Acme.Orders --output ../Acme.Orders
Set-Location ../Acme.Orders
dotnet restore Acme.Orders.sln -warnaserror -p:NuGetAudit=true -p:NuGetAuditMode=all
dotnet build Acme.Orders.sln -c Release --no-restore -warnaserror
```

گزینهٔ `--name` نام solution، شناسهٔ User Secrets و شناسه‌های متنی وابسته به نام الگو را تنظیم می‌کند. پروژه‌ها و فضای نام لایه‌ها مانند `Api` و `Domain` مستقل از نام solution هستند. اگر قرارداد تیم شما پیشوند فضای نام می‌خواهد، با refactoring در IDE تغییر دهید و ارجاع پروژه‌ها، `InternalsVisibleTo`، نام منابع جاسازی‌شده، migration snapshot و تست‌های معماری را بازبینی کنید. هنگام تغییر نام solution در پروژه‌ای که قبلاً ایجاد شده، نام آن را در گردش‌کار و اسکریپت تست نیز به‌روز کنید. برای حذف ثبت محلی الگو، مسیر نصب را به `dotnet new uninstall` بدهید.
[راهنمای الگوهای ‎.NET CLI](https://learn.microsoft.com/en-us/dotnet/core/tools/custom-templates)

## پیکربندی سرویس‌ها و Compose

`.env.example` را یک بار به `.env` کپی کنید. این فایل برای Compose است. رمزهای مستقل SQL Server و Redis را در فایل خصوصی وارد کنید. پس از پذیرش مجوز SQL Server Developer، مقدار `ACCEPT_EULA=Y` را بگذارید. برای logging و Grafana، به‌ترتیب `ELASTIC_PASSWORD` و `GRAFANA_ADMIN_PASSWORD` را تنظیم کنید. با وجود رمز واقعی، از `docker compose config --quiet` استفاده کنید.

مسیر پیش‌فرض Windows برای داده‌های Redis و سرویس‌های اختیاری `D:/Docker/SampleTemplate` است. زیردایرکتوری‌های مورد نیاز `redis`، `elasticsearch9`، `prometheus` و `grafana` را پیش از شروع سرویس مربوط بسازید و برای کاربر کانتینر دسترسی نوشتن بدهید. مسیر واقعی هر bind mount در `docker-compose.yml` مشخص است. SQL Server به‌طور مستقل از `SQLSERVER_DATA_DIR` استفاده می‌کند. در Windows یک دایرکتوری ext4 در توزیع WSL2 یکپارچه با Docker Desktop آماده کنید. نمونهٔ پیش‌فرض `\\wsl.localhost\SampleTemplate\srv\sampletemplate\sqlserver` است. در Linux یک مسیر مطلق روی ext4 یا XFS در اختیار Docker قرار دهید. به مسیر SQL Server دسترسی نوشتن برای UID/GID `10001` بدهید. برای نمونه، در توزیع WSL به‌عنوان root اجرا کنید.

```sh
install -d -m 770 -o 10001 -g 10001 /srv/sampletemplate/sqlserver
```

برای ساخت توزیع اختصاصی در Windows، یک rootfs سازگار Linux تهیه کنید و با `wsl --import SampleTemplate D:/Docker/SampleTemplate/wsl <rootfs.tar.gz> --version 2` آن را وارد کنید. سپس WSL integration را برای `SampleTemplate` در Docker Desktop فعال کنید. اگر از توزیع یا مسیر دیگری استفاده می‌کنید، UNC متناظر را در `SQLSERVER_DATA_DIR` قرار دهید.

برای اجرای چند پروژه روی یک ماشین، برای هرکدام `SAMPLE_DATA_ROOT`، `SQLSERVER_DATA_DIR`، نام Compose و نام پایگاه دادهٔ جدا تعیین کنید. در تمام فرمان‌های همان پروژه از `-p acme-orders` استفاده کنید یا `COMPOSE_PROJECT_NAME=acme-orders` را در `.env` بگذارید. پورت‌های میزبان را با `SQLSERVER_PORT`، `REDIS_PORT`، `ELASTICSEARCH_PORT`، `OTLP_HTTP_PORT`، `PROMETHEUS_PORT`، `JAEGER_PORT` و `GRAFANA_PORT` تغییر دهید و مقصدهای API را مطابق آن تنظیم کنید. پورت HTTP/HTTPS خود API را هم در پروفایل اجرا یا با `--urls` جدا کنید. برای پروژه‌های دارای Redis مشترک، `SiteSettings__RedisSettings__InstanceName` منحصربه‌فرد انتخاب کنید.

```powershell
docker compose config --quiet
docker compose up -d --wait --wait-timeout 240
docker compose ps
```

<a id="full-observability-with-jaeger"></a>
<a id="switch-modes-and-roll-back-observability"></a>

- پروفایل `logging`، Elasticsearch را اضافه می‌کند. برای فعال کردن sink، پس از آماده شدن سرویس `Logging__Elasticsearch__Enabled=true`، endpoint و اعتبارنامهٔ نویسنده را در تنظیمات API بگذارید.
- پروفایل `observability`، Collector، Prometheus، Jaeger و Grafana را می‌آورد. برای حالت کامل `SAMPLE_OBSERVABILITY_MODE=jaeger` را بگذارید. برای فعال‌سازی ارسال از API، `Telemetry__Enabled=true` و `Telemetry__OtlpEndpoint` را روی آدرس HTTP منتشرشدهٔ Collector تنظیم کنید.
- برای metrics بدون Jaeger، `SAMPLE_OBSERVABILITY_MODE=metrics` را تنظیم کنید و `docker compose --profile observability up -d --wait otel-collector prometheus` را اجرا کنید. برای داشبورد، `grafana` را به انتهای فرمان اضافه کنید. هنگام تغییر از حالت کامل، Jaeger را با `docker compose --profile observability stop jaeger` متوقف کنید.
- هر دو پروفایل را می‌توان با `docker compose --profile logging --profile observability up -d --wait` اجرا کرد. برای توقف همین پروژه از `docker compose --profile logging --profile observability down` استفاده کنید. فایل‌های bind mount باقی می‌مانند.

## تنظیم API و bootstrap

محیط API جدا از Compose است. در Development از User Secrets و در استقرار از secret store استفاده کنید. `ConnectionStrings__SqlServer` باید سرور، پورت، نام پایگاه و اعتبارنامهٔ هدف را مشخص کند. برای SQL توسعه با گواهی self-signed، اعتماد به گواهی را فقط در اتصال محلی تنظیم کنید. کلید امضا حداقل ۳۲ بایت UTF-8 و کلید رمزگذاری Base64 حاصل از دقیقاً ۱۶ بایت تصادفی مستقل می‌خواهد. نمونهٔ ساخت کلید در Development از طریق stdin:

```powershell
@{
    'SiteSettings:JwtSettings:SecretKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    'SiteSettings:JwtSettings:EncryptKey' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
} | ConvertTo-Json -Compress | dotnet user-secrets set --project src/Api
```

Issuer و Audience را برای محیط خود تنظیم کنید و کلیدها را بین replicaهای همان محیط مشترک نگه دارید. برای Redis، `SiteSettings__RedisSettings__IsEnabled=true`، `Connection` و `Password` متناظر با تنظیمات Compose را زیر همان مسیر پیکربندی وارد کنید. برای فرمان‌های محلی زیر، محیط Development و مقصد SQL توسعه را تنظیم کنید.

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project src/Api --no-launch-profile -- --migrate
if ($LASTEXITCODE) { throw 'Migration failed' }
dotnet run --project src/Api --no-launch-profile -- --bootstrap
if ($LASTEXITCODE) { throw 'Bootstrap failed' }
dotnet run --project src/Api
```

معادل استقرار، اجرای `dotnet Api.dll --migrate` و سپس `dotnet Api.dll --bootstrap` از خروجی publish است. bootstrap نقش‌ها را آماده می‌کند. اگر مدیر اولیه لازم است، با secret store مقادیر `BootstrapAdmin__Username`، `Password`، `Email`، `PhoneNumber`، `Gender`، `FirstName`، `LastName` و `BirthDate` را زیر همین پیشوند تزریق کنید و فرمان `--bootstrap-admin` را اجرا کنید. `Gender` مقدار ۰ یا ۱ و تاریخ قالب `yyyy-MM-dd` دارد. پس از ایجاد حساب، تنظیمات موقت را از job بردارید.

برای endpointهای نسخه‌دار از `/api/v1/…`، `/api/v2/…` یا `?api-version=2` در مسیر بدون segment نسخه استفاده کنید. نبود هر دو ورودی نسخه، پاسخ HTTP 400 با `FluentResult` و پیام فارسی `Errors.ApiVersionRequired` تولید می‌کند.

<a id="release-coverage"></a>

## آزمون و CI

`Domain.Tests` قواعد دامنه و SharedKernel را می‌سنجد. `Application.Tests` پوشش handlerها و اعتبارسنجی را فراهم می‌کند. `Infrastructure.IntegrationTests` ماندگاری، outbox و Redis Cluster را پوشش می‌دهد. `Api.IntegrationTests` قرارداد HTTP، startup و جریان‌های API را می‌سنجد. `Api.EndToEndTests` با باینری publish و سرویس واقعی اجرا می‌شود. `Architecture.Tests` وابستگی لایه‌ها، قرارداد ثبت سرویس، منابع فارسی و قواعد منبع را کنترل می‌کند.

```powershell
pwsh -File tests/Test-ComposeConfiguration.ps1 -PrometheusRules
pwsh -File tests/Test-MigrationModel.ps1
pwsh -File tests/Run-PermissionCacheCluster.ps1 -NoBuild
```

اسکریپت Release با پورت‌های موقت loopback، SQL Server و Redis ایزوله ایجاد می‌کند. گزارش هر گروه باید تعداد مورد انتظار را بدون skip یا خطا داشته باشد. همراه تغییر عمدی تعداد تست‌ها، مقدار `ExpectedCount` گروه مربوط را در اسکریپت بازبینی کنید. حد پوشش خط به‌ازای اسمبلی Domain برابر ۹۰٪، Application برابر ۸۵٪ و SharedKernel برابر ۸۰٪ است. CI آزمون‌های کامل را برای مخزن الگو و نمونهٔ تولیدشده تکرار می‌کند. نمونهٔ تولیدشده نیز گردش‌کار Release، فایل‌های observability و راهنمای outbox را دریافت می‌کند. برای smoke test باینری منتشرشده، اسکریپت را با `-EndToEndOnly` اجرا کنید.

## ارتقا و بازگشت

پیش از ارتقا نسخهٔ SDK، بسته‌ها، ایمیج‌ها و migrationهای اعمال‌شده را ثبت کنید. از SQL و مسیرهای دادهٔ سرویس‌های فعال نسخهٔ پشتیبان قابل بازیابی بگیرید. ارتقا و بازیابی را روی دادهٔ موقت تمرین کنید. پس از بررسی snapshot، migration را به‌صورت job اجرا کنید و سپس replicaها را بالا بیاورید. نصب نسخهٔ جدید الگو، پروژهٔ قبلی را تغییر نمی‌دهد. تغییرات موردنیاز را در یک پروژهٔ تازه تولید و با پروژهٔ خود مقایسه کنید.

بازگرداندن باینری API، schema، پیام‌های outbox، نقش‌ها، حساب‌ها و دادهٔ Compose را به وضعیت قبل برنمی‌گرداند. پیش از rollback سازگاری باینری قبلی و schema جاری را بررسی کنید. اگر schema ناسازگار است، API و worker را متوقف کنید و از مهاجرت معکوسِ آزموده یا backup سازگار با نسخهٔ قبلی استفاده کنید. مهاجرت معکوس refresh session ورود مجدد می‌خواهد. بازگرداندن schema مربوط به outbox ممکن است پیام‌ها، رسیدها و اثر ثبت‌شدهٔ مصرف‌کننده را از بین ببرد. دادهٔ Grafana و Elasticsearch را با نسخهٔ ایمیجی که آن را نوشته سازگار نگه دارید. [راهنمای outbox](docs/step-17f-outbox-dispatch.md) · [راهنمای عملیاتی کش مجوز](docs/step-17g-permission-outbox.md)
