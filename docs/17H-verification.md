# گزارش راستی‌آزمایی 17H

## ماتریس پوشش

| کاربرد | مسیر موفق | شکست و بازیابی | محیط و آزمون |
| --- | --- | --- | --- |
| قرارداد HTTP حساب و نسخهٔ API | مسیر نسخه‌دار و پارامتر `api-version`، پاسخ‌های v1 و v2 | نبود نسخه، ورودی نامعتبر، چالش احراز هویت و خطای محلی‌شده | `TestingApiFactory` با TestServer، ماک‌ها و SQLite در `AccountContractTests`، `ApiV2ContractTests` و `ProductionFailureMessageTests` |
| چرخهٔ حساب و نشست | ثبت، ورود، چرخش refresh token و تغییر رمز | نقش پیش‌فرض غایب، انقضا و لغو، حساب قفل یا غیرفعال، رقابت refresh و شکست خواندن مجوز | SQLite در `AccountLifecycleTests`، SQL Server و migration در `AccountPersistenceTests` و Redis واقعی برای دو حالت خواندن مجوز حساب |
| مخزن aggregate و `IUnitOfWork` | ساخت و تغییر کوپن، مشاهده از scope دیگر پس از ذخیره، انتشار رویداد پس از commit | عدم مشاهده قبل از ذخیره، شناسهٔ غایب، دادهٔ تاریخی نامعتبر، ویرایش هم‌زمان و لغو ذخیره همراه با retry و انتشار یک‌باره | SQL Server موقت در `DiscountCouponPersistenceTests` |
| projection با Mapster | خواندن کوپن تاریخی با یک فرمان سمت SQL Server، ستون‌های لازم و فیلتر پارامتری | عدم تطابق شناسه، لغو پیش از خواندن و نبود tracking | `DiscountCouponPersistenceTests.SummaryQueryProjectsHistoricalCouponInOneSqlCommand` با مشاهدهٔ فرمان تولیدشده توسط EF |
| طول عمرها در Scrutor و DI | مخزن scoped، summary reader از نوع transient، mapper از نوع scoped و پیکربندی Mapster مشترک | markerهای متعارض، قرارداد غایب یا مبهم و ثبت تکراری | میزبان واقعی برنامه با TestServer در `DiscountCouponPersistenceTests` و scan در `ServiceConventionTests` |
| راه‌اندازی، لاگ و تله‌متری | راه‌اندازی میزبان، ارسال ECS و OTLP به stub محلی، رابطهٔ spanهای HTTP و EF | تنظیم نامعتبر، Collector در دسترس نیست و حذف جزئیات حساس | `TestingApiFactory`، SQLite حافظه‌ای و Kestrel روی loopback در `HostStartupTests`، `ElasticsearchLoggingTests` و `TelemetryTests`. آزمون تله‌متری cache به Redis واقعی وصل می‌شود |
| invalidation مجوز Redis | تغییر claim پس از commit، ابطال در دو میزبان و حفظ cache گرم کاربر نامرتبط | rollback، رقابت refill، شکست عملیات ACL، انقضای TTL، قطعی Redis یا SQL و بازیابی | SQL Server و Redis مستقل در `PermissionCacheTests`، اسکریپت‌های Redis در `PermissionCacheScriptTests` و ACL یک primary در `PermissionCacheClusterTests` |
| atomicity در outbox | هم‌زمانی ذخیرهٔ تغییر کسب‌وکار و پیام، انتشار بعد از commit، ثبت receipt و اثر مصرف | شکست درج outbox، rollback، خطای constraint و بازیابی پس از رفع علت | SQL Server در `AccountPersistenceTests`، `ApplicationDbContextPersistenceTests` و `DiscountCouponPersistenceTests` |
| workerهای رقیب | claim دسته‌های مجزا و یک برنده برای یک ردیف، تحویل بدون تراکنش باز | انقضای lease، جلوگیری از تأیید مالک قبلی، ارسال دوباره بدون اثر تکراری، retry و dead-letter | SQL Server و workerهای مستقل در `OutboxDispatcherTests` |
| ارتقا از شِمای قبلی | درج پیام با مدل EF شِمای `AddTransactionalOutbox`، ارتقا به `AddOutboxDispatch` و تحویل همان پیام | حفظ تلاش قبلی و نوع خطا، ثبت یک receipt و یک اثر، حفظ پیام poison و receipt در زمان پاک‌سازی | SQL Server در `OutboxDispatcherTests.Upgrade_preserves_pending_rows_and_retention_keeps_poison_and_receipts` |

alias مربوط به `IUnitOfWork` همان `ApplicationDbContext` را در scope جاری برمی‌گرداند. ثبت پیکربندی Mapster به‌صورت singleton و mapper به‌صورت scoped انجام می‌شود. قراردادهای مخزن و خواندن summary از scan لایهٔ Infrastructure به‌دست می‌آیند. مستند ثبت‌ها در [راهنمای Scrutor](step-15b-scrutor-registration.md) آمده است.

## اجرا و گزارش‌ها

```powershell
dotnet build sample-ddd-template.sln -c Release
pwsh -NoProfile -File tests/Run-PermissionCacheCluster.ps1 -NoBuild
dotnet test tests/Api.IntegrationTests -c Release --no-build --filter 'Integration!=RealService'
```

فرمان سوم فقط تست‌های سریع API را با TestServer، ماک‌ها، SQLite و stubهای محلی انتخاب می‌کند. اجرای کامل در CI و runner محلی گزارش‌های `domain.trx`، `application.trx`، `integration-fast.trx`، `integration-services.trx` و `redis-cluster.trx` می‌سازد. CI فایل‌های موجود را در artifact با نام `release-test-results` بارگذاری می‌کند، حتی اگر تست‌ها شکست بخورند. runner نبود گزارش، مجموعهٔ خالی، شکست یا Skip را خطا محسوب می‌کند.

برای هر اجرا Docker پورت‌های آزاد loopback را تعیین می‌کند. پایگاه‌های داده و namespaceهای cache جدا هستند و رمزها در هر اجرا تولید می‌شوند. تست‌های قطعی و ACL فقط پس از بررسی شناسهٔ کانتینر و endpoint یا marker نودهای Redis اجرا می‌شوند. برچسب اجرا مبنای جمع‌آوری کانتینرها، volumeهای ناشناس و شبکه در `finally` است.

## نتایج دو اجرای کامل

| گزارش TRX | قبولی اجرای اول | قبولی اجرای دوم |
| --- | ---: | ---: |
| `domain.trx` | ۲۲۸ | ۲۲۸ |
| `application.trx` | ۱۶ | ۱۶ |
| `integration-fast.trx` | ۲۲۰ | ۲۲۰ |
| `integration-services.trx` | ۷۴ | ۷۴ |
| `redis-cluster.trx` | ۲ | ۲ |
| مجموع | ۵۴۰ | ۵۴۰ |

در هر دو اجرای کامل پس از اصلاح، تعداد شکست‌ها و Skipها صفر بود. هیچ کانتینر یا شبکه‌ای با برچسب این دو اجرا باقی نماند. Build کامل Release با SDK ‎.NET 11.0.101 روی Windows با ۴۸ هشدار و صفر خطا تمام شد. بررسی EF-only و `git diff --check` هم موفق بودند.

workflow برای Ubuntu تنظیم شده است. اجرای GitHub-hosted و پروفایل اختیاری `PERMISSION_17G2_PROFILE` در این مرحله انجام نشدند.

## آزمون شکست runner

- با حذف موقت endpoint کلاستر در فرایند فرزند، هر دو تست کلاستر Skip شدند و `dotnet test` با کد صفر برگشت. runner نتیجه را رد کرد، Redis مستقل را که برای این بررسی pause شده بود جمع کرد و متغیرهای محیطی فراخواننده را بازیابی کرد.
- با تزریق خطای راه‌اندازی SQL Server پس از ساخت شبکه، runner خطا داد و شبکهٔ همان اجرا جمع شد.
- اجرای اولیه ۵۳۴ قبولی و ۶ شکست داشت. Docker Desktop اطلاعات پورت کانتینر pauseشده را در مرحلهٔ بازیابی برنگرداند. بررسی endpoint به پیش از pause منتقل شد و unpause همچنان به تطبیق شناسه و برچسب مالکیت وابسته است.

## فایل‌های تغییرکرده

| مسیر | تغییر |
| --- | --- |
| `.github/workflows/release.yml`، `tests/Run-PermissionCacheCluster.ps1` | اجرای کامل CI، جداسازی سرویس‌ها، ثبت و کنترل TRX و پاک‌سازی منابع اجرا |
| `tests/Api.IntegrationTests/DiscountCouponPersistenceTests.cs` | طول عمر مخزن و آزمون لغو و تکرار ذخیره از طریق `IUnitOfWork` |
| `tests/Api.IntegrationTests/OutboxDispatcherTests.cs` | درج در شِمای قبلی و بررسی تحویل پیام پس از ارتقا |
| `tests/Api.IntegrationTests/PermissionCacheTests.cs`، `tests/Api.IntegrationTests/PermissionCacheClusterTests.cs`، `tests/Api.IntegrationTests/PermissionCacheProfile.cs` | پوشش cache کاربر نامرتبط و احراز مالکیت سرویس برای تزریق خطا |
| `tests/Api.IntegrationTests/RealServiceTest.cs`، `tests/Api.IntegrationTests/AccountLifecycleTests.cs`، `tests/Api.IntegrationTests/ApplicationDbContextPersistenceTests.cs`، `tests/Api.IntegrationTests/PermissionCacheScriptTests.cs` | علامت‌گذاری تست‌های وابسته به سرویس واقعی در زمان discovery |
| `README.md`، `docs/17H-verification.md` | فرمان‌ها، ماتریس پوشش و نتایج |
