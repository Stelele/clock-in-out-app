# Teacher Clock-In/Out Pilot — Design (event-sourced)

Date: 2026-12-18 · Status: draft (pre-review) · Target: January pilot at one Zimbabwe school

## Intent

Replace a paper teacher sign-in sheet with a forge-resistant digital register: teachers
punch in/out at a shared kiosk tablet by entering their EC number, the system stamps the
time and a photo, and the head/deputy get a real-time dashboard plus a printable daily
sheet. The pilot proves the concept at one school before any country-wide rollout.

The system is **event-sourced**: every punch is an append-only event (the source of
truth), and every screen/report is a **projection** derived from those events. This is
what gives us the un-forgeable audit trail for free — the original event is never
rewritten, and a "correction" is simply a new event on the stream.

```
   PAPER (today)                        DIGITAL EVENT-SOURCED (pilot)
 ┌──────────────────────────┐       ┌───────────────────────────────────────┐
 │ write name + time by hand │       │ type EC → command → EVENT (append-only) │
 │ "can write any time"      │ ────► │   ClockedIn / ErrandStarted / …        │
 │ forge / proxy-sign        │       │ PROJECTIONS: dashboard + daily sheet   │
 │ hard to analyse over time │       │ corrections = new events, never rewrite │
 └──────────────────────────┘       └───────────────────────────────────────┘
```

## Goals / Non-goals / Anti-goals

| | |
|---|---|
| **Goals** | Event-sourced punches (EC number + un-editable timestamps) · errands (out/in + reason) · real-time dashboard for head & deputy · printable daily sheet · offline-capable kiosk (buffered sync) · Excel + CSV staff import · pilot in January |
| **Non-goals (v2+)** | Student class register & attendance↔performance correlation · NFC tap cards · real biometrics · multi-school / country-wide · payroll integration · Kafka/Axon (framework-free) |
| **Anti-goals** | A punitive "monitoring device" teachers subvert · a system that only replaces the signature line but still lets people punch for each other · always-online hardware that dies in load-shedding · a CRUD schema that bakes in today's assumptions |

## Constraints

| Constraint | Implication |
|---|---|
| User decision: event-sourced, "heavily information based" | Events are the source of truth; all reads are projections |
| User decision: UUID v7, client-generated, for idempotency | Event ID = UUID v7; time-ordered, offline-safe, dedup key |
| Excel import is "highly likely" | Staff import accepts `.xlsx` and `.csv`, not just CSV |
| ~⅓ of primary schools lack electricity; severe load-shedding | Kiosk buffers commands offline and syncs later |
| Only ~56% primary / ~72% secondary schools have functional internet | Offline-first PWA; no per-punch network dependence |
| EC-number-only is still forgeable | Front-camera photo + audit trail + state machine (no double clock-in) |
| Zimbabwe CDPA (2021) | Photo = forgettable payload (external, deletable); consent + retention |
| 2017 Bulawayo biometric "witch-hunting" backlash | Frame as fair management aid, not payroll surveillance |
| Pilot deadline: January | Framework-free (SQLite event store), simplest shippable shape |

## Approaches considered

| Decision | Options | Picked | Why |
|---|---|---|---|
| Persistence model | CRUD vs **Event Sourcing** | **Event Sourcing** | Immutable audit trail for free; user decision; "if there's no event, it didn't happen" |
| Punch device | Shared kiosk tablet vs each teacher's phone | **Kiosk tablet(s)** | Punch-card mental model; no installs/geofencing |
| Anti-forgery | PIN vs photo vs biometric | **Front-camera photo** + state machine + audit | PIN shareable; biometrics costly/backlash; photo = cheap visual audit |
| Hosting | Cloud web app vs on-prem box | **Cloud** | Fastest to ship; on-prem is later fallback |
| Frontend | Plain Vue vs Nuxt | **Nuxt 4 (SPA)** | `@vite-pwa/nuxt`, file routing, `@nuxt/ui` |
| Backend | Nuxt Nitro vs .NET 10 | **.NET 10 (Minimal API)** | House stack |
| Event store | Framework (Axon) vs simple DB table | **SQLite `events` table** | Book's guidance: "start simple, just start"; one school, low load |
| Photo storage | self-managed bucket vs R2 | **Cloudflare R2** | House rule; photos = forgettable payload (external data) |

## Architecture (event-sourced)

```
   SCHOOL (Zimbabwe)                          CLOUD (user-hosted)
 ┌─────────────────────────┐       ┌────────────────────────────────────────────────┐
 │  Kiosk tablet (entrance) │       │  Nuxt 4 frontend (SPA + PWA)                    │
 │  ┌─────────────────────┐ │       │   /kiosk        /dashboard      /sheet  /admin  │
 │  │  punch screen       │ │       │     │              │              │        │     │
 │  │  EC + photo → command│ │      │     │  QUERIES (read models)     COMMANDS       │
 │  └─────────┬───────────┘ │       │     ▼                             ▼              │
 │            │ IndexedDB   │       │  .NET 10 Minimal API                             │
 │            │ (offline    │  HTTPS │  ┌───────────────┐   ┌────────────────────────┐ │
 │            │  queue)     ├──────► │  │ COMMAND SIDE  │   │ QUERY SIDE             │ │
 │  Admin tablets (head +  │ sync   │  │ command hdlr  │   │ query handlers          │ │
 │  deputy) dashboard      │        │  │  → aggregate  │   │  → read-model tables    │ │
 └─────────────────────────┘        │  │  → append EVENTS (idempotent)│              │ │
                                    │  └───────┬───────┘   └───────────▲────────────┘ │
                                    │          │                       │              │
                                    │  ┌───────▼───────────────────────┴───────┐      │
                                    │  │  SQLite: events table + projection tables │   │
                                    │  └───────────────────────────────────────────┘   │
                                    │  Cloudflare R2 (photos = forgettable payload)     │
                                    └───────────────────────────────────────────────────┘
```

Command → event lifecycle (ch 6): `request → Command → CommandHandler → Aggregate
(validates against replayed stream, enforces invariants) → append Event(s) → Projector
updates read models`. For the single-service pilot, events + projections are written in
one SQLite transaction (book ch 4: "update everything in the same transaction… simplicity").

## Event model (source of truth)

**Streams** = the lifecycle of a business capability (book ch 7):

| Stream | Stream ID | Events |
|---|---|---|
| Staff | `staff-{staffId}` | StaffRegistered, StaffDeactivated |
| Daily attendance | `attendance-{staffId}-{yyyy-mm-dd}` | ClockedIn, ErrandStarted, ErrandEnded, ClockedOut, PunchCorrected |
| School | `school-{schoolId}` | SchoolConfigured, NonWorkingDayMarked |

Per-day streams keep each stream small (2–6 events) — the daily sheet *is* one stream,
and "who's in today" is a trivial replay/projection.

**Events** (immutable, past tense):

| Event | Payload (key fields) | Metadata (always present) |
|---|---|---|
| StaffRegistered | ecNumber, name, position | eventId (UUID v7), correlationId, causationId, actor, deviceId |
| StaffDeactivated | — | … |
| ClockedIn | occurredAt, photoKey?, deviceId | … |
| ErrandStarted | reasonCode, occurredAt | … |
| ErrandEnded | occurredAt | … |
| ClockedOut | occurredAt | … |
| PunchCorrected | targetEventId, kind, intendedTime, reason, correctedBy | … |
| SchoolConfigured | clockInWindow, lateThreshold, clockOutTime, workDays | … |
| NonWorkingDayMarked | date, kind | … |

`reasonCode` ∈ {school, personal, hospital, social, other} (configurable). `photoKey`
is an R2 object key — the photo blob is **external data**, referenced, never embedded
(forgettable payload, ch 41).

**Commands → aggregate → events:**

| Command | Aggregate | Enforced invariant | Resulting event(s) |
|---|---|---|---|
| ClockIn(ec, deviceId, photo) | DailyAttendance | not already IN/ERRAND today | ClockedIn |
| StartErrand(reason) | DailyAttendance | is IN | ErrandStarted |
| EndErrand() | DailyAttendance | is ERRAND | ErrandEnded |
| ClockOut() | DailyAttendance | is IN or ERRAND | ClockedOut |
| CorrectPunch(kind, time, reason) | DailyAttendance | admin actor | PunchCorrected |
| RegisterStaff(…) / ImportStaff(file) | Staff | unique EC number | StaffRegistered × N |
| ConfigureSchool(…) / MarkNonWorkingDay | School | — | SchoolConfigured / NonWorkingDayMarked |

The DailyAttendance aggregate **replays its (small) stream** to enforce the state machine,
then appends; concurrency is optimistic locking on the stream version (ch 4).

## Idempotency — UUID v7, client-generated

- Every command carries a client-generated **UUID v7** `commandId` (and the resulting event
  gets its own UUID v7 `eventId`). UUID v7 is time-ordered → offline-safe, IndexedDB-queue
  friendly, and good for SQLite index locality.
- The event store enforces **uniqueness on `id`** and **(stream_id, version)**. A retried
  sync (kiosk re-sends a queued command after a network blip) is deduped by `commandId`
  stored in the event metadata — the same command never produces a second event.
- `version` is the per-stream sequence; a write fails with a concurrency conflict if the
  stream advanced since the aggregate replayed it (optimistic locking, ch 4).

## Read models (projections)

| Read model | Built from | Serves |
|---|---|---|
| TodayAttendance | today's ClockedIn / ErrandStarted / ErrandEnded / ClockedOut | dashboard "who's in / late / errand / not in" |
| StaffStats | all punches (aggregated) | average in-time, lateness count, first/last |
| DailySheet | today's daily-attendance streams | printable register (hardcopy) |
| StaffList | StaffRegistered / StaffDeactivated | EC → name/position lookup; import preview |

## Key flows

```
 Clock-in:   type EC → kiosk resolves name ("is this you?") → confirm → camera photo
             → ClockIn command (UUID v7) → aggregate → ClockedIn event (idempotent)
             → TodayAttendance + DailySheet projections updated
 Errand:     IN → "errand out" → reason → ErrandStarted → … → "errand back" → ErrandEnded → IN
 Clock-out:  IN (or ERRAND) → "clock out" → ClockedOut
 Correction: head selects a missed punch → CorrectPunch (kind, time, reason)
             → PunchCorrected event appended; projections recompute flags; sheet marks "corrected"
 Offline:    no network → command + photo written to IndexedDB queue → retry POSTs same UUID v7
             → server dedupes → synced
```

## Schedule rules (configurable per school)

| Setting | Default | Meaning |
|---|---|---|
| `clockInWindowStart` | 07:00 | earliest valid clock-in |
| `clockInWindowEnd` | 08:00 | PSC grace window end |
| `lateThreshold` | 07:30 | after this = flagged late (minutes computed) |
| `clockOutTime` | 16:30 | before this = flagged early-out |
| `workDays` | Mon–Fri | clocking cycle |

## Screens

See the UI mockup (`docs/mockups/`). Screens: **Kiosk punch** (EC + photo, big touch
target), **Admin dashboard** (today's board, stats, flags, print), **Daily sheet**
(printable register), **Staff import** (Excel/CSV).

## Failure modes

| Failure | Handling |
|---|---|
| Starlink/power drops | Kiosk queues commands + photos in IndexedDB; retries same UUID v7; server dedupes |
| Camera unavailable/denied | Punch still recorded, `photoKey` null (flagged "no photo") |
| EC typo | Name resolved and shown before confirm; punch saved only on confirm |
| Buddy punching (shared EC) | Photo audit + state machine (can't clock in twice) |
| Duplicate / retry / double-tap | Idempotent append keyed on UUID v7 (`id` + `commandId`) |
| Concurrent double clock-in | Optimistic lock on stream version rejects the loser |
| Clock tampering | `occurredAt` = device clock at punch (reporting); `receivedAt` = server receipt; large skew flagged |
| Forgotten clock-out | Day auto-closes as "unclosed" exception; head corrects via CorrectPunch |
| Read-model drift | Rebuild any projection by replaying events (single source of truth) |

## Pilot resolutions (settled at review — builder calls)

| # | Question | Resolution |
|---|---|---|
| 1 | Offline timestamp | `occurredAt` (device clock) + `receivedAt` (server receipt); large skew flagged |
| 2 | Daily reset / forgotten punch | State derived per day; auto-closed at day end, surfaced for head; new day always allows clock-in |
| 3 | Correction shape | Head/deputy create+approve in one step; CorrectPunch carries kind; flags recomputed; sheet marks "corrected" |
| 4 | Photo consent/access/retention | Consent once at first punch; refusal → no-photo flag; head/deputy view in dashboard; ~1 term retention then purge |
| 5 | One kiosk | Pilot = one kiosk; multi-kiosk reconciliation deferred to v2 |
| 6 | Dashboard during outage | Last-synced data + "last synced" indicator; kiosk shows on-device tally |
| 7 | Out-of-window punches | Accepted and flagged (early/late/early-out), never rejected; averages over last 30 working days |

## Decisions locked (from conversation)

- Event-sourced: events as source of truth, projections for all reads.
- Idempotency via **UUID v7**, client-generated.
- Staff import supports **Excel (.xlsx) + CSV**.
- Kiosk tablet(s) + two admin tablets; cloud-hosted; EC + front-camera photo + system time + audit trail.
- Nuxt 4 (SPA) + `@vite-pwa/nuxt` + `@nuxt/ui`; .NET 10 Minimal API; SQLite event store; R2 for photos.
- Student register, cards, biometrics, multi-school, Kafka/Axon: deferred to v2.

## Left to the builder

- Exact event serialization (JSON schema) and .NET command/event DTOs; the SQLite schema
  (`events` + projection tables) and EF Core usage for appends; how the aggregate replays a
  stream and applies optimistic locking; UUID v7 generation in .NET and in the browser;
  the IndexedDB queue/sync retry loop; Excel parsing (.xlsx) on import; R2 upload path
  (presigned vs pass-through); specific `@nuxt/ui` components and print stylesheet.
