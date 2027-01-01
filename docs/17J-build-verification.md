# گزارش پاک‌سازی هشدارهای 17J

مبنای اجرای محلی، checkout تمیز از `32f6b71` با SDK پین‌شدهٔ `11.0.101` بود. عدد ۳۹ هشدار کامپایلر در `143d5b5` مربوط به مبنای تاریخی SDK 7 است. بیلد تمیز Debug روی SDK 11، ۴۷ هشدار ثبت کرد که شامل ۳۴ هشدار کامپایلر، ۱۲ هشدار تحلیلگر xUnit و یک هشدار NuGet بود. هشدار `NU1510` در Restore و Build دیده شد و در مجموع ۴۷تایی یک‌بار شمرده شده است.

| پروژه | هشدارهای مبنا | علت و اصلاح |
| --- | ---: | --- |
| SharedKernel | ۷ | `CS8602`، `CS8603` و `CS8604` در `EnumExtensions.cs` و `StringExtensions.cs`. قرارداد خروجی nullable و حالت‌های نبود فیلد یا مقدار نمایشی اصلاح شد. `Assert.cs` از ویژگی‌های تحلیل جریان null استفاده می‌کند و null را حتی با مقدار پیش‌فرض سفارشی رد می‌کند. |
| Domain | ۱۰ | `CS8600`، `CS8601`، `CS8602`، `CS8603`، `CS8618` و `CS8765`. قراردادهای جست‌وجو، برابری و مقایسه در `Enumeration.cs` اصلاح شدند. اعضای الزامی `Relation.cs` و `Item.cs` به‌صورت صریح اعتبارسنجی شدند. `Feature.cs` نیز بررسی شد و مسیر سازندهٔ مخصوص materialization را به جای مقدار پیش‌فرض خالی با کنترل مقداردهی نگه می‌دارد. |
| Application | ۳ | دو `CS8618` در `RefreshTokenRequestDto.cs` با مدل‌کردن ورودی حذف‌شده و حفظ اعتبارسنجی `Required` برطرف شدند. `NU1510` ناشی از ارجاع صریح به Logging.Abstractions بود که در reference pack ‎.NET 11‎ موجود است. |
| Infrastructure | ۱۵ | یازده `CS8618` در `SiteSettings.cs` برای گزینه‌های مقداردهی‌نشده، دو `CS8620` در `Repository.cs` برای selector مرجع EF و دو `CS8981` در دو نیمهٔ مهاجرت اولیه. نگارش `@init` همان نام CLR، شناسهٔ `20230806105228_init`، اتصال Designer و عملیات مهاجرت را حفظ می‌کند. |
| Api | ۰ | مسیر خواندن تنظیمات و مصرف آن با قراردادهای null هماهنگ شد. |
| Domain.Tests | ۷ | پنج `xUnit1012` در ورودی‌های واقعاً nullable و دو `xUnit2017` در assertions مربوط به عضویت در مجموعه. |
| Application.Tests | ۰ | بدون تغییر. |
| Api.IntegrationTests | ۵ | پنج `xUnit2031` با استفاده از overload شرط‌دار `Assert.Single` برطرف شدند. |
| Api.EndToEndTests | ۰ | ساخت و انتشار نمونهٔ تولیدشده از runner موجود عبور می‌کند. |

## نتیجهٔ اجرا

- بازیابی اجباری هر ۹ پروژه با `NuGetAuditMode=all` و `-warnaserror` موفق بود. ساخت تمیز Debug و Release هرکدام با صفر هشدار و صفر خطا تمام شدند.
- ممیزی NuGet برای بسته‌های مستقیم و گذرا در هر ۹ پروژه هیچ بستهٔ آسیب‌پذیر یا منسوخ گزارش نکرد. کشف تست‌های Release و کنترل EF-only نیز موفق بودند.
- اجرای کامل Release با SQL Server و Redis موقت و خوشهٔ Redis روی مسیرهای اختصاصی، ۵۵۳ اجرای موفق داشت. هیچ آزمونی شکست نخورد یا رد نشد.

| مجموعه | موفق |
| --- | ---: |
| Domain | ۲۳۴ |
| Application | ۱۶ |
| یکپارچهٔ سریع | ۲۲۱ |
| یکپارچه با سرویس‌های موقت | ۷۴ |
| خوشهٔ Redis | ۲ |
| E2E روی API منتشرشده از مخزن | ۳ |
| E2E روی API منتشرشده از نمونهٔ تولیدشده | ۳ |

- بازیابی و ساخت Release نمونهٔ تولیدشده با `dotnet new` از کنترل `-warnaserror` با صفر هشدار گذشت. انتشار API مخزن و نمونهٔ تولیدشده نیز با همین کنترل موفق بود.
- هشدار باقی‌مانده‌ای در کنترل‌های 17J ثبت نشد. اجرای workflow روی GitHub Actions و بازسازی مبنای تاریخی SDK 7 انجام نشدند. نتیجهٔ CI بر پایهٔ اجرای محلی فرمان‌های تغییرکرده با SDK پین‌شده است.

## فایل‌های تغییرکرده

- CI و بسته‌ها — `.github/workflows/release.yml`، `Directory.Packages.props`، `src/Application/Application.csproj` و `tests/Run-PermissionCacheCluster.ps1`.
- API و Application — `src/Api/Common/Startup/StartupSettings.cs`، `src/Api/Extensions/ServiceCollectionExtensions.cs` و `src/Application/Accounts/Refresh/RefreshTokenRequestDto.cs`.
- Domain — `src/Domain/SeedWork/Enumeration.cs` و فایل‌های `Customers/Relation.cs`، `Features/Feature.cs` و `Orders/Item.cs` در `src/Domain/Aggregates/`.
- Infrastructure — `src/Infrastructure/Configuration/SiteSettings.cs`، `src/Infrastructure/Core/Repository.cs`، `src/Infrastructure/DependencyInjection.cs`، `src/Infrastructure/Identity/TokenIssuer.cs` و دو فایل `20230806105228_init.cs` و `20230806105228_init.Designer.cs` در `src/Infrastructure/Migrations/`.
- SharedKernel — `Assert.cs`، `EnumExtensions.cs` و `StringExtensions.cs` در `src/SharedKernel/Utilities/` و `Diagnostics.resx` و `Diagnostics.Designer.cs` در `src/SharedKernel/Resources/Messages/`.
- آزمون‌های API — `AccountLifecycleTests.cs`، `ApplicationDbContextPersistenceTests.cs` و `HostStartupTests.cs` در `tests/Api.IntegrationTests/`.
- آزمون‌های Domain — `Aggregates/Identity/ValueObjects/PasswordTests.cs`، `SeedWork/EqualityTests.cs`، `SharedKernel/Enumerations/GenderTests.cs`، `SharedKernel/UtilityNullContractTests.cs` و `FirstNameTests.cs`، `LastNameTests.cs`، `NameTests.cs` و `NationalCodeTests.cs` در `SharedKernel/ValueObjects/`، همگی زیر `tests/Domain.Tests/`.
- این گزارش — `docs/17J-build-verification.md`.
