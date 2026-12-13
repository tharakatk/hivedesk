# HiveDesk

[![CI](https://github.com/tharakatk/hivedesk/actions/workflows/ci.yml/badge.svg)](https://github.com/tharakatk/hivedesk/actions/workflows/ci.yml)

A booking system for coworking spaces, built as a **modular monolith** in .NET 10 with a React portal. Members book desks, offices and meeting rooms; admins manage the spaces, check members out and record payments. Checking out issues an invoice automatically.

The domain is small on purpose. The point of the project is the architecture around it:

- **Strict module boundaries.** Each module owns its own PostgreSQL schema and talks to the others only through a published contract. Architecture tests enforce this.
- **Hand-rolled CQRS.** A small dispatcher with a validation and logging pipeline, with no MediatR.
- **A transactional outbox per module.** Integration events commit atomically with the state change, and handlers are idempotent.
- **Correctness in the database as well as the code.** A PostgreSQL exclusion constraint makes double-booking impossible under concurrency, and a test proves it.
- **Real auth.** Keycloak (OIDC) issues the tokens: the portal uses Authorization Code + PKCE and the API validates JWTs with role-based policies.
- **Observable.** OpenTelemetry traces, metrics and logs go to the Aspire dashboard.

## Architecture

```mermaid
flowchart LR
    portal["React portal<br/>(apps/portal)"] -- "JWT (Keycloak)" --> api

    subgraph api["HiveDesk.Api (host)"]
        direction LR
        spaces["Spaces module<br/>schema: spaces"]
        bookings["Bookings module<br/>schema: bookings"]
        billing["Billing module<br/>schema: billing"]
    end

    bookings -- "ISpacesApi<br/>(sync, in-process)" --> spaces
    spaces -. "SpaceDeactivated<br/>(outbox event)" .-> bookings
    bookings -. "BookingCompleted<br/>(outbox event)" .-> billing

    api --> pg[(PostgreSQL)]
    api --> otel["Aspire dashboard<br/>(OTLP)"]
    portal -- "OIDC + PKCE" --> kc["Keycloak"]
```

| Module | Owns | Publishes | Consumes |
|---|---|---|---|
| **Spaces** | The catalogue of spaces and their prices | `ISpacesApi` (sync), `SpaceDeactivatedIntegrationEvent` | nothing |
| **Bookings** | Reservations, from booking to check-out | `BookingCompletedIntegrationEvent` | `ISpacesApi`, `SpaceDeactivated` (cancels upcoming bookings) |
| **Billing** | Invoices and payments | nothing | `BookingCompleted` (issues an invoice) |

### Project layout

```
backend/
  src/
    BuildingBlocks/         Result type, CQRS dispatcher + pipeline, outbox, module plumbing
    Modules/
      Spaces/               HiveDesk.Modules.Spaces (+ .Contracts)
      Bookings/             HiveDesk.Modules.Bookings (+ .Contracts)
      Billing/              HiveDesk.Modules.Billing
    Bootstrapper/
      HiveDesk.Api/         Composition root: auth, OpenAPI, telemetry, health, migrations
  tests/
    HiveDesk.UnitTests/           Domain rules, dispatcher pipeline, claims mapping
    HiveDesk.ArchitectureTests/   Module boundaries (NetArchTest + reflection)
    HiveDesk.IntegrationTests/    Full HTTP flows against real PostgreSQL (Testcontainers)
frontend/                   pnpm workspace
  apps/portal/              React 19 + Vite SPA
  packages/api-client/      Typed API client and error model (with tests)
  packages/ui/              Shared components and theme
local-dev/                  Docker Compose: PostgreSQL, Keycloak (realm import), Aspire dashboard
```

Within a module, code is grouped by what it does:

- `Domain/`: aggregates, invariants and domain events. No EF Core and no ASP.NET.
- `Features/`: commands, queries, validators and handlers.
- `Infrastructure/`: the DbContext, mappings and migrations.

Only the module class (`SpacesModule` and so on) is public. Everything else is `internal`, and a test checks that.

## Design decisions

| Decision | Why |
|---|---|
| Modular monolith, not microservices | One deployable and one database server, but with service-grade boundaries. A module can be extracted later by swapping its in-process contract for HTTP or a message bus; callers don't change. |
| Schema per module, one migrations history per module | No module can join against another's tables, and each module's migrations evolve independently. |
| Contracts projects | A module may reference another's `*.Contracts` (interfaces, DTOs, integration events) but never its implementation. This is enforced at compile time (project references) and in tests (architecture rules). |
| Domain events → integration events at save time | Aggregates raise internal domain events. `ModuleDbContext.SaveChangesAsync` maps the public ones into the module's outbox **in the same transaction**, so an event is published if and only if the change commits. |
| Outbox with at-least-once delivery | A background processor per module publishes pending messages and retries failures up to a limit. Handlers are idempotent: Billing checks first and has a unique index on `BookingId`. |
| `Result<T>` instead of exceptions for expected failures | Handlers return validation, not-found, conflict or forbidden results. One extension maps them to RFC 9457 problem details. Exceptions are reserved for bugs. |
| Static abstract `IResultFactory<T>` | The validation behaviour can build a failed `Result` or `Result<T>` generically, without reflection. |
| Overlap check in the handler **and** an exclusion constraint | The handler gives a friendly early error, and `EXCLUDE USING gist (space_id WITH =, tstzrange(starts_at, ends_at, '[)') WITH &&)` is the guarantee. A violation maps to the same `409 slot_taken`. |
| Rate snapshot on the booking | Changing a space's price doesn't change existing bookings or the invoices that come from them. |
| `TimeProvider` everywhere | Domain rules ("must start in the future", "can't check out before start") are testable, and integration tests move a fake clock forward. |
| Keycloak roles flattened by a claims transformation | Keycloak nests realm roles in `realm_access.roles`. They become standard role claims, so the `admin` and `member` policies are plain ASP.NET Core authorization. |

## Running it locally

Prerequisites: .NET 10 SDK, Node 22+ with pnpm, and Docker.

```bash
# 1. Infrastructure: PostgreSQL, Keycloak (with the hivedesk realm), Aspire dashboard
docker compose -f local-dev/docker-compose.yml up -d

# 2. API on http://localhost:5177 (migrations run on startup in Development)
dotnet run --project backend/src/Bootstrapper/HiveDesk.Api --launch-profile http

# 3. Portal on http://localhost:5173 (proxies /api to the API)
cd frontend && pnpm install && pnpm dev
```

Sign in with one of the demo users from the imported realm. These exist only in the local Keycloak.

| User | Password | Roles |
|---|---|---|
| `ada` | `ada` | admin, member |
| `mo` | `mo` | member |

Other local addresses:

- API reference (Scalar): http://localhost:5177/scalar
- OpenAPI document: http://localhost:5177/openapi/v1.json
- Aspire dashboard (traces, metrics, logs): http://localhost:18888
- Keycloak admin console: http://localhost:8080 (`admin` / `admin`)

## Tests

```bash
dotnet test --solution HiveDesk.slnx         # unit + architecture + integration (needs Docker)
cd frontend && pnpm test                     # api-client tests
```

- **Unit tests** cover:
  - booking rules (duration, alignment, horizon, ownership, cancellation windows);
  - pricing and invoice rounding;
  - the dispatcher and validation pipeline;
  - the Keycloak claims mapping.
- **Architecture tests** fail the build if:
  - a module references another module's implementation;
  - the domain depends on EF Core or ASP.NET;
  - building blocks know about modules;
  - anything other than the module entry point is public.
- **Integration tests** run the real API in memory against PostgreSQL in a container, with header-based test authentication and a fake clock. They cover:
  - authorization (401 and 403);
  - validation problem details;
  - overlap and back-to-back bookings;
  - eight concurrent requests for the same slot, of which exactly one wins;
  - check-out → outbox → invoice;
  - deactivating a space → its upcoming bookings are cancelled.

## Adding a migration

```bash
dotnet tool restore
dotnet ef migrations add <Name> \
  -p backend/src/Modules/Bookings/HiveDesk.Modules.Bookings \
  -s backend/src/Bootstrapper/HiveDesk.Api \
  -c BookingsDbContext -o Infrastructure/Migrations
```

## Tech

- **Backend:** .NET 10, ASP.NET Core minimal APIs, EF Core 10 + Npgsql, FluentValidation, OpenTelemetry, Scalar.
- **Tests:** xUnit v3, Shouldly, NetArchTest, Testcontainers.
- **Frontend:** React 19, Vite, TypeScript, oidc-client-ts, Vitest.
- **Infrastructure:** PostgreSQL 17, Keycloak 26, Aspire dashboard, GitHub Actions.

## License

MIT. See [LICENSE](LICENSE).
