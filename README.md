# GarmentsPOS

Point of Sale and business management system for garment retail: catalog with size/colour variants, purchasing and supplier portal, goods receiving with inspection, warehouse inventory, POS checkout, payments, returns, cash registers, expenses and reports, with five role-based areas (Admin, Manager, Sales Employee, Inventory Officer, Supplier).

> **Status:** foundation phase. See [DEVELOPMENT_PROGRESS.md](DEVELOPMENT_PROGRESS.md) and [TASK_BACKLOG.md](TASK_BACKLOG.md).

## Tech stack

ASP.NET Core MVC (.NET 10 LTS) · EF Core 10 · ASP.NET Core Identity · SQL Server 2022 · Bootstrap 5 · Chart.js · xUnit v3

## Prerequisites

- .NET SDK 10.0.100 or later in the 10.0 band (`dotnet --list-sdks`)
- Docker Desktop (SQL Server runs in a container; needed from the database task FND-03 onward)

## Getting started

```bash
git clone https://github.com/trrahad007/GarmentsPOS.git
cd GarmentsPOS
dotnet build GarmentsPOS.slnx
dotnet test --solution GarmentsPOS.slnx
dotnet run --project src/GarmentsPOS.Web
```

Then open the URL printed in the console. `GET /health` returns `Healthy` when the host is up.

Database setup, migrations and development login accounts will be documented here as they are added (FND-03 to FND-08).

## Repository layout

| Path | Contents |
|---|---|
| `src/GarmentsPOS.Domain` | Entities, enums, business rules (no dependencies) |
| `src/GarmentsPOS.Application` | Feature services, DTOs, interfaces |
| `src/GarmentsPOS.Infrastructure` | EF Core, Identity, seeding, numbering, exports |
| `src/GarmentsPOS.Web` | MVC host, role areas, views, static assets |
| `tests/` | Unit and integration tests |
| `docs/` | Architecture, database design, workflows, permissions, roadmap |

## Documentation

- [Project architecture](docs/PROJECT_ARCHITECTURE.md)
- [Database design](docs/DATABASE_DESIGN.md)
- [Business workflows](docs/BUSINESS_WORKFLOWS.md)
- [Roles and permissions](docs/ROLE_PERMISSIONS.md)
- [Development roadmap](docs/DEVELOPMENT_ROADMAP.md)
