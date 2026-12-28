# Snapstagram

A social media web app built with ASP.NET Core 10 (Razor Pages, API controllers, SignalR) and Entity Framework Core backed by SQL Server.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Docker (for local SQL Server)

## Running Locally

Start SQL Server with Docker Compose and wait for it to become ready:

```bash
docker compose up -d --wait
```

Restore packages and local tools (including `dotnet-ef`), apply migrations, and start the app:

```bash
dotnet restore
dotnet tool restore
dotnet ef database update
dotnet run
```

The app runs on `http://localhost:5053` (or `https://localhost:7205` with the `https` launch profile).

A default administrator account is seeded on first migration:
- **Email:** `admin@snapstagram.com`
- **Password:** `Admin123!`

## Endpoints & Diagnostics

- **Health check:** `GET /health` checks application liveness and EF Core database connectivity. Returns `200 OK` when healthy and `503 Service Unavailable` if degraded or unable to reach the database.
- **OpenAPI & Swagger UI (Development only):**
  - OpenAPI JSON: `GET /openapi/v1.json`
  - Swagger UI: `/swagger`

## Running Tests

The test suite (`Snapstagram.Tests`) uses xUnit and `WebApplicationFactory` with an isolated in-memory SQLite database, so you do not need SQL Server running to execute tests:

```bash
dotnet test
```

## Useful Commands

```bash
# Hot reload during development
dotnet watch run

# Stop SQL Server (keeps data volume)
docker compose down

# Wipe database volume and start fresh
docker compose down -v
```
