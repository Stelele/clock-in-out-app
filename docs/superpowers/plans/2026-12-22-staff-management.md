# Staff management Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a staff directory (add/edit/deactivate/reactivate) and template/export downloads to the clock-in app.

**Architecture:** Two new staff events (`StaffUpdated`, `StaffReactivated`) flow through the existing event store and projector; four admin endpoints expose them. The frontend gets a `/staff` page and two CSV download helpers, with the import page linking back to it.

**Tech Stack:** .NET 10 Minimal API + EF Core SQLite, Vue 3/Nuxt 4 SPA, xUnit, Vitest.

**Spec:** `docs/superpowers/specs/2026-12-22-staff-management-design.md`

## Global Constraints

- EC number is immutable identity; accepted as any non-empty trimmed string on add.
- All staff write endpoints require `AuthPolicies.Admin`; actor = `ClaimsPrincipal.Identity.Name`.
- New events must replay through `Projectors` like the existing ones.
- Follow the existing card/table/button styling in `frontend/app/pages`.
- Import page keeps its current preview/confirm behaviour.

## Review Focus

- Two admins editing the same staff stream at once must get a 409, not a lost update.
- A deactivated staff member must still be editable but hidden from the kiosk lookup.
- CSV cells containing commas/quotes/newlines must export correctly.
- The import page's duplicate detection must see staff added in-app.
- `/import` must stay reachable after leaving the top nav.

---

### Task 1: Staff update/reactivate events

**Files:**
- Modify: `backend/ClockIn.Api/Events/DomainEvents.cs`
- Modify: `backend/ClockIn.Api/Events/EventSerializer.cs`
- Modify: `backend/ClockIn.Api/Domain/StaffAggregate.cs`
- Modify: `backend/ClockIn.Api/Projections/Projectors.cs`
- Test: `backend/ClockIn.Api.Tests/StaffAggregateTests.cs` (new)

**Interfaces:**
- Produces: `StaffUpdated(string Name, string Position)`, `StaffReactivated`; `StaffAggregate.UpdateStaff(string name, string position)`, `StaffAggregate.ReactivateStaff()`.

- [ ] Add the two event records and register their names in `EventSerializer`.
- [ ] Add aggregate methods + apply cases: update requires registered; reactivate requires registered + inactive; deactivate already requires active.
- [ ] Add projector cases `StaffUpdated` (set Name/Position) and `StaffReactivated` (`IsActive = true`), keyed by `ParseStaffStreamId(streamId).EcNumber`.
- [ ] Tests: update on unregistered throws; update changes name/position; reactivate inactive flips active; reactivate active throws; replay from events yields the latest state.
- [ ] Run `dotnet test backend/ClockIn.Api.Tests --filter StaffAggregateTests`.
- [ ] Commit.

### Task 2: Staff write endpoints

**Files:**
- Create: `backend/ClockIn.Api/Api/StaffEndpoints.cs`
- Modify: `backend/ClockIn.Api/Program.cs`
- Test: `backend/ClockIn.Api.Tests/StaffApiTests.cs` (new)

**Interfaces:**
- Consumes: Task 1 events and aggregate methods.
- Produces: `POST /api/staff`, `PUT /api/staff/{ecNumber}`, `POST /api/staff/{ecNumber}/deactivate`, `POST /api/staff/{ecNumber}/reactivate`; requests `CreateStaffRequest { EcNumber, Name, Position }`, `UpdateStaffRequest { Name, Position }`; error `StaffError(string Code, string Message)`.

- [ ] Handler loads the stream via `EventStore.ReadStreamAsync`, reconstructs `StaffAggregate.FromEvents` (deserialized events), appends with `expectedVersion = head`, then `projectors.Apply(streamId, evt)` in one transaction.
- [ ] 201/200 return `StaffDto`; 400 empty fields; 404 unknown stream; 409 duplicate EC, already inactive/active, concurrency.
- [ ] Endpoints use `RequireAuthorization(AuthPolicies.Admin)` and `Results.Unauthorized()` when the name claim is missing.
- [ ] Tests: create → GET list contains it; edit updates the list; deactivate/reactivate flip `Active`; duplicate create 409; unknown 404; unauthenticated 401.
- [ ] Run `dotnet test backend/ClockIn.Api.Tests --filter StaffApiTests`.
- [ ] Commit.

### Task 3: CSV helper

**Files:**
- Create: `frontend/app/lib/csv.ts`
- Test: `frontend/tests/csv.test.ts`

**Interfaces:**
- Produces: `toCsv(rows: readonly (readonly string[])[]): string`, `staffTemplateRows(): string[][]`, `staffExportRows(staff: StaffDto[]): string[][]`, `downloadCsv(fileName: string, rows: string[][]): void`.

- [ ] `toCsv` joins with `\r\n`, quotes cells containing `,`, `"`, `\n` or `\r`, and doubles embedded quotes.
- [ ] Template rows: `[['EC Number','Name','Position']]`.
- [ ] Export rows: header `EC Number,Name,Position,Status` + one row per staff member, `Active`/`Inactive`.
- [ ] Tests cover escaping, template and export shapes.
- [ ] Run `pnpm test -- csv`.
- [ ] Commit.

### Task 4: Regenerate API types

- [ ] Run the backend locally (`dotnet run --project backend/ClockIn.Api --urls http://localhost:5080`), then `pnpm generate:api`.
- [ ] Confirm the new staff request/response schemas exist in `frontend/app/lib/types.ts`.
- [ ] Commit.

### Task 5: Staff page, nav and import downloads

**Files:**
- Create: `frontend/app/pages/staff.vue`
- Modify: `frontend/app/components/admin/AdminHeader.vue`
- Modify: `frontend/app/pages/import.vue`

**Interfaces:**
- Consumes: Tasks 2-4 endpoints, types and CSV helper.

- [ ] `AdminHeader`: `AdminSection = 'dashboard' | 'sheet' | 'staff'`; nav items Dashboard, Daily sheet, Staff; `/import` passes `active="staff"`.
- [ ] `staff.vue`: load `GET /api/staff`, search box, table EC/Name/Position/Status, Add and Edit modals (UModal + UForm fields), deactivate/reactivate with a confirm, error alerts, 401 redirect to login.
- [ ] `import.vue`: Download template and Download all staff buttons (using `GET /api/staff` for the latter), plus a "Back to staff" link.
- [ ] Run `pnpm typecheck` and `pnpm test`.
- [ ] Commit.

### Task 6: Verify and deploy

- [ ] `dotnet test backend` and `dotnet test infrastructure` pass.
- [ ] `pnpm test`, `pnpm typecheck`, `pnpm generate` pass.
- [ ] Deploy with `infrastructure/scripts/deploy-laptop.sh`, then on the tablet: add, edit, deactivate, reactivate, download template, download all, and re-import a file.
