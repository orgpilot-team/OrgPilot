بررسی تمام شد. فایل را کامل خواندم و هر ردیف را با کد، ADRها، compose و issueهای GitHub تطبیق دادم.

## اول، حرف ارجاعات

درست حدس زدی. ۱۲ فایل tracked مستقیم به این فایل لینک می‌دهند: `README.md`، `docs/AGENTS.md`، Doc 09، Doc 10، Doc 18، `workspace.dsl`، `BACKEND_DEVELOPMENT_STAGES.md`، `FRONTEND_DEVELOPMENT_STAGES.md`، `MANAGEMENT_DASHBOARD.md` و سه فایل در `tmp/`. به‌علاوه `workspace.json` (generated) کل متنش را کپی کرده. حذف فایل یعنی شکستن ۱۲ لینک و یک inventory رسمی در `docs/AGENTS.md`. غیرمنطقی است، تأیید می‌کنم.

## اعداد

- **۳۵ ردیف** در جدول «Open decisions»
- **۲۰ ریسک** در جدول «Architecture risks»
- از ۳۵ ردیف: **۶ مورد بسته شده**، **۴ مورد نیمه‌حل**، **۲۵ مورد واقعاً باز یا معوق**

## حل‌شده ولی ثبت‌نشده

اینها را در کد پیاده کردیم و تصمیمش عملاً گرفته شده، اما Doc 08 هنوز «Open» می‌داند:

| مورد                                              | شاهد در کد                                                                                                                                                                                                       |
| ------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Scheduler: Console یا Worker Service              | `src/SchedulerReplay/Program.cs` روی `Host.CreateApplicationBuilder` است، هیچ `BackgroundService`/`IHostedService` ندارد، `--check` و `--replay FIRST LAST` می‌گیرد و خارج می‌شود. یعنی Console.                 |
| Configuration Service ↔ Semantic Registry         | `ConfigurationService` + `ConfigurationValidator` درون‌process هستند و مستقیم با `IKpiVersionCatalog` روی PostgreSQL حرف می‌زنند. سؤال «ارتباط بین containerها» با یک انتخاب درون‌process دور زده شده، بدون ثبت. |
| Presentation validation / chart failure isolation | `ChartHost.tsx` ایزولاسیون خطای هر چارت را کامل پیاده کرده: catch، `unavailable`، Alert، و محتوای معتبر حفظ می‌شود. نیمه‌ی «کدام خطا کل پاسخ را رد کند» باز مانده.                                               |
| Frontend authentication                           | `account-session.ts` + loader در `AppRouter.tsx` سمت فرانت را هم وصل کرده. Doc فقط می‌گوید «local prototype uses Keycloak».                                                                                      |
| Credential/token storage                          | سیاست مشخص پیاده شده: کوکی HttpOnly، SameSite=Lax، ۲ ساعت مطلق، بدون sliding، `SaveTokens = false`، antiforgery header. این یک تصمیم واقعی است که در Doc 08 ثبت نشده.                                            |
| Access Projection Matrix                          | `AccessPolicy.cs` ماتریس کامل read را کد کرده: Metrics، WorkloadTotals، Workflow (فقط Senior)، Workload (فقط TeamSupervisor)، SalesTarget، ReportPackage، ArchiveReference.                                      |
| OTLP protocol                                     | `AddOtlpExporter()` بدون آرگومان، پورت ۴۳۱۷ در `.env.example` و compose. عملاً gRPC انتخاب شده.                                                                                                                  |
| Dashboard design gate                             | داشبورد Senior ساخته شده (`features/dashboard/senior/*`) و MD-D02.3-A تأیید شده. این ردیف با Management Center قاطی شده که هنوز نیست.                                                                            |

## ثبت‌شده ولی پیاده‌نشده

- **ADR-0021 / «Resolved: one image, one docker run»**: در ریشه پروژه `Dockerfile` وجود ندارد. `deploy/Dockerfile` هست با targetها، ولی `docker build -t team_x .` از روت کار نمی‌کند. تصمیم پذیرفته شده، اجرا نشده.
- **Doc 06، خط ۶۸**: «optional observability profile adds `otel-collector`». در `compose.yaml` هیچ سرویس یا profileی به نام otel-collector نیست. `deploy/otel-collector/` فقط `.gitkeep` دارد.
- **ریسک «Frontend wire types drift»**: کنترلش «contract-drift checks» است. هیچ CIای وجود ندارد (`.github` نیست). هیچ OpenAPI artifact هم تولید نشده و `shared/api/` خالی است.
- **ریسک «production security headers»**: هیچ CSP یا security header در کد نیست.

## ریسک‌هایی که در کد بالفعل شده‌اند

این دو مورد از همه مهم‌ترند، چون ریسک دیگر تئوری نیست:

1. **«Hardcoded behavior fails on hidden data»** با `AccessPolicy.cs` محقق شده: `assignment is { Role: ManagementRole.UnitManager, ScopeId: "U_SAL" }`. یعنی دسترسی SalesTarget به شناسه واحد دیتاست هاردکد شده. `deploy/replay-command-grants.json` هم با `"version": "development-provisional-v1"` و grantهای مخصوص همین دیتاست است (IN01 روز ۶۲، IN05 روز ۷۵، IN06 روز ۷۸).
2. **«Deferred Modern code increases Classic load»**: `@xyflow/react` در `dependencies` است، نه `devDependencies`. یعنی در حالی که تصمیم renderer باز است، این کتابخانه در باندل production می‌رود. Three.js درست حذف شده، ولی xyflow نه.

## درباره GitHub issues

یک نکته که باید بدانی: هم‌اکنون drift دوطرفه است. Doc 08 به Issue #20 لینک می‌دهد، ولی issueهای #23 و #24 در GitHub باز هستند و در Doc 08 هیچ ردی ندارند. پس قبل از مهاجرت، باید یکی را canonical اعلام کنیم، وگرنه دو لیست ناهمگون نگه می‌داریم.

همچنین سرتیتر جدول «Open decisions» است ولی ۶ ردیف داخلش صریحاً «Resolved» هستند. همین باعث می‌شود شمارش دستی گمراه‌کننده باشد.

## سؤال‌ها

1. **canonical کدام است؟** Doc 08 مرجع تصمیم بماند و GitHub فقط برای کارهای اجرایی issue بگیرد، یا برعکس: هر ردیف باز یک issue شود و Doc 08 فقط index باشد؟
2. **گرانولاریتی issueها:** ۲۵ issue جدا (هر تصمیم یکی)، یا گروه‌بندی موضوعی (مثلاً یک issue برای کل قرارداد Presentation، یکی برای concurrency، یکی برای retention)؟
3. آیا همین حالا #23 و #24 را به Doc 08 اضافه کنیم تا drift بسته شود؟

هیچ فایلی را تغییر ندادم. اگر بگویی، گزارش را به‌صورت فایل هم می‌نویسم یا لیست issueها را با متن آماده برای `gh issue create` درمی‌آورم.
