# Clock-In/Out Pilot Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a working, offline-capable teacher clock-in/out pilot (kiosk punch + head/deputy dashboard + printable daily register + Excel/CSV staff import) backed by an event-sourced .NET API.

**Architecture:** Append-only event store is the source of truth; every punch is an event (`ClockedIn`, `ErrandStarted`, …) on a per-staff-per-day stream. Projectors build read models (today's board, staff list, stats) updated in the same SQLite transaction as the append. A Nuxt 4 SPA/PWA renders the kiosk and admin screens and buffers punches in IndexedDB when offline, retrying with a client-generated UUID v7 `commandId` so duplicates are deduped.

**Tech Stack:** Nuxt 4 (SPA mode, `ssr: false`) + `@nuxt/ui` + `@vite-pwa/nuxt` + openapi-fetch/openapi-typescript · .NET 10 Minimal API + EF Core + SQLite · `uuid` (v7) in the browser, `Guid.CreateVersion7()` in .NET · Vitest (frontend) / xUnit (backend).

**Spec:** `docs/superpowers/specs/2026-12-18-teacher-clock-in-pilot-design.md`

## Global Constraints

- **Event sourcing is the source of truth** — never UPDATE/DELETE an event; corrections are new `PunchCorrected` events. Reads come from projections, never from "editable" rows.
- **Idempotency via UUID v7** — every command carries a client-generated `commandId`; the event store dedupes on it and on `(stream_id, version)`.
- **Offline-first** — the kiosk queues commands in IndexedDB and retries the same `commandId`; the server must be idempotent.
- **Framework-free backend** — Minimal API + a thin service layer; no MediatR, no Axon, no Kafka (spec: "start simple").
- **Photos are forgettable payloads** — the event stores only an R2 object key, never the blob; refusal/absence records `photoKey = null`.
- **Frontend uses `@nuxt/ui` components throughout** (no hand-rolled form/table/toast primitives).
- **TypeScript `strict: true`**, explicit return types, `import type`, flat response DTOs, Vue `<script setup lang="ts">` with block order template → script → style, `@/` alias.
- **No non-null assertions** — widen types at the source.
- Schedule values (clock-in window, late threshold, workdays) are **configurable per school**, defaults: window 07:00–08:00, late after 07:30, clock-out 16:30, Mon–Fri.

## Review Focus

1. **Replayed offline punch** (same `commandId` re-sent after a network blip) must not produce a second event — exercise the idempotency path explicitly.
2. **`ClockIn` while already `IN`** (or `ErrandEnded` while not `ERRAND`) must be rejected, not silently recorded.
3. **Unknown EC number** at the kiosk returns a clear "not found" result — never a 500 or a null-pointer.
4. **Excel import with a duplicate EC / missing columns** is caught and reported per-row, and never half-imports.
5. **A correction must never overwrite the original punch** — the original event stays intact and the read model marks the day "corrected".

## File Structure

```
clock-in-out-app/
├── backend/
│   └── ClockIn.Api/
│       ├── ClockIn.Api.csproj
│       ├── Program.cs                       # DI, endpoints, migrations
│       ├── Events/                          # event records + JSON ser/de
│       │   ├── DomainEvents.cs
│       │   └── EventSerializer.cs
│       ├── EventStore/
│       │   ├── EventStore.cs                # append (idempotent + optimistic)
│       │   └── StoredEvent.cs
│       ├── Domain/
│       │   ├── AttendanceAggregate.cs       # daily state machine
│       │   ├── StaffAggregate.cs
│       │   └── SchoolAggregate.cs
│       ├── Projections/
│       │   └── Projectors.cs                # TodayBoard, StaffList, Stats
│       ├── Api/
│       │   ├── PunchEndpoints.cs
│       │   ├── ReadEndpoints.cs
│       │   ├── ImportEndpoints.cs
│       │   └── AuthEndpoints.cs
│       └── Data/
│           └── AppDbContext.cs              # events + projection tables
│   └── ClockIn.Api.Tests/
├── frontend/
│   ├── nuxt.config.ts                       # ssr:false, @nuxt/ui, @vite-pwa/nuxt
│   ├── app/pages/
│   │   ├── index.vue                        # kiosk
│   │   ├── dashboard.vue
│   │   ├── sheet.vue
│   │   └── import.vue
│   ├── app/components/
│   │   ├── kiosk/ (EcKeypad, PunchResult, …)
│   │   └── admin/ (BoardTable, CorrectionPanel, …)
│   ├── app/composables/ (useOfflineQueue, usePhoto, …)
│   ├── app/lib/api.ts                       # openapi-fetch client
│   └── app/lib/types.ts                     # generated from OpenAPI
```

---

### Task 1: Scaffold backend + event store append

**Files:**
- Create: `backend/ClockIn.Api/ClockIn.Api.csproj`, `Program.cs`, `Data/AppDbContext.cs`, `EventStore/StoredEvent.cs`, `EventStore/EventStore.cs`
- Create: `backend/ClockIn.Api.Tests/EventStoreTests.cs`

**Interfaces:**
- Produces: `Task<IReadOnlyList<StoredEvent>> AppendAsync(string streamId, long expectedVersion, IReadOnlyList<(string Type, string Payload)> events, Guid commandId, DateTimeOffset occurredAt, string? actor, string? deviceId, CancellationToken ct)` — returns stored events with assigned `Id` (UUID v7), `Version`, `ReceivedAt`. Throws `ConcurrencyException` if `expectedVersion` ≠ current stream head; returns the existing events (no-op) if `commandId` already present.

- [ ] **Step 1: Write the failing test** — `Append_assigns_monotonic_versions` (empty stream, expectedVersion 0, two events → versions 1,2), `Append_replay_same_command_is_noop` (same `commandId` twice → one event, second returns the first), `Append_wrong_expected_version_throws`.

- [ ] **Step 2: Run tests to verify they fail** — `dotnet test` → FAIL (types undefined).

- [ ] **Step 3: Implement** the SQLite schema (via EF Core `AppDbContext`): `events(id TEXT PK, stream_id TEXT, version INTEGER, type TEXT, payload TEXT, metadata TEXT, received_at TEXT)` with `UNIQUE(stream_id, version)` and `UNIQUE(id)`; `EventStore.AppendAsync` writes in one transaction, computes `version = max+1`, serializes `commandId` into metadata, catches the unique-violation to detect replay and concurrency.

- [ ] **Step 4: Run tests to verify they pass** — `dotnet test` → PASS.

- [ ] **Step 5: Commit** — `feat(backend): event store with idempotent optimistic append`.

### Task 2: Domain events + JSON serialization

**Files:** Create `Events/DomainEvents.cs`, `Events/EventSerializer.cs`; Test `EventSerializerTests.cs`.

**Interfaces:**
- Produces: `record StaffRegistered(string EcNumber, string Name, string Position)`, `StaffDeactivated`, `ClockedIn(DateTimeOffset OccurredAt, string? PhotoKey, string? DeviceId)`, `ErrandStarted(string ReasonCode, DateTimeOffset OccurredAt)`, `ErrandEnded(DateTimeOffset OccurredAt)`, `ClockedOut(DateTimeOffset OccurredAt)`, `PunchCorrected(Guid TargetEventId, string Kind, DateTimeOffset IntendedTime, string Reason, string CorrectedBy)`, `SchoolConfigured(TimeOnly ClockInWindowStart, TimeOnly ClockInWindowEnd, TimeOnly LateThreshold, TimeOnly ClockOutTime, string WorkDays)`, `NonWorkingDayMarked(DateOnly Date, string Kind)`.
- Produces: `EventSerializer` that maps a `Type` discriminator string → event record and back (`Serialize<T>` / `Deserialize(type, payload)`), preserving `PascalCase` properties.

- [ ] **Step 1: Write the failing test** — round-trip each event type through `EventSerializer` and assert payload equality; `Deserialize` on unknown type throws `UnknownEventTypeException`.

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement** with `System.Text.Json` + a type-name discriminator; `JsonSerializerOptions` with `PropertyNamingPolicy = null` and `Converters` for `TimeOnly`/`DateOnly`.

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): domain events and serializer`.

### Task 3: DailyAttendance aggregate (state machine)

**Files:** Create `Domain/AttendanceAggregate.cs`; Test `AttendanceAggregateTests.cs`.

**Interfaces:**
- Produces: `AttendanceAggregate` with `static AttendanceAggregate FromEvents(IEnumerable<object> events)` (replays to derive `State ∈ {Out, In, Errand}`) and `IReadOnlyList<object> Decide(object command)` for `ClockInCommand`, `StartErrandCommand(reason)`, `EndErrandCommand`, `ClockOutCommand`, `CorrectPunchCommand`.

- [ ] **Step 1: Write failing tests** — given `ClockedIn`, `Decide(ClockInCommand)` returns an error (already in); `ErrandEnded` before `ErrandStarted` is rejected; a full day (in → errand → back → out) replays to `Out` with correct times.

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement** the reducer + `Decide` returning either `IReadOnlyList<object>` (events) or a domain error result; clock-in/out and errand transitions follow the spec's state machine.

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): daily attendance aggregate`.

### Task 4: Staff + School aggregates and read-side projectors

**Files:** Create `Domain/StaffAggregate.cs`, `Domain/SchoolAggregate.cs`, `Projections/Projectors.cs`; Test `ProjectorTests.cs`.

**Interfaces:**
- Produces: `StaffAggregate` (`RegisterStaff`, `DeactivateStaff` — rejects duplicate EC), `SchoolAggregate` (`ConfigureSchool`, `MarkNonWorkingDay`).
- Produces: `Projectors.Apply(object e)` that updates projection rows: `StaffList` (EC→name/position), `TodayBoard` (per-staff status/latest times for today), `StaffStats` (running average in-time + late count over last 30 workdays).

- [ ] **Step 1: Write failing tests** — registering two staff with the same EC throws; projecting a `ClockedIn`+`ClockedOut` pair updates `TodayBoard` status to `Out` with both times; a punch after `lateThreshold` increments the staff's late count.

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): staff/school aggregates and projectors`.

### Task 5: Punch API (command → aggregate → event → projection)

**Files:** Create `Api/PunchEndpoints.cs`, `Api/PunchCommands.cs`; Test `PunchApiTests.cs` (integration via `WebApplicationFactory`).

**Interfaces:**
- Produces: `POST /api/punches` accepting `PunchRequest { CommandId: Guid, EcNumber: string, Kind: "clockin"|"errandout"|"errandback"|"clockout", Reason?: string, OccurredAt: DateTimeOffset, DeviceId?: string, Photo?: IFormFile }` → `200` `{ PunchId, Status }` or `409` on invalid transition / `404` on unknown EC. Response DTO is flat.

- [ ] **Step 1: Write failing integration tests** — a `clockin` returns 200 and the event lands in the store; replaying the same `CommandId` returns 200 with the same `PunchId` and no second event; `clockin` twice for the same EC returns 409.

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement** — resolve EC→staff, load the day stream, `Decide`, append via `EventStore` in one transaction with the projector update; wire the endpoint in `Program.cs` with auth disabled for the kiosk.

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): punch endpoint`.

### Task 6: Read/query API (dashboard, sheet, staff)

**Files:** Create `Api/ReadEndpoints.cs`; Test `ReadApiTests.cs`.

**Interfaces:**
- Produces: `GET /api/dashboard/today` → `{ Present, Late, Errand, NotIn, Staff: [{Name, EcNumber, Position, In, ErrandOut, ErrandBack, Out, Status}] }`; `GET /api/sheet?date=…` → printable register rows; `GET /api/staff` → staff list. All flat DTOs.

- [ ] **Step 1: Write failing tests** (seed events via the store, assert the DTO contents).

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement** query handlers reading projection tables.

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): read endpoints`.

### Task 7: Corrections

**Files:** Modify `Api/PunchEndpoints.cs` (or new `CorrectionEndpoints.cs`); Test `CorrectionTests.cs`.

**Interfaces:**
- Produces: `POST /api/corrections` `{ StaffId, Date, Kind, IntendedTime, Reason }` (admin auth) → appends `PunchCorrected`, recomputes the day's flags, marks the day "corrected". Original event is untouched.

- [ ] **Step 1: Write failing tests** — correcting a missing clock-in adds the correction and flips the day's status; the original `ClockedIn` event is still present (assert via stream replay).

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): corrections`.

### Task 8: Staff import (Excel + CSV)

**Files:** Create `Api/ImportEndpoints.cs`, `Api/StaffImportParser.cs`; Test `ImportTests.cs`.

**Interfaces:**
- Produces: `POST /api/staff/import` (multipart `.xlsx`/`.csv`) → parses `EC number · Name · Position`, returns per-row `{ Row, EcNumber, Name, Position, Status: "ready"|"duplicate"|"missing-columns" }`, and `POST /api/staff/import/confirm` emits `StaffRegistered` per ready row in one transaction.

- [ ] **Step 1: Write failing tests** — a CSV with a duplicate EC and a missing-column row is parsed and flagged, never partially imported; `.xlsx` parses via a minimal XLSX reader (e.g. `ClosedXML`).

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement** (CSV via a tiny parser; XLSX via `ClosedXML`).

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): staff import`.

### Task 9: Admin auth

**Files:** Create `Api/AuthEndpoints.cs`, `Api/Auth.cs`; Test `AuthTests.cs`.

**Interfaces:**
- Produces: `POST /api/auth/login` `{ Username, Password }` → JWT (or signed cookie) with role `admin`; admin endpoints (`/api/corrections`, `/api/staff/import`, `/api/staff/import/confirm`) require the role. Seed two admin accounts from config.

- [ ] **Step 1: Write failing tests** — unauthenticated correction is 401; login with bad creds 401; login with good creds returns a token that authorizes the import confirm.

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement** minimal JWT auth (`Microsoft.AspNetCore.Authentication.JwtBearer` + a dev signing key).

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(backend): admin auth`.

### Task 10: Nuxt scaffold + typed API client

**Files:** Create `frontend/nuxt.config.ts`, `frontend/package.json`, `frontend/app/app.vue`, `frontend/app/lib/api.ts`, `frontend/app/lib/types.ts`.

**Interfaces:**
- Produces: `frontend/app/lib/api.ts` exporting a singleton `openapi-fetch` client typed from `frontend/app/lib/types.ts` (generated from the backend OpenAPI doc via `openapi-typescript`). Routes: `/` (kiosk), `/dashboard`, `/sheet`, `/import`.

- [ ] **Step 1:** Scaffold Nuxt 4 (SPA `ssr:false`, `@nuxt/ui`, `@vite-pwa/nuxt`, `@nuxtjs/tailwindcss`), wire a `package.json` script `generate:api` that runs `openapi-typescript` against the backend `/openapi/{version}.json`.

- [ ] **Step 2: Verify** — `pnpm dev` serves `/` with `@nuxt/ui` available; `pnpm generate:api` produces `types.ts`.

- [ ] **Step 3: Commit** — `feat(frontend): nuxt scaffold + generated api client`.

### Task 11: Kiosk screen

**Files:** Create `frontend/app/pages/index.vue`, `frontend/app/components/kiosk/EcKeypad.vue`, `PunchResult.vue`; `frontend/app/composables/usePunch.ts`.

**Interfaces:**
- Produces: `usePunch()` returning `{ state, typeEc, current, punch, cancel }`; `typeEc(digit)` buffers digits and auto-resolves at 5; `punch(kind, reason?)` posts the command (queueing when offline) and transitions to success. Mirrors the approved mockup exactly (EC-first → recognised → state-driven single action → success → auto-reset).

- [ ] **Step 1:** Implement the kiosk UI per the mockup using `@nuxt/ui` (`UInput`/keypad buttons, `UButton`, `UAvatar`, toast via `useToast`).

- [ ] **Step 2: Verify** — manually: type `00312` → recognised → "Clock in" → success; type `00418` → "Clock out" + "Start errand"; `00209` → "Back from errand". Unknown EC shows the "not found" message. Add a Vitest test for `usePunch` state transitions.

- [ ] **Step 3: Commit** — `feat(frontend): kiosk screen`.

### Task 12: Admin dashboard

**Files:** Create `frontend/app/pages/dashboard.vue`, `frontend/app/components/admin/BoardTable.vue`, `CorrectionPanel.vue`.

**Interfaces:**
- Produces: dashboard reading `GET /api/dashboard/today` and rendering KPI cards + live board + flags + corrections (approve/deny calls `POST /api/corrections`), all with `@nuxt/ui`.

- [ ] **Step 1:** Implement per the mockup.

- [ ] **Step 2: Verify** — manual smoke against seeded backend + a Vitest test for the board row-status mapping.

- [ ] **Step 3: Commit** — `feat(frontend): admin dashboard`.

### Task 13: Daily sheet + staff import UI

**Files:** Create `frontend/app/pages/sheet.vue`, `frontend/app/pages/import.vue`.

**Interfaces:**
- Produces: `/sheet` renders `GET /api/sheet` as a printable register (print stylesheet); `/import` renders the dropzone (`.xlsx`/`.csv`), preview table from `POST /api/staff/import`, and confirm from `POST /api/staff/import/confirm`.

- [ ] **Step 1:** Implement both screens with `@nuxt/ui` (`UUpload`, `UTable`, `UButton`).

- [ ] **Step 2: Verify** — manual smoke.

- [ ] **Step 3: Commit** — `feat(frontend): sheet + import`.

### Task 14: Offline buffering + photo capture

**Files:** Create `frontend/app/composables/useOfflineQueue.ts`, `usePhoto.ts`; modify `usePunch.ts`.

**Interfaces:**
- Produces: `useOfflineQueue()` — persists commands (with their UUID v7 `commandId` + photo blob) to IndexedDB, flushes on `online`, dedupes by `commandId`. `usePhoto()` — captures a front-camera still (`getUserMedia`) and attaches it to the punch.

- [ ] **Step 1: Write failing tests** — queue enqueues while offline and flushes in order with unchanged `commandId`; a replay of the same id is skipped.

- [ ] **Step 2: Run to verify fail.**

- [ ] **Step 3: Implement** IndexedDB queue + `navigator.onLine`/`online` listener; photo via `getUserMedia` with graceful `photoKey = null` on deny.

- [ ] **Step 4: Run to verify pass.**

- [ ] **Step 5: Commit** — `feat(frontend): offline queue + photo`.

---

## Self-Review Notes

- **Spec coverage:** every spec requirement maps to a task (event model → 1–2, aggregates → 3–4, punch API → 5, read models → 6, corrections → 7, import → 8, auth → 9, kiosk/dashboard/sheet/import → 10–13, offline/photo → 14). Schedule config defaults land in Task 4's `SchoolAggregate`.
- **Review Focus** items are pinned: replay-idempotency → Task 1 & 5; invalid transitions → Task 3 & 5; unknown EC → Task 5; import validation → Task 8; correction-preserves-original → Task 7.
- **Proportion:** signatures and test names only; bodies left to the implementer where the spec/signature determines them.
