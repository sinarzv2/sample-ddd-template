# گزارش راستی‌آزمایی 17G6B

**وضعیت باز است.** در Compose گزینهٔ آزمایشی `jaegerEnableGrpcEndpoint` فعال شد. سلامت، فهرست سرویس‌ها، فهرست عملیات و بازیابی Trace ID در Grafana تأیید شدند. برای جست‌وجوی سرویس از Jaeger UI یا فرمان زیر استفاده کنید. جست‌وجوی داخلی Explore هنوز ۴۰۴ می‌گیرد.

## جست‌وجوی سرویس از طریق Grafana

از ریشهٔ پروژه با PowerShell 7.2 یا جدیدتر اجرا کنید. رمز Grafana را فقط در اعلان ورود وارد کنید.

```powershell
./observability/Find-GrafanaTrace.ps1 -Service sample-ddd-template -Operation 'HTTP server' -Minutes 15
```

فرمان از مسیر داخلی `/api/datasources/proxy/uid/sample-jaeger/api/v3/traces` در Grafana محلی استفاده می‌کند. پارامتر `-GrafanaPort` برای پورت سفارشی است. شناسهٔ خروجی را در Explore و گزینهٔ Trace ID وارد کنید. نتیجهٔ خالی یعنی تطابقی یافت نشده است. خطای اتصال یا احراز هویت جداگانه گزارش می‌شود.

در اجرای مستقل با درخواست ورود آزمایشی و پاسخ مورد انتظار ۴۰۰، شناسهٔ درخواست در جست‌وجوی عملیات HTTP و بازیابی مستقیم همراه با SQL دیده شد. جست‌وجوی سرویس ناموجود، محدودیت تعداد، خطای ۴۰۱، بازیابی پس از توقف Jaeger و تغییر حالت متریک بررسی شدند. هر ۱۳ کوئری داشبورد داده داشتند و هر ۱۱ پنل در مرورگر دیده شدند. آزمون‌های Release روی همان کد برنامه ۵۳۸ موفق، بدون شکست یا ردشدن و ۴۷ هشدار داشتند. آزمون مستقل جاری مسیر Redis در Trace را تکرار نکرد.

جست‌وجوی بومی افزونه هنوز به مسیر قدیمی می‌رود. معیار نهایی، بازگشت شناسهٔ صحیح از خود Search همراه با فیلتر عملیات و زمان است. پس از انتشار نسخهٔ سازگار، همان درخواست را هم با گزینهٔ فعلی و هم بدون آن آزمایش کنید.
## نسخه‌ها و علت

| مؤلفه | نسخهٔ بررسی‌شده |
| --- | --- |
| Grafana OSS | `13.4.1@sha256:5733544633c2af3000acf7cb689848aaa9a87f8562d15e3f27b3f0f1341263a7` |
| افزونهٔ Jaeger همراه Grafana | `13.0.9`، خوانده‌شده از `plugin.json` ایمیج |
| Jaeger | `2.23.0@sha256:3823829974ccfc2485d2e48b165579091f32295022ae80ca49704e2f4834116e` |
| OpenTelemetry Collector | `0.167.0` |
| Prometheus | `3.13.7` |
| محیط آزمون | Docker Desktop 4.103.0، Compose 5.8.1، SDK ‎.NET 11.0.101 |

در افزونهٔ `13.0.9`، شاخهٔ `queryType: search` همیشه متد `Search` را صدا می‌زند. متد `GrpcSearch` در کد هست و شاخهٔ جست‌وجو آن را فراخوانی نمی‌کند. موضوع قدیمی محدودیت تعداد نتایج و فیلتر ویژگی‌ها در Jaeger بسته شده است. همان Trace واقعی از HTTP API v3 با `query.service_name`، `query.start_time_min`، `query.start_time_max` و `query.num_traces` بازگشت. در Jaeger 2.23.0 مسیرهای HTTP قدیمی فهرست سرویس‌ها، عملیات و جست‌وجو ثبت نشده‌اند. مسیر TraceID قدیمی در همین نسخه موجود است و حذف آن برای نسخهٔ بعدی دنبال شده است. [مسیریابی افزونه](https://github.com/grafana/grafana-jaeger-datasource/blob/v13.0.9/pkg/jaeger/querydata.go) · [مسیرهای Jaeger](https://github.com/jaegertracing/jaeger/blob/v2.23.0/cmd/jaeger/internal/extension/jaegerquery/internal/http_handler.go) · [مسئلهٔ #7594](https://github.com/jaegertracing/jaeger/issues/7594) · [حذف مسیرهای قدیمی](https://github.com/jaegertracing/jaeger/pull/10048)

API منتشرشده داده را با OTLP/HTTP و Protobuf به Collector می‌فرستد. Collector ردگیری را با OTLP/gRPC به `jaeger:4317` می‌فرستد. Grafana برای خواندن از `jaeger:16686` استفاده می‌کند. Jaeger برای خواندن، Query API v3 را با JSON بر HTTP و Protobuf بر gRPC ارائه می‌کند. با وجود نام `jaegerEnableGrpcEndpoint`، مسیر خواندن افزونه در این آزمایش **HTTP GET** به `/api/v3` بود. JSON قدیمی با `data` و spanهای Jaeger، و JSON v3 با فهرست `services`، اشیای `operations` و Traceهای مبتنی بر OTLP قالب‌های متفاوتی دارند. API قدیمی HTTP برای مصرف داخلی Jaeger بود. [پروتکل‌های Jaeger 2.23](https://www.jaegertracing.io/docs/2.23/architecture/apis/) · [کلاینت HTTP v3 افزونه](https://github.com/grafana/grafana-jaeger-datasource/blob/v13.0.9/pkg/jaeger/grpc_client.go) · [کلاینت HTTP قدیمی افزونه](https://github.com/grafana/grafana-jaeger-datasource/blob/v13.0.9/pkg/jaeger/client.go)

## بازتولید از Grafana

درخواست‌ها از API احراز هویت‌شدهٔ Grafana اجرا شدند. مسیرهای خروجی از کد نسخهٔ نصب‌شده و وضعیت‌های Jaeger با درخواست مستقیم و خطای افزونه تطبیق داده شدند. برای مشاهدهٔ ثبت درخواست‌های خروجی در اجرای قبلی، جدول گزارش 17G6A را ببینید. [گزارش 17G6A](17G6A-verification.md)

| عملیات | HTTP GET خروجی پیش از اصلاح | پاسخ Grafana / Jaeger | HTTP GET خروجی با تنظیم فعلی | پاسخ Grafana / Jaeger |
| --- | --- | --- | --- | --- |
| سلامت منبع داده | `/api/services` | 400 / 404 | `/api/v3/services` | 200، OK / 200 |
| کشف سرویس | `/api/services` | 500 / 404 | `/api/v3/services` | 200، شامل `sample-ddd-template` / 200 |
| کشف عملیات | `/api/services/sample-ddd-template/operations` | 500 / 404 | `/api/v3/operations?service=sample-ddd-template` | 200، شامل `HTTP server` و `sql.execute` / 200 |
| بازیابی شناسه | `/api/traces/<id>` | 200، شناسه و spanهای مورد انتظار / 200 | `/api/v3/traces/<id>` | 200، شناسه و spanهای مورد انتظار / 200 |
| جست‌وجوی سرویس | `/api/traces?service=sample-ddd-template&start=…&end=…&limit=20` | 400 / 404 | همان مسیر | 400 / 404 |
| فیلتر عملیات و زمان | همان مسیر، با `operation=HTTP+server` یا بازه‌ای متفاوت | 400 / 404 | همان مسیر | 400 / 404 |

مقادیر `start` و `end` در جست‌وجوی قدیمی میکروثانیهٔ Unix هستند. `POST /api/ds/query` در هر دو حالت خطای `404 Not Found` را در نتیجهٔ جست‌وجو برگرداند. در مقابل، پاسخ مستقیم `GET /api/v3/traces` با زمان RFC 3339 شامل شناسهٔ مورد انتظار بود.

## گزینه‌های ارزیابی‌شده

| گزینه | نتیجه |
| --- | --- |
| provisioning رسمی Grafana | URL فعلی به میزبان و پورت درست اشاره می‌کند. افزونه مسیر ثابت را به URL پایه اضافه می‌کند و تنظیم مستندی برای تغییر مسیر یا قالب جست‌وجو پیدا نشد. |
| تنظیم Query در Jaeger | پیکربندی فعلی از افزونهٔ `jaeger_query` با حافظهٔ محلی استفاده می‌کند. تنظیم مستندی برای ثبت مجدد مسیرهای حذف‌شده پیدا نشد. gRPC Query قدیمی و OTLP ورودی سرویس‌های جداگانه‌اند و درخواست HTTP جست‌وجوی این افزونه را تغییر نمی‌دهند. |
| گزینهٔ آزمایشی Grafana | بدون وابستگی اضافه، سلامت، کشف و بازیابی v3 را فعال می‌کند ولی جست‌وجو همچنان شکست می‌خورد. پس از آزمون مستقل در Compose فعال شد. |
| ارتقای افزونهٔ رسمی Grafana | نسخهٔ پایدار موجود در کاتالوگ و GitHub همان `13.0.9` همراه ایمیج بود. نسخهٔ جداگانهٔ همین افزونه همان منطق جست‌وجو را دارد. |
| ارتقای Grafana یا Jaeger | آخرین انتشارهای پایدار در زمان بررسی `13.4.1` و `2.23.0` بودند. مهاجرت Jaeger به v3 ادامه دارد. |
| افزونهٔ پروژهٔ Jaeger | نسخهٔ `0.4.1` بسته و checksum منتشر کرده است. راهنمای همان نسخه مستلزم اجازهٔ بارگذاری افزونه‌های بدون امضا است. نمایش پنل نیز UI خود Jaeger را از طریق iframe قابل‌دسترسی از مرورگر باز می‌کند. |

حفظ نسخه‌های فعلی به بستهٔ اضافی، دریافت افزونه در زمان اجرا یا تغییر کنترل امضا نیاز ندارد. برای بستن مرحله، یک انتشار رسمی، پایدار و امضاشده با جست‌وجوی فعال v3 را پین کنید و پیش از پذیرش، ردیف‌های جدول را با Trace واقعی دوباره اجرا کنید. [تنظیم منبع Jaeger](https://grafana.com/docs/grafana/latest/datasources/jaeger/configure/) · [انتشار Grafana](https://github.com/grafana/grafana/releases/tag/v13.4.1) · [کاتالوگ افزونه](https://grafana.com/grafana/plugins/jaeger/) · [انتشارهای افزونهٔ Grafana](https://github.com/grafana/grafana-jaeger-datasource/releases) · [انتشارهای Jaeger](https://github.com/jaegertracing/jaeger/releases) · [راهنمای افزونهٔ Jaeger](https://github.com/jaegertracing/grafana-plugin/tree/v0.4.1)

## اجرا، بررسی و بازگشت

پس از آماده‌کردن پوشه‌ها و رمزهای محلی طبق README، این فرمان‌ها را از ریشه اجرا کنید. برای آزمون، پروژهٔ Compose، پورت‌ها، داده‌ها و رمزهای موقت اختصاصی در نظر بگیرید. برای اجرای API منتشرشده روی همان SQL Server و Redis آزمایشی، مهاجرت‌های موجود را اعمال کنید و `Telemetry__Enabled=true`، `Telemetry__TraceSampleRatio=1` و `Telemetry__OtlpEndpoint=http://127.0.0.1:4318` را فقط برای پردازش آزمایشی تنظیم کنید. اگر پورت‌ها تغییر کرده‌اند، مقدارهای میزبان را در فرمان‌ها جایگزین کنید. [راه‌اندازی و تغییر حالت](../README.md#full-observability-with-jaeger)

```powershell
$env:SAMPLE_OBSERVABILITY_MODE = 'jaeger'
docker compose --profile observability up -d --wait
Invoke-RestMethod http://127.0.0.1:3000/api/health
Invoke-RestMethod http://127.0.0.1:9090/-/ready
Invoke-RestMethod 'http://127.0.0.1:9090/api/v1/query?query=up%7Bjob%3D%22otel-collector%22%7D'
Invoke-RestMethod http://127.0.0.1:16686/api/v3/services
docker compose --profile observability exec prometheus promtool check config /etc/prometheus/prometheus.yml
docker compose --profile observability exec prometheus promtool test rules /etc/prometheus/alerts.test.yml
```

در Jaeger UI، سرویس `sample-ddd-template` و بازهٔ شامل درخواست نمونه را انتخاب کنید. برای محدود کردن نتیجه، عملیات `HTTP server` را انتخاب کنید و جست‌وجو را اجرا کنید. در Grafana وارد شوید، در **Explore** منبع **Sample Template Jaeger** و نوع **Trace ID** را انتخاب کنید و شناسهٔ همان درخواست را اجرا کنید.

برای بازتولید از API احراز هویت‌شدهٔ Grafana با نشست مدیر، `GET /api/datasources/uid/sample-jaeger/health`، `GET /api/datasources/uid/sample-jaeger/resources/services` و `GET /api/datasources/uid/sample-jaeger/resources/services/sample-ddd-template/operations` را بزنید. برای ردگیری و جست‌وجو، در `POST /api/ds/query` مقدارهای `from` و `to` را به‌صورت رشتهٔ میلی‌ثانیهٔ Unix و `datasource: {"uid":"sample-jaeger","type":"jaeger"}` و `refId: "A"` را در عضو `queries` بفرستید. عضو جست‌وجو `queryType: "search"`، `service: "sample-ddd-template"` و `limit: 20` دارد. برای بازیابی مستقیم، عضو `query` را روی شناسهٔ Trace بگذارید و `queryType` را حذف کنید. وجود شناسه و spanها را در فریم نتیجه بررسی کنید.

اگر Trace در Jaeger نیست، پیکربندی Collector در حالت `jaeger`، مقصد OTLP، پرچم نمونه‌گیری `01` در `traceparent` و بازهٔ درخواست را بررسی کنید. Jaeger در حالت فعلی Traceها را در حافظه نگه می‌دارد. پس از راه‌اندازی مجدد، درخواست جدید بسازید. بازیابی اتصال تضمین تحویل Traceهای زمان قطعی را نمی‌دهد. اگر حالت فقط متریک را می‌خواهید، `SAMPLE_OBSERVABILITY_MODE=metrics` را با انتخاب صریح `otel-collector prometheus grafana` یا فقط `otel-collector prometheus` به‌کار ببرید. برای بازگرداندن رفتار قبلی، کلید GF_FEATURE_TOGGLES_ENABLE افزوده‌شده را از سرویس Grafana بردارید و همان کانتینر را بازسازی کنید. در این حالت کشف سرویس دوباره از کار می‌افتد.

## نتایج آزمون اولیه، پیش از فعال‌سازی گزینه در مخزن

| بررسی | نتیجه |
| --- | --- |
| Compose | اعتبارسنجی پیش‌فرض، logging، observability، ترکیب پروفایل‌ها، فقط متریک و Grafana بدون Jaeger موفق بود. اجرای پیش‌فرض فقط SQL و Redis را بالا آورد و API منتشرشده با Telemetry خاموش پاسخ داد. |
| فقط متریک | Prometheus از Collector داده گرفت. در لاگ Collector هنگام دریافت Trace، تلاش برای ارسال به Jaeger دیده نشد. |
| Grafana بدون Jaeger | منبع Prometheus سالم بود، Jaeger غایب بود و داشبورد ۱۱ پنل و ۱۳ عبارت داشت. |
| رگرسیون داشبورد | با ترافیک واقعی API و نمونه‌های متریک مصنوعی Outbox و مجوز، هر ۱۳ عبارت روی ۱۱ پنل از API Grafana پاسخ ۲۰۰ و فریم غیرخالی دادند. scrape، تازگی، backlog، قدیمی‌ترین پیام، نرخ و وضعیت HTTP، P50/P95، lost lease، dead letter، SQL fallback، خطای invalidation و هشدارهای فعال پوشش داده شدند. Prometheus حالت‌های pending و firing را هم‌زمان نشان داد. رنگ‌های کهربایی `#a86500` و قرمز `#c62828` در دادهٔ provision‌شدهٔ پنل تأیید شدند. |
| ردگیری کامل | Grafana، Jaeger، Collector و scrape فعال بودند. هر دو منبع داده provision شدند. |
| Trace واقعی | ورود نسخهٔ ۱ پاسخ ۲۰۰ داد. شناسهٔ ورودی حفظ شد. والد span سرور HTTP با `traceparent` و والد `sql.execute` با span سرور HTTP تطبیق داشت. درخواست مجوز نسخهٔ ۱ که پاسخ ۴۰۳ مورد انتظار داد، فرزند `redis.lookup` داشت. رمزها، نام کاربری نمونه، توکن و کلیدهای مشخصهٔ حساس بررسی‌شده در Traceهای نمونه دیده نشدند. |
| سلامت، سرویس، عملیات و جست‌وجو | سلامت، کشف سرویس و کشف عملیات در تنظیمات مخزن شکست خوردند. همان سه عملیات زیر گزینهٔ آزمایشی موفق شدند. جست‌وجو و فیلترهای آن در هر دو حالت شکست خوردند. بازیابی شناسه در هر دو حالت موفق بود. |
| قطعی و بازیابی | API پاسخ داد و scrape فعال ماند. با بازگشت Jaeger، Trace جدید دریافت شد. سلامت، کشف و TraceID در حالت آزمایشی بازگشتند. جست‌وجو همچنان شکست خورد. |
| پایداری و تغییر حالت | ترجیح پوسته و داشبورد پس از بازسازی باقی ماندند. Jaeger در حالت فقط متریک حذف شد و در بازگشت دقیقاً یک بار provision شد. یک داشبورد و دو منبع داده در حالت کامل وجود داشتند. |
| Prometheus و مجموعهٔ آزمون | اعتبارسنجی پیکربندی و آزمون قواعد با `promtool` موفق بود. Restore، Build Release، Publish و نگهبان EF-only موفق بودند. اجرای `Run-PermissionCacheCluster.ps1 -NoBuild` با **۵۳۸ موفق، صفر شکست و صفر Skip** پایان یافت. Build **۴۷ هشدار موجود** و صفر خطا داشت. |

آزمون‌ها روی پروژه‌های Compose، داده‌ها و پورت‌های loopback موقت اجرا شدند. برای SQL در آزمایش از volume اختصاصی استفاده شد و نیاز به مسیر WSL محیط توسعه نبود. فریم Trace و پیکربندی رنگ‌ها از API Grafana بررسی شدند. بررسی مستقل نمایش مرورگر ثبت نشد.
