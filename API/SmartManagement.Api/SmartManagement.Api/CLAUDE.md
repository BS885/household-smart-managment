# CLAUDE.md

Guidance for Claude Code (and other AI assistants) working in this repository. This document describes what actually exists in the codebase, not an idealized design. Where conventions are inconsistent, that is stated explicitly rather than papered over.

Solution root (`.sln`) is one directory up, at `API/SmartManagement.Api/`. This file lives in the API project itself: `API/SmartManagement.Api/SmartManagement.Api/`.

> Note: the top-level `household-smart-managment/README.md` describes a generic npm `client`/`server` setup. That does not match this backend (no `client`/`server` folders exist) and should not be used for run instructions — see §5.

## 1. Project Overview

A household finance management system ("ניהול חכם למשק הבית"). Confirmed capabilities, based on the controllers and services:

- ASP.NET Core (.NET 9) backend, MySQL via EF Core / Pomelo.
- User authentication (JWT) and role/permission-based authorization.
- Household income and expense tracking (`ExpensesController`, `IncomesController`), with categories (`CategoryController`) and optional file attachments (`FileController`).
- AI-powered transaction categorization: free-text descriptions are classified into a fixed set of seeded Hebrew category names via an external LLM call (`AiService`) — see §4.
- Reports: CSV report emailed on demand (`ReportController` → `send-report`).
- Password reset via email (Resend).

## 2. Architecture

Four projects, clean layered (onion) dependency direction confirmed from `.csproj` `ProjectReference` entries:

- **SmartManagement.Core** — no project references. Contains `Models/` (EF entities), `DTOs/`, `Enums/`, `Repositories/` (interfaces only), `services/` (interfaces only, lowercase folder), `Security/PermissionRequirement.cs`, `Exceptios/` (sic — misspelled folder; only `UserNotFoundException.cs`).
- **SmartManagement.Data** — references Core only. Contains `DataContext.cs` (EF `DbContext`), `Migrations/`, `Repositories/` (concrete implementations).
- **SmartManagement.Service** — references Core only. Contains `Services/` (concrete service implementations, `AuthorizationPolicies.cs`, `PermissionHandler.cs`), `MappingProfile.cs` (AutoMapper). Two classes (`S3Service`, `NoOpS3Service`) live in a separate lowercase `services/` folder/namespace — see §3 inconsistencies.
- **SmartManagement.Api** (this project) — references Core, Data, and Service. Contains `Controllers/`, `Program.cs`, `appsettings*.json`, `Dockerfile`, `.env`/`load-secrets.ps1`. This is the composition root: all DI wiring happens in `Program.cs`.

Data and Service are siblings; neither references the other. There is no cross-dependency between them.

### Dependency Injection

All application services and repositories are registered `AddScoped` in `Program.cs`. The only `AddSingleton` is `IAuthorizationHandler → PermissionHandler`. `DataContext` is registered via `AddDbContext` with Pomelo MySQL. AutoMapper is registered via `AddAutoMapper(typeof(MappingProfile))`.

Notable: `Is3Service` is bound to `NoOpS3Service`, not the real `S3Service` — see §4.

### Repository pattern

One interface per aggregate in `Core/Repositories/`, implemented 1:1 against `DataContext` in `Data/Repositories/`. **There is no generic repository and no Unit of Work** — each repository calls `SaveChangesAsync()` itself. Do not introduce `IGenericRepository<T>` or a UoW abstraction without discussing it first; it would be a departure from the existing pattern.

### Service pattern

Interfaces in `Core/services/`, implementations in `Service/Services/`. Services hold the business logic (category lookup, JWT generation, permission checks, calling other services), depend on repository interfaces, `IMapper`, and (inconsistently — see §3) `ILogger<T>`. Controllers stay thin and delegate to services.

### Typical request flow

Controller → Service interface → Repository interface → `DataContext` (EF Core / MySQL). Example — `POST api/Expenses`:

1. `ExpensesController.AddExpense` reads the user id from the JWT, calls `IAiService.GetCategoryFromDescription(...)` to classify the description, then calls `IExpenseAndIncomeService.AddExpenseOrIncomeAsync(...)`.
2. `ExpenseAndIncomeService` optionally creates a `TransactionDocument` via `ITransactionDocumentService`, resolves the category via `ICategoryRepository`, and calls `IExpenseAndIncomeRepository.AddExpenseOrIncomeAsynce(...)` (method name has a typo — "Asynce").
3. The repository calls `_context.ExpensesAndIncomes.AddAsync(...)` then `SaveChangesAsync()`.

This Controller → Service → Repository → DbContext shape is representative of nearly every endpoint in the API.

## 3. Coding Conventions

**Not consistent across the codebase in several areas — read this before assuming a rule applies uniformly.**

- **async/await**: Mostly consistent (`async Task<...>` throughout). Known exceptions: `UserRepository.AddUser` is synchronous (`SaveChanges`, not `SaveChangesAsync`) while every sibling method in the same class is async; `AuthService.Login` calls `_userRepository.UpdateUserLogin(user);` without `await` despite it returning a `Task`.
- **Naming**: Interfaces are consistently `I`-prefixed and private fields are consistently `_camelCase`. However, several file names do not match the type declared inside them: `IuserRepository.cs` → `IUserRepository`, `PermissionWithRolsDto.cs` → `PermissionWithRolesDto`, `ExpenseDtoReq.cs` → `ExpenseAndIncomeDtoReq`, `IncomeController.cs` → class `IncomesController`, `ReporController.cs` → class `ReportController`, `EmailSenderservice.cs` → `EmailSenderService`. When referencing these types, search by type name, not file name.
- **Controllers**: All use `[ApiController]` + `[Route("api/[controller]")]`. Base class is **not standardized** — some inherit `Controller`, others `ControllerBase`, with no shared base API controller. `[Authorize]` usage is also inconsistent: some controllers apply it at class level, some apply per-action policies, and two controllers (`FileController`, `S3Controller`) have **no authorization at all**. Do not assume a new controller's auth requirement from a single example — check similar existing controllers and flag ambiguity rather than guessing.
- **Services**: Depend on repository interfaces, `IMapper`, and (where present) `ILogger<T>`. Business logic lives here, not in controllers or repositories.
- **Repositories**: One per aggregate, injected with `DataContext` and (inconsistently) `ILogger<T>`. No generic repository (see §2).
- **DTOs**: Live in `Core/DTOs/`. No consistent suffix/prefix scheme beyond ending in `Dto`/`DtoReq`/`DtoRes` in most (not all) cases.
- **AutoMapper**: Used, single profile at `SmartManagement.Service/MappingProfile.cs`, registered once in `Program.cs`. New mappings should be added to this profile, not scattered.
- **Validation**: Not consistent across the codebase. Only two DTOs (`RegisterUserDto`, `CategoryDto`) use DataAnnotations. Only `CategoryController` explicitly checks `ModelState.IsValid`; most controllers rely on ad-hoc manual null/empty checks inside services, or let exceptions propagate. No FluentValidation is used.
- **Error handling**: No global exception-handling middleware exists. Every controller action wraps its own body in `try/catch`, and the caught exception types and response shapes differ per action (raw string, `{ Message = ... }`, `{ message, details }`, etc.) — not standardized. Only one custom exception type exists in the whole solution (`Core/Exceptios/UserNotFoundException.cs`); elsewhere generic `Exception`/`ApplicationException`/`InvalidOperationException`/`ArgumentException`/`KeyNotFoundException` are used interchangeably.
- **Logging**: `ILogger<T>` with console/debug providers only (no Serilog). Roughly half the controllers and about half the repositories inject and use `ILogger<T>`; the rest use nothing, or stray `Console.WriteLine` calls. Log/exception message language is also mixed — English and Hebrew appear interchangeably, sometimes within the same class.
- **API response format**: Not standardized. No `ApiResponse<T>` envelope exists. Responses are raw model objects, anonymous objects, or plain strings depending on the controller/action.

**When adding new code**: match the pattern of the nearest similar existing file rather than inventing a new one. If two existing patterns conflict (e.g. `Controller` vs `ControllerBase`, logged vs unlogged), prefer the one used by the file(s) you are directly extending, and don't attempt to reconcile the inconsistency as part of an unrelated task.

## 4. Technology Stack

Confirmed present (`net9.0` target across all four projects):

- **ASP.NET Core / .NET 9**
- **Entity Framework Core** (`Microsoft.EntityFrameworkCore` 8.0.13 / abstractions 9.0.3 — versions are not consistently pinned) with **Pomelo.EntityFrameworkCore.MySql** (8.0.3) as the MySQL provider.
- **JWT Bearer Authentication** (`Microsoft.AspNetCore.Authentication.JwtBearer`), token generated in `AuthService.GenerateJwtToken`.
- **Policy-based authorization** via `AuthorizationPolicies.cs` (7 named policies: `Roles.Permission`, `Users.UpdateRole`, `Users.Create`, `Users.Delete`, `Users.Update`, `Users.AddAdmin`, `Category.Manage`).
- **PermissionRequirement / PermissionHandler** — `Core/Security/PermissionRequirement.cs` (`IAuthorizationRequirement`) + `Service/Services/PermissionHandler.cs` (`AuthorizationHandler<PermissionRequirement>`, checks `"Permission"` claims), registered as a singleton.
- **AutoMapper** (`AutoMapper.Extensions.Microsoft.DependencyInjection`), single profile.
- **Docker** — `Dockerfile` (multi-stage, `dotnet/sdk:9.0-alpine` → `dotnet/aspnet:9.0-alpine`, non-root user) and `compose.yaml` in this project root.
- **AWS S3** — SDK referenced (`AWSSDK.S3`) and a real `S3Service : Is3Service` implementation exists, **but DI currently binds `Is3Service` to `NoOpS3Service`**, and the AWS client registration in `Program.cs` is commented out ("AWS integration is currently disabled for local testing"). Effectively, S3 upload/download-URL endpoints in `S3Controller` are live routes returning no-op results under the current configuration.
- **AWS Textract** — SDK referenced (`AWSSDK.Textract`) and real usage exists in `S3Service.ExtractTextFromFileAsync`, but for the same reason as above (`NoOpS3Service` is what's actually wired), text extraction is currently disabled/dead in the running application.
- **External AI categorization service** — `AiService` (`IAiService`) makes a raw `HttpClient` call. Per `.env.example`, this targets **Google Gemini** (`gemini-2.5-flash`), not OpenAI, despite using an OpenAI-chat-completions-shaped request/response format. It classifies free-text descriptions into the seeded Hebrew category set.
- **Resend** — active email implementation (`EmailSenderService` uses `IResend`/`ResendClient`), used for password reset and report emails.
- **SendGrid** — package is referenced in the `.csproj` but has **zero code usage** anywhere in the solution. Do not assume it is wired up; treat it as a dead dependency unless asked to activate it.

Not present: Swashbuckle/Swagger (only `Microsoft.AspNetCore.OpenApi`, dev-only), FluentValidation, Serilog, any backend test framework.

## 5. Running the Project

```
dotnet restore
dotnet build
dotnet run
```

Local secrets are managed via `.env` (see `.env.example` for required keys) and loaded into `dotnet user-secrets` by `load-secrets.ps1`. `appsettings.json` / `appsettings.Development.json` / `appsettings.Production.json` intentionally do **not** contain secret values (JWT key, AWS credentials, Resend API key, AI API key, DB connection string) — those must come from user-secrets or environment variables.

Docker: `Dockerfile` and `compose.yaml` exist in this directory (`docker build` / `docker compose up --build`), but there is no bundled MySQL service — the database must be provided externally via connection string.

Migrations: standard EF Core tooling against `DataContext`, e.g. `dotnet ef database update` (`Microsoft.EntityFrameworkCore.Tools` is referenced in this project).

TODO: Add automated tests. No test project exists anywhere in the repository (verified — only default Angular CLI `.spec.ts` scaffolds exist under the Angular client, unrelated to this API).

## 6. Protected Areas

Do not modify without explicit approval:

- `.env`, `.env.example`
- `load-secrets.ps1`
- API keys and secrets of any kind
- `appsettings.json`, `appsettings.Development.json`, `appsettings.Production.json`
- Existing files under `SmartManagement.Data/Migrations/` — never edit or delete an existing migration; only add new ones via `dotnet ef migrations add`.

## 7. Working Guidelines

- Before making architectural changes or modifying more than 3 files, present a plan and wait for approval.
- Follow the existing code style and conventions in the specific area you're touching, even where they differ from another part of the codebase (see §3) — do not silently standardize on your own preferred pattern.
- Do not refactor unrelated code while implementing a feature. This codebase has many known naming/consistency issues (§3, §2) — fixing them is out of scope unless explicitly requested.
- Do not change existing conventions (auth style, response shape, logging, error handling) without approval, even when a more consistent alternative is obvious.
- Pay attention to Hebrew business-domain data: category names/descriptions are seeded in Hebrew (`DataContext.OnModelCreating`), the AI categorization prompt and expected output are Hebrew, and several controllers/services return Hebrew user-facing strings (e.g. `Forbid` messages) and Hebrew log/exception text. Do not assume all strings should be English — check the surrounding code's language before adding new user-facing or log text.
- Both a React client (`household-smart-managment/React`) and an Angular client (`household-smart-managment/Angulare`) are supported by this API — CORS in `Program.cs` explicitly allows both local dev and deployed origins for each. Do not change the CORS policy without approval.
- Two areas currently have no authorization applied (`FileController`, `S3Controller`) and AWS S3/Textract are wired to a no-op implementation rather than the real one — do not assume these are intentionally "safe by design"; treat them as existing state to flag/confirm with the user before relying on or changing their behavior.
- If requirements are ambiguous, ask rather than assume — especially given how many areas of this codebase already have more than one competing pattern (§3).
- When more than one existing implementation could serve as the model for new code, state which one you chose to follow and why, referencing the specific class/file.

## 8. Development Workflow

- Before writing new code, search the codebase for a similar existing implementation (a comparable controller action, service method, repository query, or DTO) and follow its shape rather than designing from scratch.
- Reuse existing services, repositories, DTOs, helpers, and utility methods instead of duplicating functionality that already exists.
- Prefer extending an existing pattern (e.g. adding a method to an existing service/repository) over introducing a new one.
- Keep changes small and scoped to the requested task; don't touch files that aren't necessary for it.
- Preserve backward compatibility (method signatures, routes, response shapes) unless the user explicitly asks for a breaking change.
- If more than one reasonable implementation approach exists, present the options with tradeoffs and wait for the user's choice before writing code.

## 9. Project Structure

Only the folders that carry real responsibility are listed; see §2 for how they relate to each other.

- **SmartManagement.Core** — `Models/` (EF entities), `DTOs/`, `Enums/`, `Repositories/` (interfaces only), `services/` (interfaces only), `Security/` (`PermissionRequirement.cs`), `Exceptios/` (sic — custom exceptions).
- **SmartManagement.Data** — `DataContext.cs` (EF `DbContext`), `Migrations/`, `Repositories/` (concrete implementations).
- **SmartManagement.Service** — `Services/` (concrete service implementations, `AuthorizationPolicies.cs`, `PermissionHandler.cs`), a separate lowercase `services/` folder (`S3Service`, `NoOpS3Service` — see §3), `MappingProfile.cs`.
- **SmartManagement.Api** (this project) — `Controllers/`, `Program.cs` (composition root / all DI wiring), `Properties/launchSettings.json`, `appsettings*.json`, `.env` / `load-secrets.ps1`, `Dockerfile` / `compose.yaml`.

## 10. Build Checklist

Before considering any task complete:

- [ ] Solution builds successfully (`dotnet build`).
- [ ] No new compiler warnings introduced.
- [ ] No unused `using` statements.
- [ ] Formatting is consistent with the surrounding code.
- [ ] No leftover/unnecessary TODO comments.
- [ ] No unrelated file changes included in the diff.

## 11. Git Guidelines

- Never commit unless explicitly asked to.
- Never rewrite git history (no force-push, no amending or rebasing existing commits) unless explicitly asked to.
- Never modify files unrelated to the requested change.
- Keep commits focused on a single logical change.

## 12. Dependency Guidelines

- Reuse existing NuGet packages already referenced in the relevant project instead of adding a new one for overlapping functionality.
- Do not introduce new dependencies, frameworks, or libraries (e.g. a validation library, a different ORM helper, a logging framework) without approval — even a well-known/standard choice.
- Prefer existing infrastructure (existing services, the existing `HttpClient` usage pattern in `AiService`, the existing AutoMapper profile) over adding a new abstraction layer.

## 13. EF Core Guidelines

- Follow the existing repository pattern (§2): one repository interface per aggregate, injected `DataContext`, implementation calls `SaveChangesAsync()` itself.
- Do not introduce a generic repository (`IGenericRepository<T>`) or a Unit of Work abstraction — this has been deliberately avoided so far (§2).
- Keep queries readable; prefer explicit LINQ over clever one-liners.
- Avoid unnecessary eager loading — only `.Include()` navigation properties the caller actually uses.
- Never edit or delete an existing file under `Migrations/`; only add new migrations (§6).

## 14. API Design Guidelines

- Follow the conventions of the nearby/similar controller you're extending (§3) — note that base class, `[Authorize]` style, and response shape already vary across controllers, so match the specific one you're touching rather than the solution as a whole.
- Reuse an existing DTO when its shape already fits; only add a new one when nothing existing does.
- Keep the response format consistent with the surrounding endpoints in that controller — there is no solution-wide standard yet (§3).
- Do not change existing endpoint routes, request/response contracts, or status codes without approval.

## 15. Known Technical Debt

Left intentionally as-is — do not "fix" any of the following as part of unrelated work:

- Mixed `Controller` / `ControllerBase` base classes across controllers.
- Mixed async/sync implementations (e.g. `UserRepository.AddUser` is sync; `AuthService.Login` has an un-awaited call).
- No global exception-handling middleware; per-action `try/catch` with inconsistent response shapes.
- No standardized API response envelope.
- Mixed logging usage (`ILogger<T>` vs. none vs. stray `Console.WriteLine`); mixed English/Hebrew log and exception text.
- File/class/folder naming inconsistencies (§3).
- `FileController` and `S3Controller` have no authorization.
- AWS S3/Textract wired to `NoOpS3Service`, not the real implementation (§4).
- `SendGrid` package referenced but unused (§4).
- `AuthService.Login` compares passwords as plaintext (`user.Password == loginRequest.Password`) — no hashing is applied anywhere in the login/registration path. This is a security gap, not just a style inconsistency; treat any change here as a security-sensitive architectural change requiring explicit approval (§7).

## 16. AI Assistant Rules

When asked to implement a feature:

- Read all relevant files before making changes.
- Never modify code you have not inspected.
- Prefer understanding the surrounding code over making assumptions.
- If an implementation detail is unclear, ask instead of guessing.
- When referencing existing patterns, mention the files you based your implementation on.