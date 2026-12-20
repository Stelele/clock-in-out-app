# Clock-in backend

## Run

```bash
dotnet run --project ClockIn.Api
```

## Admin auth (pilot)

Admin accounts and the JWT signing key come from the `Auth` configuration section.
Defaults live in `ClockIn.Api/appsettings.json`:

| Setting | Default |
|---|---|
| `Auth:SigningKey` | `dev-only-clock-in-pilot-signing-key-change-me-2026` |
| `Auth:Issuer` / `Auth:Audience` | `ClockIn.Api` |
| `Auth:TokenLifetimeHours` | `12` |
| Head account | `head` / `head-pilot-2026` |
| Deputy account | `deputy` / `deputy-pilot-2026` |

Override any value with environment variables (double underscore is the section
separator):

```bash
Auth__SigningKey=...
Auth__Admins__0__Username=head
Auth__Admins__0__Password=...
Auth__Admins__1__Username=deputy
Auth__Admins__1__Password=...
```

Log in with `POST /api/auth/login` and `{ "username": "...", "password": "..." }`; the
response is `{ "token": "...", "username": "...", "role": "admin" }`. Send
`Authorization: Bearer <token>` to protected endpoints:
`/api/dashboard/today`, `/api/sheet`, `/api/staff`, `/api/corrections`,
`/api/staff/import`, and `/api/staff/import/confirm`.

Public endpoints: `/health`, `/api/auth/login`, `/api/punches`, and
`/api/staff/lookup?ec=...`.

Change the signing key and passwords before any real deployment.
