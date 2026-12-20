# Clock-in frontend

Nuxt 4 SPA (`ssr: false`) with `@nuxt/ui` and `@vite-pwa/nuxt`.

## Run

Start the backend first (listens on `http://localhost:5080` per
`backend/ClockIn.Api/Properties/launchSettings.json`):

```bash
dotnet run --project backend/ClockIn.Api
```

Then, from `frontend/`:

```bash
pnpm install
pnpm dev              # http://localhost:3000
```

## Typed API client

`app/lib/types.ts` is generated from the backend's OpenAPI document
(`/openapi/v1.json`). Regenerate it with the backend running:

```bash
pnpm generate:api
```

Override the backend URL with `API_URL` (default `http://localhost:5080`).
`app/lib/api.ts` exposes the singleton `getApiClient()` built on `openapi-fetch`.

The frontend reads `runtimeConfig.public.apiBaseUrl`, defaulting to
`http://localhost:5080`; set `NUXT_PUBLIC_API_BASE_URL` to override it.

## Build

```bash
pnpm typecheck
pnpm build
pnpm generate         # static output in .output/public, precached for offline use
```
