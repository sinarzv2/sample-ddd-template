# گزارش بررسی 17G6A

وضعیت مرحله باز است. ادغام Compose و پین Grafana انجام شده‌اند. افزونهٔ Jaeger همراه Grafana هنوز جست‌وجو بر اساس سرویس را روی Jaeger 2.23.0 کامل نمی‌کند. مبنای مقایسهٔ Compose، نسخهٔ `ffa63c8` است. [گزارش تاریخی 17G5A و 17G6](17G5A-17G6-verification.md)

## ترکیب مؤثر پیش از ادغام

خروجی `docker compose config --format json` با مسیرها و مقادیر موقت بررسی شد. جدول فقط فیلدهای سرویس، شبکه، پورت، mount و وابستگی را ثبت می‌کند. تمام پورت‌های منتشرشده روی `127.0.0.1` بودند. فهرست سرویس‌های هر ردیف حاصل فعال‌کردن پروفایل و در صورت نیاز ترکیب فایل‌های آن حالت است. انتخاب صریح سرویس برای `up` فقط سرویس‌های درخواستی و وابستگی‌هایشان را راه می‌اندازد.

| حالت قبلی | سرویس‌های اضافه به SQL Server و Redis | وابستگی Compose |
| --- | --- | --- |
| پیش‌فرض | — | — |
| `logging` | Elasticsearch | — |
| `observability` با فایل پایه | Collector، Prometheus | — |
| فایل Jaeger | Collector، Prometheus، Jaeger | — |
| فایل Grafana | Collector، Prometheus، Grafana | Grafana ← Collector، Prometheus |
| هر سه فایل تکمیلی | Collector، Prometheus، Jaeger، Grafana | Grafana ← Collector، Prometheus، Jaeger |
| هر سه فایل تکمیلی + `logging` | Collector، Prometheus، Jaeger، Grafana، Elasticsearch | Grafana ← Collector، Prometheus، Jaeger |

| سرویس | پورت میزبان → کانتینر | شبکه | mount |
| --- | --- | --- | --- |
| SQL Server | 1433 → 1433 | `default` | `SQLSERVER_DATA_DIR → /var/opt/mssql`، خواندن و نوشتن |
| Redis | 6379 → 6379 | `default` | `SAMPLE_DATA_ROOT/redis → /data`، خواندن و نوشتن |
| Elasticsearch | 9200 → 9200 | `default` | `SAMPLE_DATA_ROOT/elasticsearch9 → /usr/share/elasticsearch/data`، خواندن و نوشتن |
| Collector | 4318 → 4318 | `observability` | `observability/collector.yml → /etc/otelcol/collector.yml` و در حالت tracing، `observability/collector.jaeger.yml → /etc/otelcol/collector.jaeger.yml`، فقط خواندنی |
| Prometheus | 9090 → 9090 | `observability` | `observability/ → /etc/prometheus` فقط خواندنی، `SAMPLE_DATA_ROOT/prometheus → /prometheus` خواندن و نوشتن |
| Jaeger | 16686 → 16686 | `observability` | `observability/jaeger.yml → /etc/jaeger/jaeger.yml` فقط خواندنی، ذخیره‌سازی Trace در حافظه |
| Grafana | 3000 → 3000 | `observability` | `SAMPLE_DATA_ROOT/grafana → /var/lib/grafana` خواندن و نوشتن. فایل‌های provisioning و داشبورد فقط خواندنی بودند. |

مسیرهای mount فقط خواندنی Grafana از زیر `observability/grafana/` بودند.

| مبدأ | مقصد |
| --- | --- |
| `datasources/prometheus.yml` | `/etc/grafana/provisioning/datasources/prometheus.yml` |
| `dashboards.yml` | `/etc/grafana/provisioning/dashboards/sample-template.yml` |
| `dashboards/` | `/var/lib/grafana-dashboards` |
| `datasources/jaeger.yml` در حالت tracing | `/etc/grafana/provisioning/datasources/jaeger.yml` |

در فایل جدید، `observability` هر چهار سرویس خود را فعال می‌کند. `SAMPLE_OBSERVABILITY_MODE=metrics` همراه انتخاب صریح سرویس‌ها، Collector را با `nop` و Grafana را فقط با منبع Prometheus راه می‌اندازد. وابستگی‌های Grafana به Collector و Prometheus باقی مانده‌اند تا انتخاب Grafana بدون Jaeger ممکن باشد. شبکه‌ها، مسیرهای دائمی، تنظیم ۱۵ روز و ۲ گیگابایت Prometheus و سقف ۱۰٬۰۰۰ رهگیری Jaeger حفظ شده‌اند. [فرمان‌های تغییر حالت و بازگشت](../README.md#switch-modes-and-roll-back-observability)

## سازگاری Grafana و Jaeger

برچسب `13.4.1` و digest زیر در Docker Hub و ایمیج محلی تطبیق داده شدند. API سلامت Grafana نسخهٔ در حال اجرا را `13.4.1` گزارش کرد. افزونهٔ همراه بسته نسخهٔ `13.0.9` است. [برچسب Grafana در Docker Hub](https://hub.docker.com/r/grafana/grafana/tags?name=13.4.1)

```text
grafana/grafana:13.4.1@sha256:5733544633c2af3000acf7cb689848aaa9a87f8562d15e3f27b3f0f1341263a7
```

مشکل با ترکیب قبلی Compose و تغییر موقت فقط ایمیج Grafana بازتولید شد. یک درخواست واقعی `POST /api/v1/account/login` به API ویندوز روی SQL آزمایشی با ۴۰۰ پاسخ گرفت. Trace با `traceparent` مشخص از Collector به Jaeger رسید. بازیابی از Grafana با TraceID همان شناسه، span سرور HTTP و `sql.execute` را برگرداند. در نتیجهٔ Jaeger، شناسهٔ والد SQL دقیقاً با شناسهٔ span سرور HTTP برابر بود.

برای ثبت درخواست واقعی افزونه، یک منبع دادهٔ موقت به یک پراکسی عبوری در آزمایشگاه اشاره کرد. پراکسی فقط روش، مسیر و کد پاسخ Jaeger را ثبت کرد و پاسخ را بدون تغییر بازگرداند. نتایج از API واقعی Grafana به دست آمدند.

| بررسی | مسیر خروجی افزونه در حالت عادی | پاسخ Grafana / Jaeger | مسیر با `jaegerEnableGrpcEndpoint` | پاسخ Grafana / Jaeger |
| --- | --- | --- | --- | --- |
| سلامت منبع | `GET /api/services` | 400 / 404 | `GET /api/v3/services` | 200، OK / 200 |
| فهرست سرویس | `GET /api/services` | 500 / 404 | `GET /api/v3/services` | 200، شامل `sample-ddd-template` / 200 |
| عملیات سرویس | `GET /api/services/sample-ddd-template/operations` | 500 / 404 | `GET /api/v3/operations?service=sample-ddd-template` | 200، شامل `HTTP server` و `sql.execute` / 200 |
| جست‌وجو بر اساس سرویس | `GET /api/traces?service=…&start=…&end=…&limit=20` | 400 / 404 | همان مسیر | 400 / 404 |
| بازیابی TraceID | `GET /api/traces/<id>` | 200 / 200 | `GET /api/v3/traces/<id>` | 200 / 200 |

درخواست مستقیم `GET /api/v3/traces` با `query.service_name`، `query.start_time_min` و `query.start_time_max` پاسخ ۲۰۰ داد و Trace درخواست شناخته‌شده را برگرداند. Jaeger 2.23.0 مسیرهای قدیمی فهرست سرویس، عملیات و جست‌وجو را ثبت نمی‌کند، اما هنوز مسیر قدیمی TraceID را دارد. گزینهٔ آزمایشی Grafana داده‌ها را از HTTP API v3 می‌خواند. در کد افزونه، جست‌وجوی سرویس در هر دو حالت به مسیر قدیمی هدایت می‌شود. افزونه مسیر خودش را به URL پایه می‌افزاید. تغییر URL پایه به `/api/v3` جست‌وجو را به API v3 منتقل نمی‌کند. [APIهای Jaeger 2.23](https://www.jaegertracing.io/docs/2.23/architecture/apis/) · [مسیرهای HTTP Jaeger 2.23.0](https://github.com/jaegertracing/jaeger/blob/v2.23.0/cmd/jaeger/internal/extension/jaegerquery/internal/http_handler.go) · [محدودیت‌های افزونهٔ Grafana](https://grafana.com/docs/grafana/latest/datasources/jaeger/troubleshooting/) · [منطق QueryData افزونه](https://github.com/grafana/grafana-jaeger-datasource/blob/main/pkg/jaeger/querydata.go)

تغییر پیشنهادی برای بررسی، نسخهٔ رسمی و پین‌شده‌ای از افزونه است که جست‌وجوی سرویس را نیز از API v3 انجام دهد. پذیرش آن به آزمون هم‌زمان سلامت، فهرست غیرخالی، جست‌وجوی سرویس و بازیابی همان TraceID با فرزند SQL وابسته است. تا آن زمان جست‌وجوی سرویس در UI خود Jaeger انجام می‌شود و Grafana برای جست‌وجوی مستقیم TraceID در دسترس است. گزینهٔ آزمایشی در تنظیمات مخزن فعال نشده است.

## Docker و مجموعهٔ آزمون

- Compose 5.8.1 و Docker Desktop 4.103.0 با پروژه و دایرکتوری‌های موقت، پورت‌های آزاد loopback و رمزهای تولیدشده آزمایش شدند. SQL با bind از یک دایرکتوری ext4 اختصاصی در موتور Docker اجرا شد. دایرکتوری WSL پیش‌فرض در فایل حفظ شده است. سوکت یکپارچه‌سازی WSL برای توزیع آزمایشی در دسترس نبود و مسیر UNC پیش‌فرض در این اجرا آزمایش نشد.
- هر شش حالت با `config --quiet` و راه‌اندازی واقعی بررسی شدند. پیش‌فرض فقط SQL و Redis را راه انداخت. `logging` سرویس Elasticsearch، و `observability` چهار سرویس مشاهده‌پذیری را اضافه کرد. ترکیب هر دو هفت سرویس داشت. از وضعیت خاموش، metrics-only فقط Collector و Prometheus و dashboards-only همان دو سرویس به‌همراه Grafana را راه انداختند. Grafana رمز خالی یا ضعیف را رد کرد و حالت بدون Grafana به رمز آن نیاز نداشت.
- در تغییر از tracing به dashboards-only، شناسهٔ کانتینر Grafana عوض شد و bind داده ثابت ماند. ترجیح پوسته و داشبورد حفظ شدند. منبع Jaeger به‌وسیلهٔ provisioning پاک شد، با بازگشت به tracing دوباره ظاهر شد و منبع Prometheus سالم ماند. در هر دو حالت سبک، ارسال Trace از درخواست واقعی API با تنظیم `nop` هیچ خطای ارسال یا تلاش مجدد به Jaeger ایجاد نکرد.
- `promtool check config /etc/prometheus/prometheus.yml` و `promtool test rules /etc/prometheus/alerts.test.yml` در کانتینر پین‌شده موفق بودند. همان ۹ قاعدهٔ ضبط و هشدار باقی ماندند.
- نگهبان EF-only و Build تمیز Release موفق بودند. Build، ۴۸ هشدار و صفر خطا داشت. هشدارها مربوط به nullable و نام‌گذاری C#، ارجاع بستهٔ قابل حذف و تحلیلگرهای xUnit بودند.
- اجرای `pwsh -File tests/Run-PermissionCacheCluster.ps1 -NoBuild` پس از Build، شامل ۲۲۸ واحد، ۱۶ معماری، ۲۹۲ یکپارچه و ۲ Redis Cluster بود. هر ۵۳۸ تست پاس شدند. شکست و Skip صفر بود.

## داشبورد و هشدارها

هر ۱۱ پنل و متن هر ۱۳ عبارت PromQL حفظ شد. هر ۱۳ کوئری با `POST /api/ds/query` در Grafana پاسخ ۲۰۰ و داده دادند. داشبورد بدون ورود ۴۰۱ برگرداند و سلامت منبع دادهٔ Prometheus برابر OK بود.

| سناریو | نتیجه |
| --- | --- |
| نمونهٔ غایب و قدیمی | مقدار وضعیت برای Worker غایب ‎−۱ و برای نمونهٔ قدیمی ۰ بود. نمونهٔ قدیمی در backlog وارد نشد. |
| صف خالی با نمونهٔ تازه | وضعیت تازه برابر ۱ و backlog برابر ۰ ثبت شد. |
| چند Worker روی یک صف | دو Worker مقدار ۸ و Worker قدیمی مقدار ۹۰۰ گزارش کردند. مقدار ثبت‌شده ۸ و بیشترین سن معتبر ۴۲۰ ثانیه بود. |
| ترافیک واقعی | درخواست‌های API روی Kestrel پاسخ ۴۰۰ دادند. سری نرخ درخواست، برچسب وضعیت ۴۰۰ و صدک‌های P50 و P95 از هیستوگرام واقعی خوانده شدند. |
| خطاهای تزریقی | OTLP مصنوعی افزایش dead letter، lost lease، SQL fallback و خطای invalidation با `scope=users` را نشان داد. |
| قطع و بازیابی Collector | وضعیت scrape از ۱ به ۰ رفت. پنل صف نمونهٔ تازه نشان نداد و هشدار Collector به firing رسید. پس از شروع Collector، scrape و نمونه‌ها برگشتند و هشدار پاک شد. |
| نمایش هشدار | مرورگر متن نام و وضعیت را برای pending با زمینهٔ کهربایی و برای firing با زمینهٔ قرمز نشان داد. همین داده از سری `ALERTS` در Prometheus خوانده شد. |
