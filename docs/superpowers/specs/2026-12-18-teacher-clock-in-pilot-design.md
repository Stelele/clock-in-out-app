# Teacher Clock-In/Out Pilot — Design

Date: 2026-12-18 · Status: draft (pre-review) · Target: January pilot at one Zimbabwe school

## Intent

Replace a paper teacher sign-in sheet with a forge-resistant digital register: teachers
punch in/out at a shared kiosk tablet by entering their EC number, the system stamps the
time and a photo, and the head/deputy get a real-time dashboard plus a printable daily
sheet. The pilot proves the concept at one school before any country-wide rollout.

```
        PAPER (today)                            DIGITAL (pilot)
 ┌──────────────────────────┐          ┌──────────────────────────────┐
 │ write name + time by hand │          │ type EC number at kiosk      │
 │ "can write any time"      │  ──────► │ system stamps time + photo   │
 │ forge / proxy-sign        │          │ head/deputy dashboard        │
 │ hard to analyse over time │          │ printable daily register     │
 └──────────────────────────┘          └──────────────────────────────┘
```

## Goals / Non-goals / Anti-goals

| | |
|---|---|
| **Goals** | Teachers clock in/out by EC number with un-editable timestamps · capture errands (out/in + reason) · real-time dashboard for head & deputy · printable daily sheet · work offline through Starlink/power blips · pilot in January |
| **Non-goals (v2+)** | Student class register & attendance↔performance correlation · NFC tap cards · real biometrics · multi-school / country-wide · payroll integration |
| **Anti-goals** | A punitive "monitoring device" that teachers see as surveillance and subvert · a system that only replaces the signature line but still lets people punch for each other · always-online hardware that dies in load-shedding |

## Constraints

| Constraint | Implication |
|---|---|
| ~⅓ of primary schools lack electricity; severe load-shedding history | Kiosk must buffer punches **offline** and sync later |
| Only ~56% primary / ~72% secondary schools have functional internet (MoPSE 2026) | Offline-first PWA; no dependence on a live connection per punch |
| Mobile data costly (ARPU < US$5/mo); pilot uses school Starlink | Keep payloads small; kiosk runs on school Wi-Fi |
| EC-number-only is still forgeable (someone types your EC) | Add front-camera photo + audit trail; no PIN (shareable) |
| Zimbabwe CDPA (2021): data controller, DPO, consent, cross-border notice | Photo consent screen; retention policy; data minimisation |
| 2017 Bulawayo biometric "witch-hunting" backlash | Frame as fair management aid, not payroll surveillance |
| Pilot deadline: January | Prefer simplest shippable shape; defer scale concerns |

## Approaches considered

| Decision | Options | Picked | Why |
|---|---|---|---|
| Punch device | Shared kiosk tablet vs each teacher's phone | **Kiosk tablet(s)** | Matches punch-card mental model; no installs/geofencing |
| Anti-forgery | PIN vs photo vs biometric | **Front-camera photo** + audit trail + system time | PIN is shareable; biometrics costly/backlash; photo is a cheap visual audit |
| Hosting | Cloud web app vs on-prem box | **Cloud** | Fastest to ship & iterate; on-prem is the later fallback for no-Starlink schools |
| Frontend | Plain Vue vs Nuxt | **Nuxt 4 (SPA mode)** | PWA module (`@vite-pwa/nuxt`), file routing, `@nuxt/ui` |
| Backend | Nuxt Nitro vs .NET 10 | **.NET 10 (Minimal API + EF Core)** | House stack; single-school, low-write pilot |
| Database | PostgreSQL vs SQLite | **SQLite** | Single school, low concurrent-write load (house rule: pick by job) |
| Photo storage | self-managed bucket vs Cloudflare R2 | **Cloudflare R2** | House rule: use the platform primitive |

## Architecture

```
  SCHOOL (Zimbabwe)                          CLOUD (user-hosted)
 ┌────────────────────────┐        ┌───────────────────────────────────────┐
 │  Kiosk tablet (entrance)│        │  Nuxt 4 frontend (SPA + PWA)          │
 │  ┌────────────────────┐ │        │  ┌─────────┐ ┌───────────┐ ┌───────┐ │
 │  │  punch screen     │ │        │  │ /kiosk  │ │ /dashboard│ │/sheet │ │
 │  │  EC + photo       │ │        │  └────┬────┘ └─────┬─────┘ └───┬───┘ │
 │  └─────────┬──────────┘ │        │       │            │           │     │
 │            │ IndexedDB  │        │       ▼            ▼           ▼     │
 │            │ (offline   │        │  ┌─────────────────────────────────┐ │
 │            │  queue)    │        │  │  .NET 10 Minimal API            │ │
 │  Admin tablets          │ HTTPS  │  │  POST /punches (idempotent)     │ │
 │  (head + deputy)        ├───────►│  │  POST /corrections              │ │
 │  dashboard              │  sync  │  │  GET  /dashboard  GET /sheet    │ │
 └────────────────────────┘        │  └───────────┬─────────────────────┘ │
                                   │              │ EF Core               │
                                   │   ┌──────────▼──────────┐  ┌───────┐ │
                                   │   │ SQLite (punches)    │  │  R2   │ │
                                   │   └─────────────────────┘  │photos │ │
                                   │                            └───────┘ │
                                   └───────────────────────────────────────┘
```

## Data model

| Entity | Key fields | Notes |
|---|---|---|
| `School` | id, name, schedule config | v1 = one row; `id` kept for future multi-school |
| `Staff` | id, ecNumber (unique), name, position, active | EC↔person mapping; imported by admin (CSV) |
| `Punch` | id (client UUID), staffId, type, serverTime, clientTime, photoKey?, offlineFlag | `type` ∈ {ClockIn, ErrandOut, ErrandBack, ClockOut} |
| `Errand` | punchId, reasonCode, reasonText | reasonCode ∈ {school, personal, hospital, social, other} (configurable) |
| `Correction` | id, staffId, date, intendedTime, reason, requestedBy, approvedBy, approvedAt, status | for missed/forgot punches; stored **alongside** originals, never overwrite |
| `AuditLog` | id, actor, action, entity, timestamp | immutable trail for review |

**Punch state machine:**

```
  ┌──────┐ clock in   ┌────┐ errand out   ┌────────┐
  │ OUT  │ ────────►  │ IN │ ───────────► │ ERRAND │
  └──────┘            └────┘              └────────┘
      ▲                  ▲  ▲                  │ │
      └── clock out ─────┘  └── errand back ───┘ │
           (from IN)              (to IN)         └── clock out (from ERRAND)
```

## Key flows

```
 Clock-in:  walk up → type EC → app shows NAME ("is this you?") → confirm → camera photo
            → punch {id, ClockIn, serverTime, photo} → buffered/synced
 Errand:    IN → tap "errand out" → pick reason → {ErrandOut, reason} → ... → "errand back" → IN
 Clock-out: IN (or ERRAND) → tap "clock out" → {ClockOut}
 Correction: head opens a missed-punch request → approves with reason → Correction row links
            to the day; original record is never deleted
 Offline:   no network → punch + photo (blob) written to IndexedDB → retry queue POSTs with
            the same punch id (server dedupes) when back online
```

## Schedule rules (configurable per school)

| Setting | Default | Meaning |
|---|---|---|
| `clockInWindowStart` | 07:00 | earliest valid clock-in |
| `clockInWindowEnd` | 08:00 | PSC grace window end |
| `lateThreshold` | 07:30 | after this = flagged late (minutes computed) |
| `clockOutTime` | 16:30 | before this = flagged early-out |
| `workDays` | Mon–Fri | clocking cycle |

Defaults are the cousin's stated times; stored on `School` so each school can differ.

## Screens

```
 KIOSK (tablet, big touch target)            DASHBOARD (admin tablet)
 ┌───────────────────────────┐              ┌──────────────────────────────┐
 │  Enter EC number: [______]│              │ TODAY          [print sheet] │
 │  ┌───────────────────────┐│              │ IN   12   LATE 3   ERRAND 1  │
 │  │  "P. Moyo — Teacher"  ││              │ NOT IN  2                     │
 │  │  [ Clock in ]         ││              │ ──────────────────────────── │
 │  │  camera 📷 (auto)     ││              │ Name      In    Out   Status │
 │  └───────────────────────┘│              │ P. Moyo  07:12  —     IN     │
 │  status: ✓ recorded 07:12 │              │ T. Ncube 07:41  —     LATE   │
 └───────────────────────────┘              │ A. Dube   —     —     ERRAND │
                                            │ first in: 06:55 · last out —  │
                                            │ avg in (term): 07:18          │
                                            └──────────────────────────────┘
```

## Failure modes

| Failure | Handling |
|---|---|
| Starlink/power drops | Kiosk queues punches + photos in IndexedDB; syncs when back; punch id dedupes |
| Camera unavailable/denied | Punch still recorded, flagged `photo: none`; degrades gracefully |
| EC typo | Name is shown and must be confirmed before the punch is saved |
| Buddy punching (shared EC) | Photo is the audit trail; a teacher already "IN" can't clock in again |
| Duplicate / double submit | Idempotent POST keyed on client punch UUID |
| Clock tampering | `serverTime` is authoritative; `clientTime` kept only for forensics |
| Forgotten clock-in | Head approves a `Correction`; original state preserved, not overwritten |

## Decisions locked (from conversation)

- Kiosk tablet(s) + two admin tablets; cloud-hosted.
- EC number + front-camera photo (no PIN, no biometrics) + system-stamped time + audit trail.
- Nuxt 4 (SPA) + `@vite-pwa/nuxt` + `@nuxt/ui`; .NET 10 Minimal API + EF Core; SQLite; R2 for photos.
- Student register, cards, biometrics, multi-school: all deferred to v2.

## Left to the builder

- Exact .NET API surface and DTOs; EF Core migrations; auth mechanism for the two admin
  accounts (JWT vs cookie); how staff CSV import parses/validates; R2 upload path
  (presigned URL vs pass-through); the IndexedDB queue/sync implementation details;
  specific `@nuxt/ui` components and print stylesheet.
