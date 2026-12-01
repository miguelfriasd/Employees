# Employees

> **This repo's compose files are for development.** Production runs from the KS server repo (`../server/apps/employees/compose.yml`):
> released images, real Authentik sign-in. Don't run both at once (same container names and ports).
> See "What runs where" in `../server/README.md`.


Standalone service that owns employee records. Employees are registered and updated by importing
the HR Excel file; other apps can read them from its API, and ALAS reads its table directly (shared database, below).

- ASP.NET Core (.NET 10) minimal API + EF Core + SQL Server, in `src/Employees.Service/`
- A single-page UI served by the same service (`wwwroot/index.html`): upload the file, see totals,
  search and filter the list.

## Run

```bash
./scripts/dev-setup.sh            # once: creates secrets/db_password and secrets/api_key (git-ignored)
docker compose up -d --build     # UI + API: http://localhost:5107, SQL Server: localhost:1436 (database PLANT_HR, login `sa`)
dotnet test Employees.slnx
```

By default the stack starts its own SQL Server container (profile `local-db`, set by `COMPOSE_PROFILES` in `.env`). To use another server,
e.g. PLANT_HR, edit `.env`: remove the `COMPOSE_PROFILES` line, set `DB_HOST`, `DB_PORT`, `DB_NAME`, `DB_USER` (and
`DB_TRUST_SERVER_CERTIFICATE=false` if its certificate is valid), and put that login's password in `secrets/db_password`. The schema scripts are then
the database owner's job. Set the same values in `../ALAS/.env`.

For local development without Docker, start SQL Server (`docker compose up -d db-init`) and
`dotnet run --project src/Employees.Service` (Development settings point at `localhost:1436`).

## Excel import

`POST /api/employees/import` (multipart, field `file`, `.xlsx`, max 10 MB; the header
`X-Requested-With` is required) reads the first worksheet, row 1 being the header. Columns are taken
by position and renamed:

| Excel column | Source header         | Field           |
|--------------|-----------------------|-----------------|
| A            | Numero de Empleado    | Employee Number |
| B            | Nombre Completo       | Full Name       |
| F            | DEP                   | Department      |
| G            | AREA                  | Area            |
| H            | Linea                 | Line            |
| I            | Procesos              | Processes       |
| K            | Fecha Ingreso         | Hire Date       |

All other columns are ignored and never stored. Values are trimmed.

- Employee Number is the key: an unknown number creates an employee, a known one is updated when
  any field differs, an identical row counts as unchanged.
- Employees missing from the file are **not** deleted.
- Rows with a missing or non-numeric number, a missing name, or a number already used earlier in the
  file are skipped and reported by row in the response; the rest of the file is still imported.

Response: `{ created, updated, unchanged, errors: [{ row, message }] }`.

## API

| Method | Path                      | Description                                                       |
|--------|---------------------------|-------------------------------------------------------------------|
| GET    | `/api/employees`          | Paged list: `search` (number, name, area, line, process), `department`, `page`, `pageSize` (max 200) |
| GET    | `/api/employees/summary`  | Total, counts per department and line, last update time           |
| GET    | `/api/employees/structure`| Areas with their lines and head counts (about 3 KB), so other apps learn how the plant is organised without reading every employee. Lines can be empty or `No Aplica`; callers decide what counts. |
| POST   | `/api/employees/import`   | Excel import (above)                                              |
| GET    | `/health`                 |                                                                   |

## Sign-in (Authentik)

Users sign in through the KS server's Authentik with OpenID Connect, exactly like ALAS and MIS: the service is the confidential
client (`Oidc__Authority`, `Oidc__BackchannelOrigin`, client secret from `/run/secrets/Oidc__ClientSecret`), the browser only holds an
encrypted HttpOnly cookie (`employees_session`, keys in the database), and the session is re-checked with Authentik every few minutes, so a
deactivated user or a group change takes effect quickly. Roles are Authentik groups:

| Group | Can |
|---|---|
| `Employees Admins` | read, and import the Excel file |
| `Employees Users` | read only |

Users in neither group can't open the app (the Authentik application is bound to those two groups). The Authentik side lives in the
server repo: `infra/blueprints/ks.yaml` (groups, provider `employees`, application, redirect URIs on `:8445`) and `apps/employees/compose.yml`.

- **Secrets are files, never defaults.** The database password and the API key are files in `secrets/` (`scripts/dev-setup.sh`), mounted at
  `/run/secrets/` and read as configuration; production does the same from the server repo. Nothing secret lives in the compose file, `.env`
  or `appsettings`. For `dotnet run` outside Docker the Development settings read `secrets/db_password`.
- **Other apps don't sign in.** They send the shared key in `X-Api-Key` (`Auth__ApiKey`, a secret file in production:
  `scripts/secret.sh employees api_key --generate` in the server repo). ALAS no longer uses it (it reads the table), so it is only for any
  other consumer of the API. The key can read
  (`/api/employees`, `/summary`, `/structure`) and nothing else: never the import, and it is not a session.
- **Without a session or key** every `/api` call is a 401. The page, `/health` and the sign-in redirects stay open; the page sends you to Authentik.
- **Writes** need the `X-Requested-With` header (CSRF), except sign-out, which is a plain form post. `returnUrl` only ever accepts a path on this site.
- **Development without Authentik:** `docker compose up -d --build` signs everyone in as a mock user (`DevUser`, an Employees Admin;
  `DEV_USER_GROUP="Employees Users"` makes it read-only). Any other environment refuses to start without `Oidc:Authority`.
- **Behind the server's local Authentik:** `(cd ../server && scripts/dev.sh up)`, then
  `docker compose -f docker-compose.yml -f docker-compose.ks.yml up -d --build`, and open https://127.0.0.1:8445 as `alice` / `alice`
  (Employees Admins) or `bob` / `bob` (Employees Users).
- **"Can't reach Authentik" after `dev.sh up`:** the server stack publishes ports 80, 443 and 8440-8460, so it can't run next to another
  local Authentik (e.g. another project's) holding 80/443. If Traefik started while they were taken, Docker never published its ports
  (`docker port infra-traefik-1` prints nothing) even though it shows as healthy. Stop the other stack, then in the server repo run
  `(cd infra && SERVER_IP=127.0.0.1 docker compose -f compose.yml -f compose.dev.yml up -d --force-recreate traefik)`.

## Database: shared, no migrations

The database is SQL Server (`PLANT_HR`, schema `app`), shared with ALAS (one database, one login). ALAS reads the `employees` table directly and keeps its own tables
beside it, so this service does **not** create or alter anything at start and has no EF migrations.

- **The schema is a file**: `scripts/employees-schema.sql` (idempotent: it only creates what is missing). The dev compose runs it (the `db-init` service creates `PLANT_HR` and applies it, safe to repeat); on an existing one, or on a database owned by someone else, run it as the owner:
  `sqlcmd -I -b -d PLANT_HR -i scripts/employees-schema.sql` (`-I` matters: the filtered indexes need QUOTED_IDENTIFIER). Then ALAS's (`../ALAS/scripts/apply-schema.sh`, in dev).
- **A model change** is an edit to that file plus the matching `ALTER` statements for the database owner. `dotnet ef dbcontext script
  --project src/Employees.Service` (set `DataProtection__KeysPath` to any directory) prints the full current schema to compare. ALAS maps
  this table (`employee_number`, `full_name`, `area`, `line`, ... and `id`, which its attendance records point at), so renaming or
  retyping those columns breaks ALAS: change them together.
- **The service's login needs** `SELECT, INSERT, UPDATE` on `app.employees`, nothing else. Old databases may still
  hold the `data_protection_keys` and `__EFMigrationsHistory` tables from before; nothing reads them and they can be dropped.
- **Dates** are `datetime2` holding UTC (`UtcDateTimeConverter` marks them UTC when read). The connection is encrypted; set
  `ConnectionStrings:Database:TrustServerCertificate=true` only for a server whose certificate isn't signed by a CA the container trusts (the dev
  container's is self-signed). The Docker image needs ICU (`icu-libs`): Microsoft.Data.SqlClient doesn't run in alpine's invariant mode.
- **Session cookie keys are files, not rows**: `DataProtection:KeysPath` (the `keys` volume at `/keys` in Docker; `.keys/` for `dotnet
  run`, git-ignored), because a key ring in a database ALAS can read would let it read these too. Losing the volume only signs everyone out.

## Not done yet

- The compose file is dev-shaped (ports published); production runs from the server repo (`apps/employees/compose.yml`).
