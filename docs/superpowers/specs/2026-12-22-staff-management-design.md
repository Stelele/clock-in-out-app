# Staff management + import template/export

## Intent

The staff import page can only import: there is no template to download, no way to
download the current staff, and no way to add or edit a staff member outside a file
upload. Add those, without changing the import itself.

```
                    ┌──────────── admin nav ────────────┐
                    │ Dashboard · Daily sheet · Staff   │
                    └───────────────┬───────────────────┘
                                    │
                     /staff ────────┴──────── /import
                       │                       │
   add · edit · deactivate/reactivate      upload preview + confirm
   Download all staff (CSV)                Download template (CSV)
```

## Current state

| Piece | Today |
|---|---|
| Staff events | `StaffRegistered(EcNumber, Name, Position)`, `StaffDeactivated` |
| Staff projection | `StaffListRow(EcNumber, Name, Position, IsActive)` |
| Staff read API | `GET /api/staff` → `StaffDto[]` (all, active and inactive) |
| Staff write API | import confirm only |
| Update/reactivate events | do not exist |

The EC number is the staff stream id and the projection key, so it is the person's
identity and cannot be edited in place.

## Goals

- Import page: **Download template** and **Download all staff**.
- Staff page: list + search, **add**, **edit name/position**, **deactivate**, **reactivate**.
- Every change goes through the event store like the rest of the app.
- Admin-only, actor recorded as the signed-in admin.

## Non-goals

- Changing an EC number (it is the identity; deactivate + re-register instead).
- Deleting staff or their history.
- XLSX template/export (CSV opens in Excel; the import still accepts both).
- Reworking the import preview/confirm flow.

## Approaches

| Approach | Trade-off | Verdict |
|---|---|---|
| A. New `/staff` page; import leaves the top nav and is reached from Staff | Clear split: directory vs file upload; no two "staff" items in the nav | **Picked** (owner prefers the separate page but disliked "Staff" + "Staff import" side by side) |
| B. Everything on the import page | One page, but it grows into a directory + uploader hybrid | Rejected |
| C. Downloads only, editing later | Smallest change, but the owner asked for editing now | Rejected |

## Design

### API

| Method | Path | Body | Success | Errors |
|---|---|---|---|---|
| POST | `/api/staff` | `{ ecNumber, name, position }` | 201 `StaffDto` | 400 invalid · 409 duplicate EC |
| PUT | `/api/staff/{ecNumber}` | `{ name, position }` | 200 `StaffDto` | 400 · 404 unknown |
| POST | `/api/staff/{ecNumber}/deactivate` | – | 200 `StaffDto` | 404 · 409 already inactive |
| POST | `/api/staff/{ecNumber}/reactivate` | – | 200 `StaffDto` | 404 · 409 already active |
| GET | `/api/staff` | – | existing list | – |

All four write endpoints use `AuthPolicies.Admin` and take the actor from
`ClaimsPrincipal.Identity.Name` (as corrections do).

### Events

```
StaffRegistered(EcNumber, Name, Position)   existing
StaffDeactivated                           existing
StaffUpdated(Name, Position)               NEW
StaffReactivated                           NEW
```

- `StaffAggregate.UpdateStaff(name, position)`: requires registered (active or not).
- `StaffAggregate.ReactivateStaff()`: requires registered + inactive.
- `Projectors`: `StaffUpdated` sets name/position; `StaffReactivated` sets `IsActive = true`;
  both keyed by the staff stream id.
- `EventSerializer`: register both names.
- Append with the stream's current head as `expectedVersion` (read via `ReadStreamAsync`),
  so two admins editing at once get a 409 instead of lost updates.

### Frontend

| File | Change |
|---|---|
| `app/lib/csv.ts` (new) | `toCsv(rows)` + `downloadCsv(fileName, rows)`; template and export build on it |
| `app/pages/staff.vue` (new) | search, table (EC, Name, Position, Status), Add/Edit modal, deactivate/reactivate |
| `app/pages/import.vue` | Download template + Download all staff buttons; "Back to staff" link |
| `app/components/admin/AdminHeader.vue` | nav becomes Dashboard · Daily sheet · Staff; `/import` highlights Staff |
| `app/lib/types.ts` | regenerated from the OpenAPI document |

Template content (matches the parser's accepted headers; header row only, so uploading
it unchanged imports nobody):

```csv
EC Number,Name,Position
```

Export columns: `EC Number,Name,Position,Status` with `Status` = `Active` / `Inactive`.

## Constraints

- SQLite + event store: new events must replay through the existing projector path.
- The import's duplicate detection reads `StaffList`, so in-app additions are
  automatically honoured by the next import.
- EC numbers are compared ordinally after trimming. In-app add accepts any non-empty
  trimmed EC (same as import); the real EC length is unconfirmed and the 5-digit kiosk
  keypad is a pilot assumption to revisit.

## Testing

| Layer | Test |
|---|---|
| Aggregate | update requires registered/active; reactivate requires inactive |
| Projector | update changes name/position; reactivate flips `IsActive`; replay of a stream with the new events |
| API | create/edit/deactivate/reactivate round trip; 401 without token; 409 duplicates; 404 unknown |
| Frontend | `toCsv` escaping (commas, quotes, newlines) and template/export row shapes |
| Manual | deploy to the laptop and exercise the flows on a tablet |

## What is left to the builder

- Exact dialog layout and copy, following the existing `UCard`/`UTable`/`UButton` styles.
- Whether deactivate/reactivate ask for confirmation (recommend a confirm dialog).
- Error-message wording for the new endpoints.
