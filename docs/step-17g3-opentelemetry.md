# مشاهده‌پذیری اختیاری API در 17G3

OpenTelemetry به‌صورت پیش‌فرض خاموش است. برای فعال‌سازی، `Telemetry__Enabled=true` را در فرایند API تنظیم کنید. برای ارسال، مبدأ Collector قابل‌دسترسی از همان فرایند را هم صریح تنظیم کنید. برای نمونه، `Telemetry__OtlpEndpoint=http://127.0.0.1:4318` به گیرندهٔ محلی OTLP از مسیرهای `/v1/traces` و `/v1/metrics` با HTTP/protobuf ارسال می‌کند. برای مقصد شبکه‌ای از مبدأ HTTPS استفاده کنید. مقدار تنظیم یک مبدأ با پورت اختیاری است. مسیر، query، fragment و اطلاعات کاربری در نشانی پذیرفته نمی‌شوند. این exporter برای Collector بدون هدر احراز هویت پیکربندی شده است. با مقدار خالی، هیچ exporter شبکه‌ای برای این pipeline ثبت نمی‌شود. فعال‌سازی کش مجوز، Redis و worker outbox همچنان به تنظیمات خودشان وابسته است.

## نمونه‌برداری و تعداد سری‌ها

- `Telemetry__TraceSampleRatio` احتمال ثبت یک trace ریشه بین صفر و یک است و مقدار پیش‌فرض `0.1` دارد. فرزندان از تصمیم نمونه‌برداری والد پیروی می‌کنند. بنابراین نسبت صفر، traceهای ریشهٔ این سرویس را حذف می‌کند و همچنان تصمیم والد ورودی نمونه‌برداری‌شده را می‌پذیرد. برای عیب‌یابی ایزوله می‌توان موقتاً نسبت یک را تنظیم کرد.
- metricها مستقل از نمونه‌برداری trace جمع می‌شوند. برای HTTP ورودی و خروجی، histogram مدت درخواست تنها با کد وضعیت HTTP گروه‌بندی می‌شود. سقف cardinality هر histogram برابر ۶۴ است و SDK سری‌های مازاد را در گروه overflow جمع می‌کند. exemplar غیرفعال است.
- metricهای `Infrastructure.PermissionCache` و `Infrastructure.Outbox` با شمارنده‌ها و histogramهای موجود و gaugeهای backlog و سن قدیمی‌ترین پیام ثبت می‌شوند. تنها ابعاد این دو meter مقدار ثابت `scope` برای شکست ابطال و مقدار enum فیلد `failure_code` برای شکست تحویل هستند.

## داده‌های ثبت‌شده

- spanهای HTTP نام ثابت و فقط کد وضعیت و متدهای شناخته‌شده دارند. شناسه‌های W3C والد و فرزند ارتباط درخواست‌ها را برقرار می‌کنند. دادهٔ متنی `tracestate` در span ارسالی حذف می‌شود. .NET 11 فعالیت و metricهای HTTP را در خود چارچوب تولید می‌کند. [ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/metrics/http) · [.NET HttpClient](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/distributed-tracing-builtin-activities)
- `sql.execute` بازهٔ گزارش‌شده توسط EF Core برای اجرای فرمان را در موفقیت، خطا یا لغو ثبت می‌کند. خواندن بعدی ردیف‌ها و بازکردن اتصال مستقل از این بازه‌اند. spanهای Redis محدودهٔ انتظار اتصال، lookup و publish کش مجوز و ابطال پس از commit را پوشش می‌دهند. ابطال دسته‌ای یک span دارد و span انتظار lookup در مهلت موجود کش پایان می‌یابد.
- pipeline از نشانی خام، route، هدر، متن استثنا، بدنه، payload، SQL، کلید Redis یا شناسهٔ کاربر و پیام به‌عنوان دادهٔ telemetry استفاده نمی‌کند. نام سرویس ثابت است و یک شناسهٔ تصادفی مشترک برای resource هر دو سیگنال در هر راه‌اندازی ساخته می‌شود تا replicaها در Collector قابل تفکیک باشند. OpenTelemetry فقط دو سیگنال trace و metric را صادر می‌کند. Console همان sink فعلی Serilog را با `TraceId` نمایش می‌دهد و sink اختیاری Elasticsearch آن را در `trace.id` می‌نویسد. نگهداری و دسترسی به لاگ‌های موجود تابع تنظیمات Serilog است.

## سربار، قطعی و بازگشت

هزینهٔ ثبت span با تعداد فرمان‌های EF، تلاش‌های Redis و نرخ sampling رشد می‌کند. SDK ارسال trace را دسته‌ای انجام می‌دهد و metricها را دوره‌ای می‌فرستد. timeout درخواست OTLP برابر دو ثانیه است. Collector قطعی می‌تواند باعث از دست رفتن دادهٔ مشاهده‌پذیری، کار پس‌زمینهٔ exporter و انتظار کوتاه برای flush هنگام توقف شود. startup و عملیات برنامه وابستگی به پاسخ Collector ندارند. سربار تحت بار تولید در این مرحله اندازه‌گیری نشده است.

برای توقف ارسال، `Telemetry__OtlpEndpoint` را پاک کنید و فرایند API را restart کنید. برای خاموش‌کردن جمع‌آوری، `Telemetry__Enabled=false` را تنظیم و فرایند را restart کنید. این تغییر به migration یا تغییر schema نیاز ندارد.

آزمون‌های `TelemetryTests` خروجی span و metric را با exporter درون‌حافظه‌ای بررسی می‌کنند و یک Collector دسترس‌ناپذیر را پوشش می‌دهند. اجرای کامل ایزوله با `pwsh -NoProfile -File tests/Run-PermissionCacheCluster.ps1`، بخش Redis Cluster را نیز اجرا می‌کند.
