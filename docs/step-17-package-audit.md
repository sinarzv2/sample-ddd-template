# مرحلهٔ ۱۷ | ارتقای تست و ممیزی NuGet

ممیزی در ۳۰ دسامبر ۲۰۲۶ با SDK `11.0.101` روی مبنای تمیز `7ad9791` در شاخهٔ `master` انجام شد. solution شامل هشت پروژهٔ `net11.0` است. تعداد ارجاع‌های مستقیم در Api، Application، Domain، Infrastructure، SharedKernel، Api.IntegrationTests، Application.Tests و Domain.Tests به‌ترتیب ۱۴، ۳، ۰، ۱۲، ۰، ۷، ۳ و ۵ است.

## نسخه‌های مستقیم نهایی

نسخه‌های حل‌شده با فرادادهٔ ثبت و فهرست نسخه‌های NuGet تطبیق داده شدند. هر ۳۴ شناسه، از جمله ۲۹ شناسهٔ غایب در خروجی اولیهٔ `--outdated`، روی آخرین نسخهٔ پایدار فهرست‌شده هستند. `PrivateAssets` و `IncludeAssets` حفظ شدند. [فرادادهٔ ثبت NuGet](https://learn.microsoft.com/nuget/api/registration-base-url-resource) · [فهرست نسخه‌ها](https://learn.microsoft.com/nuget/api/package-base-address-resource)

| شناسه | نسخهٔ قبلی | نسخهٔ نهایی | پروژه‌های دارای ارجاع مستقیم |
| --- | --- | --- | --- |
| Asp.Versioning.Mvc | 10.2.1 | 10.2.1 | Api |
| Asp.Versioning.Mvc.ApiExplorer | 10.2.1 | 10.2.1 | Api |
| Autofac.Extensions.DependencyInjection | 12.0.0 | 12.0.0 | Api |
| coverlet.collector | 6.0.0 | 10.1.1 | Domain.Tests |
| Elastic.Serilog.Sinks | 9.0.0 | 9.0.0 | Api |
| FluentValidation.DependencyInjectionExtensions | 12.2.0 | 12.2.0 | Application |
| Mapster | 10.0.16 | 10.0.16 | Infrastructure |
| Mapster.DependencyInjection | 10.0.16 | 10.0.16 | Infrastructure |
| Microsoft.AspNetCore.Authentication.JwtBearer | 11.0.1 | 11.0.1 | Api |
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 11.0.1 | 11.0.1 | Infrastructure |
| Microsoft.AspNetCore.Mvc.Testing | 11.0.1 | 11.0.1 | Api.IntegrationTests |
| Microsoft.Data.SqlClient | 8.0.0 | 8.0.0 | Infrastructure |
| Microsoft.Data.SqlClient.Extensions.Azure | 8.0.0 | 8.0.0 | Infrastructure |
| Microsoft.EntityFrameworkCore | 11.0.1 | 11.0.1 | Infrastructure |
| Microsoft.EntityFrameworkCore.Design | 11.0.1 | 11.0.1 | Api |
| Microsoft.EntityFrameworkCore.Sqlite | 11.0.1 | 11.0.1 | Api.IntegrationTests |
| Microsoft.EntityFrameworkCore.SqlServer | 11.0.1 | 11.0.1 | Infrastructure |
| Microsoft.EntityFrameworkCore.Tools | 11.0.1 | 11.0.1 | Infrastructure |
| Microsoft.Extensions.Caching.StackExchangeRedis | 11.0.1 | 11.0.1 | Infrastructure |
| Microsoft.Extensions.Logging.Abstractions | 11.0.1 | 11.0.1 | Application |
| Microsoft.IdentityModel.Protocols.OpenIdConnect | 8.26.0 | 8.26.0 | Api |
| Microsoft.NET.Test.Sdk | 17.7.2 | 18.13.0 | Domain.Tests، Application.Tests، Api.IntegrationTests |
| Moq | 4.20.69 | 4.21.0 | Domain.Tests، Api.IntegrationTests |
| NetArchTest.Rules | 1.3.2 | 1.3.2 | Api.IntegrationTests |
| Scrutor | 7.0.0 | 7.0.0 | Infrastructure، Application، Api |
| Serilog.AspNetCore | 11.0.1 | 11.0.1 | Api |
| Serilog.Settings.Configuration | 11.0.1 | 11.0.1 | Api |
| Serilog.Sinks.Console | 6.1.2 | 6.1.2 | Api |
| StackExchange.Redis | 3.6.0 | 3.6.0 | Infrastructure |
| Swashbuckle.AspNetCore | 11.0.1 | 11.0.1 | Api |
| Swashbuckle.AspNetCore.Annotations | 11.0.1 | 11.0.1 | Api |
| System.IdentityModel.Tokens.Jwt | 8.26.0 | 8.26.0 | Infrastructure، Api |
| xunit | 2.6.1 | 2.9.3 | Domain.Tests، Application.Tests، Api.IntegrationTests |
| xunit.runner.visualstudio | 2.5.3 | 4.0.2 | Domain.Tests، Application.Tests، Api.IntegrationTests |

`dotnet-ef` در `dotnet-tools.json` روی آخرین پایدار `11.0.1` باقی ماند. دستور `dotnet tool restore --tool-manifest dotnet-tools.json` با کد ۰ اجرا شد.

فرادادهٔ بسته‌های مستقیمِ نهایی مجوزهای MIT، Apache-2.0 و BSD-3-Clause را نشان می‌دهد. بستهٔ `NetArchTest.Rules` عبارت SPDX در فرادادهٔ NuGet ندارد و مخزن ناشر مجوز MIT دارد. برای ارتقای بسته‌های حفظ‌شده مانع مجوزی شناسایی نشد. [مجوز NetArchTest](https://github.com/BenMorris/NetArchTest/blob/master/LICENSE)

## موارد منسوخ و حذف‌های تاریخی

- NuGet در نسخهٔ `2.9.3` پنج شناسهٔ `xunit`، `xunit.assert`، `xunit.core`، `xunit.extensibility.core` و `xunit.extensibility.execution` را با دلیل `Legacy` گزارش می‌کند. مسیر چهار بستهٔ ترانزیتی از `xunit` در هر سه پروژهٔ تست با `dotnet nuget why` تأیید شد. جایگزین‌های معرفی‌شده به‌ترتیب `xunit.v3`، `xunit.v3.assert`، `xunit.v3.core` و برای دو مورد آخر `xunit.v3.extensibility.core` هستند. مهاجرت به خانوادهٔ v3 تصمیم جداگانهٔ مالک است. adapter نسخهٔ `4.0.2` از v2 روی VSTest پشتیبانی می‌کند. [راهنمای بسته‌های xUnit v2](https://xunit.net/docs/nuget-packages-v2) · [یادداشت انتشار adapter](https://xunit.net/releases/visualstudio/4.0.2)
- `MediatR 12.5.0` پس از جایگزینی CQRS در 15J و انتشار رخدادهای دامنه در 15K، در `920b5bc` حذف شد. `MediatR.Extensions.Microsoft.DependencyInjection 9.0.0` در `1baff02` با `MediatR.Extensions.Microsoft.DependencyInjectionFixed 5.1.2` جایگزین شد و نسخهٔ Fixed در بازآرایی مرزهای Application در `ffed96a` کنار رفت. خانوادهٔ MediatR خارج از دامنهٔ این ارتقا است. انتشارهای MediatR از v13 شرایط مجوز جدید دارند. [مجوز MediatR](https://mediatr.io/)
- `Microsoft.AspNetCore.Mvc.Versioning 5.1.0` در `fa000a2` با خانوادهٔ `Asp.Versioning` جایگزین شد. نسخه‌بندی فعلی از `Asp.Versioning.Mvc` و `Asp.Versioning.Mvc.ApiExplorer` در `10.2.1` استفاده می‌کند.
- `Microsoft.AspNetCore.Http.Abstractions 2.2.0` و `Microsoft.AspNetCore.Identity 2.2.0` در `da30423` از ارجاع‌های مستقیم خارج شدند. API از چارچوب اشتراکی ASP.NET Core و Infrastructure از بستهٔ Identity EF Core استفاده می‌کنند. `Microsoft.Extensions.Identity.Stores 7.0.13` نیز در `317669f` با انتقال persistence هویت به Infrastructure از ارجاع مستقیم خارج شد.
- `Serilog.Sinks.Elasticsearch 9.0.3` در `79db8df` با `Elastic.Serilog.Sinks 9.0.0` جایگزین شد. نسخهٔ نهایی بستهٔ قبلی، `10.0.0`، در NuGet منسوخ است. [جزئیات مهاجرت مرحلهٔ ۱۶](./step-16-api-and-logging.md) · [بستهٔ قبلی در NuGet](https://www.nuget.org/packages/Serilog.Sinks.Elasticsearch/10.0.0)
- `Scrutor` پس از حذف تاریخی در `ffed96a`، در `e9f0681` بازگشت. Mapster و افزونهٔ DI در فهرست فعلی هستند. مرحلهٔ ۱۷ هیچ ارجاع مستقیمی را حذف نکرد.

## ممیزی ترانزیتی

هر دستور قبل و بعد از ارتقا جدا اجرا شد. هر شش اجرا کد خروج ۰ داشتند.

```powershell
dotnet package list --project sample-ddd-template.sln --no-restore --outdated --include-transitive --format json
dotnet package list --project sample-ddd-template.sln --no-restore --deprecated --include-transitive --format json
dotnet package list --project sample-ddd-template.sln --no-restore --vulnerable --include-transitive --format json
```

خروجی `--vulnerable` برای هشت پروژه، قبل و بعد، صفر advisory گزارش کرد. هیچ advisory سرکوب نشد. خروجی نهایی `--outdated` اختلاف نسخهٔ مستقیم ندارد. با ارتقای والدها، `Castle.Core` از `5.1.1` به `5.2.1` و `Microsoft.CodeCoverage`، `Microsoft.TestPlatform.ObjectModel` و `Microsoft.TestPlatform.TestHost` از `17.7.2` به `18.13.0` رسیدند. `Newtonsoft.Json 13.0.1` و `NuGet.Frameworks 6.5.0` دیگر در گراف حل‌شدهٔ solution حضور ندارند.

اختلاف‌های باقی‌مانده از خروجی نهایی `--outdated` و مسیرهای `dotnet nuget why sample-ddd-template.sln <PackageId>` استخراج شدند. والدهای مستقیم روی آخرین پایدار هستند. اختلاف‌ها تا انتشار والد سازگار یا تصمیم جداگانه دربارهٔ pin یا جایگزینی ثبت شدند. `Mono.Cecil` از `NetArchTest.Rules` می‌آید و بستهٔ معماری حفظ شد. مقادیر `8.23.0` برای خانوادهٔ Protocols به مسیر Infrastructure و نسخهٔ `10.0.15` برای `System.Threading.RateLimiting` به مسیر SqlClient در تست یکپارچه مربوط‌اند.

| بستهٔ ترانزیتی | نسخهٔ گزارش‌شده | آخرین پایدار | والدهای مستقیم در مسیر |
| --- | --- | --- | --- |
| Asp.Versioning.Http | 10.2.1 | 10.2.3 | Asp.Versioning.Mvc، Asp.Versioning.Mvc.ApiExplorer |
| Azure.Core | 1.65.0 | 1.65.1 | Microsoft.Data.SqlClient.Extensions.Azure |
| Elastic.Channels | 0.14.0 | 1.2.0 | Elastic.Serilog.Sinks |
| Elastic.Ingest.Elasticsearch | 0.14.0 | 1.2.0 | Elastic.Serilog.Sinks |
| Elastic.Ingest.Transport | 0.14.0 | 1.2.0 | Elastic.Serilog.Sinks |
| Elastic.Transport | 0.10.0 | 2.2.0 | Elastic.Serilog.Sinks |
| Microsoft.Bcl.AsyncInterfaces | 10.0.10 | 11.0.1 | Microsoft.Data.SqlClient.Extensions.Azure |
| Microsoft.Bcl.Cryptography | 10.0.16 | 11.0.1 | Microsoft.AspNetCore.Authentication.JwtBearer، Microsoft.Data.SqlClient، Microsoft.Data.SqlClient.Extensions.Azure، Microsoft.EntityFrameworkCore.SqlServer، Microsoft.IdentityModel.Protocols.OpenIdConnect، System.IdentityModel.Tokens.Jwt |
| Microsoft.Build.Framework | 18.9.6 | 18.13.1 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.CodeAnalysis.Analyzers | 5.9.0-1.26328.17 | 5.13.0 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.CodeAnalysis.Common | 5.9.0 | 5.13.0 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.CodeAnalysis.CSharp | 5.9.0 | 5.13.0 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.CodeAnalysis.CSharp.Workspaces | 5.9.0 | 5.13.0 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.CodeAnalysis.Workspaces.Common | 5.9.0 | 5.13.0 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.CodeAnalysis.Workspaces.MSBuild | 5.9.0 | 5.13.0 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.Extensions.ApiDescription.Server | 11.0.0 | 11.0.1 | Swashbuckle.AspNetCore |
| Microsoft.Extensions.DependencyModel | 10.0.0 | 11.0.1 | Microsoft.AspNetCore.Mvc.Testing، Microsoft.EntityFrameworkCore.Design، Microsoft.EntityFrameworkCore.Sqlite، Scrutor، Serilog.AspNetCore، Serilog.Settings.Configuration |
| Microsoft.Identity.Client | 4.92.0 | 4.94.0 | Microsoft.Data.SqlClient.Extensions.Azure |
| Microsoft.Identity.Client.Broker | 4.92.0 | 4.94.0 | Microsoft.Data.SqlClient.Extensions.Azure |
| Microsoft.Identity.Client.Extensions.Msal | 4.92.0 | 4.94.0 | Microsoft.Data.SqlClient.Extensions.Azure |
| Microsoft.Identity.Client.NativeInterop | 0.20.7 | 0.20.8 | Microsoft.Data.SqlClient.Extensions.Azure |
| Microsoft.IdentityModel.Protocols | 8.23.0 | 8.26.0 | Microsoft.AspNetCore.Authentication.JwtBearer، Microsoft.Data.SqlClient.Extensions.Azure، Microsoft.IdentityModel.Protocols.OpenIdConnect |
| Microsoft.IdentityModel.Protocols.OpenIdConnect | 8.23.0 | 8.26.0 | Microsoft.AspNetCore.Authentication.JwtBearer، Microsoft.Data.SqlClient.Extensions.Azure، Microsoft.IdentityModel.Protocols.OpenIdConnect |
| Microsoft.NET.StringTools | 18.9.6 | 18.13.1 | Microsoft.EntityFrameworkCore.Design |
| Microsoft.OpenApi | 3.11.0 | 3.11.1 | Swashbuckle.AspNetCore، Swashbuckle.AspNetCore.Annotations |
| Mono.Cecil | 0.11.3 | 0.11.6 | NetArchTest.Rules |
| Serilog.Sinks.File | 7.0.0 | 8.0.0 | Serilog.AspNetCore |
| SQLite | 3.53.4 | 3.55.0 | Microsoft.EntityFrameworkCore.Sqlite |
| System.ClientModel | 1.17.0 | 1.18.0 | Microsoft.Data.SqlClient.Extensions.Azure |
| System.CodeDom | 6.0.0 | 11.0.1 | Microsoft.EntityFrameworkCore.Design |
| System.Composition | 10.0.1 | 11.0.1 | Microsoft.EntityFrameworkCore.Design |
| System.Composition.AttributedModel | 10.0.1 | 11.0.1 | Microsoft.EntityFrameworkCore.Design |
| System.Composition.Convention | 10.0.1 | 11.0.1 | Microsoft.EntityFrameworkCore.Design |
| System.Composition.Hosting | 10.0.1 | 11.0.1 | Microsoft.EntityFrameworkCore.Design |
| System.Composition.Runtime | 10.0.1 | 11.0.1 | Microsoft.EntityFrameworkCore.Design |
| System.Composition.TypedParts | 10.0.1 | 11.0.1 | Microsoft.EntityFrameworkCore.Design |
| System.Configuration.ConfigurationManager | 10.0.15 | 11.0.1 | Microsoft.Data.SqlClient، Microsoft.Data.SqlClient.Extensions.Azure، Microsoft.EntityFrameworkCore.SqlServer |
| System.Diagnostics.EventLog | 6.0.0 | 11.0.1 | Microsoft.AspNetCore.Mvc.Testing، Moq |
| System.IO.Hashing | 10.0.16 | 11.0.1 | Microsoft.Extensions.Caching.StackExchangeRedis، StackExchange.Redis |
| System.Memory.Data | 10.0.10 | 11.0.1 | Microsoft.Data.SqlClient.Extensions.Azure |
| System.Security.Cryptography.ProtectedData | 10.0.15 | 11.0.1 | Microsoft.Data.SqlClient، Microsoft.Data.SqlClient.Extensions.Azure، Microsoft.EntityFrameworkCore.SqlServer |
| System.Threading.RateLimiting | 10.0.15 | 11.0.1 | Microsoft.Data.SqlClient، Microsoft.EntityFrameworkCore.SqlServer |
| xunit.analyzers | 1.18.0 | 2.4.0 | xunit |

## راستی‌آزمایی Release و پوشش

| فرمان | نتیجه |
| --- | --- |
| `dotnet build sample-ddd-template.sln -c Release` | کد ۰، ۰ خطا، ۴۸ هشدار |
| `dotnet test sample-ddd-template.sln -c Release --no-build --list-tests` | کد ۰، همان ۴۷۶ ورودی کشف قبل و بعد از ارتقا |
| `dotnet test sample-ddd-template.sln -c Release --no-build --logger trx` | کد ۰، ۴۷۹ موفق، ۰ شکست، ۰ Skip. به تفکیک ۲۲۸ Domain، ۱۶ Application و ۲۳۵ API Integration |
| `dotnet test tests/Domain.Tests/Domain.Tests.csproj -c Release --no-build --collect "XPlat Code Coverage"` | کد ۰، ۲۲۸ موفق و فایل `coverage.cobertura.xml` معتبر |
| `pwsh -NoProfile -File .github/scripts/check-ef-only.ps1` | کد ۰، بررسی دسترسی EF-only موفق |

یکی از theoryهای middleware در فهرست کشف یک ورودی و در زمان اجرا چهار مورد دارد. مجموعهٔ کامل شامل تست‌های معماری، Outbox، Mapster، API و Redis بود. SQL Server LocalDB 2025 در یک نمونهٔ تازه و Redis در دو کانتینر موقت روی loopback اجرا شدند و پس از پایان پاک شدند. پوشش گردآوری‌شده از `Domain.Tests` شامل اسمبلی‌های Domain و SharedKernel است. پوشش خط ۷۱٫۸۹٪ (۹۷۷ از ۱۳۵۹) و پوشش شاخه ۶۵٫۶۹٪ (۲۴۷ از ۳۷۶) بود. [مستندات Coverlet Collector](https://www.nuget.org/packages/coverlet.collector/10.1.1)

اولین تلاش بیلد هنگام restore با خطای موجود بودن فایل مواجه شد و اجرای مجدد موفق شد. هشدار موجود `NU1510` به ارجاع مستقیم `Microsoft.Extensions.Logging.Abstractions 11.0.1` در Application برمی‌گردد. SDK آن را از چارچوب تأمین می‌کند. پیشنهاد برای تأیید مالک این است که ارجاع مستقیم فقط پس از اعتبارسنجی مصرف Application خارج از این solution و بررسی اثر بر مصرف‌کننده‌های قالب برداشته شود. هشدارهای جدید `xUnit1012` و `xUnit2031` از `xunit.analyzers 1.18.0` هستند و به دادهٔ null در theoryها و الگوی فیلتر قبل از `Assert.Single` مربوط‌اند. هشدارها برای بازبینی در خروجی حفظ شدند.

گردآورنده فقط در Domain.Tests نصب است. پوشش Application و API، اجرای گردش‌کار CI روی Linux، ارسال واقعی به Elasticsearch و احراز هویت Azure SQL در این اجرا بررسی نشدند. آزمون‌های یکپارچه از میزبان یا دادهٔ تولید استفاده نکردند.

برای بازگشت، پنج نسخهٔ قبلی در `Directory.Packages.props` را با هم بازیابی کنید و restore، کشف، اجرای Release و پوشش را تکرار کنید. بازگشت، گراف ترانزیتی والدهای تست و خروجی پوشش را نیز تغییر می‌دهد. مقایسهٔ پوشش میان دو نسل collector باید با در نظر گرفتن تغییر ابزار انجام شود. این مرحله تغییری در migrationهای EF یا طرح داده ندارد.
