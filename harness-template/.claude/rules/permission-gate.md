# Permission gate for new pages / menus / APIs (mandatory)

> Applies to every new or changed page, route, menu item, list/detail page, dashboard
> aggregate, export, autocomplete, write endpoint, background job, AI tool, or role grant.
>
> **Hiding a menu is not authorization. `[Authorize]` alone is not authorization.
> A role-name check is not tenant isolation.** Until every layer below is closed,
> the task is not done and must not be reported as done.

## 0. Fill the Permission Card before coding

```markdown
### Permission card
- System / page:
- Route path / component:
- Menu registration key/path/order:
- Page-view permission code (for route meta and menu permission):
- Action permission codes (create/update/delete/export/approve/...):
- Authorized roles (explicit list; never "all logged-in users"):
- Existing roles/users to adjust:
- Tenant key and server-side source:
- Row scope: all / department subtree / department / self / custom:
- Sensitive fields / masking:
- Read endpoints (list, detail, count, stats, export, autocomplete):
- Write endpoints:
- Required tests:
```

If the role matrix or tenant source is unclear, **stop and ask**. Never default to
"all authenticated users" or "admin only". Never grant a role every menu of a system
by a broad `systemCode == "x"` filter; list allowed menu paths/permissions explicitly.

## 1. Menu layer

- Register the page as a menu and its actions as button permissions in the project's
  menu/permission registry.
- Put the page-view permission code on the page menu so menu data and token claims
  come from the same source.
- Add an idempotent incremental updater for existing databases; changing only a fresh
  install seed is not enough.
- Update existing role/user grants with an explicit allow-list and remove stale broad
  grants. Do not auto-grant a new page to all roles.
- Never trust role names such as `tenant_admin` as a global superuser.

## 2. Frontend layer

- Every route has a route permission guard / `meta.perm`.
- Sidebar uses the server-provided menu scope. An explicitly empty menu result is empty;
  never merge the local full menu back in.
- Local fallback menu items also carry permission codes; permission fetch failure is
  fail-closed.
- Hide/disable buttons using the same code as the API guard. UI hiding is UX only.
- Test direct URL entry, not only sidebar visibility.

## 3. Backend layer

- Define permission constants and role mapping in the service permission source.
- Every new read **and** write endpoint has an explicit permission guard.
  "All logged-in users may read" is not the default.
- Self-service exceptions must explicitly restrict to the server-side current user.
- Permission-source union (token claims + local role map) should be configured where
  both exist; missing permission returns 403/404 by project convention.

## 4. Data and tenant layer

Check every one of: list, detail by id, count/stats/dashboard, export, autocomplete,
batch operations, pre-write ownership check, background job/webhook/AI tool.

- New business tables carry a tenant key; queries filter it (global filter or
  explicit filter on every path, including joins, subqueries, counts and exports).
- Tenant and row scope are derived only from server-side identity/context. Never from
  query/body `tenantId`, `createdBy`, `ownerDeptId` or `userId` alone.
- Cross-tenant reads/writes return 404 semantics; update/delete validate ownership
  before mutation.
- Cache keys include tenant/scope. Jobs and internal calls preserve a verifiable tenant
  context (HMAC/secret/tenant claim).
- Scope resolution failure fails closed. Tenant admin != global admin.
- Tables without a tenant key cannot be claimed as tenant-isolated; migrate or write an
  explicit exception.
- Mask sensitive fields (salary, PII, contact details) separately from row visibility.

## 5. Required tests (all are part of done)

- [ ] anonymous -> 401
- [ ] unauthorized role / wrong permission -> 403 (including direct URL route guard)
- [ ] authorized role -> 200
- [ ] menu scope difference (authorized role sees page, other roles do not;
      empty server menu does not fall back to full local menu)
- [ ] new **read** endpoints return 403, not just write endpoints
- [ ] two tenants with same resource id cannot see/read/write each other
- [ ] stats / export / autocomplete / joins do not leak
- [ ] tampered tenantId/userId/createdBy cannot widen scope
- [ ] scope resolution failure -> fail-closed
- [ ] affected full regression + frontend build

## 6. Blockers (any one blocks merge)

- Business data endpoint with `[Authorize]` but no `[RequirePermission]`
- New route without `meta.perm`
- UMC/server menu empty -> local full menu fallback
- Local fallback menu without permission code
- Grant all menus via `Where(systemCode == "...")`
- Tenant admin treated as global admin
- Tenant/scope decided from request body/query
- List filtered but detail/count/export/autocomplete global
- UI-only hiding while API stays open

## 7. Definition of done

Copy the permission card into the PR/task and mark each item; if anything is not
done, report it as unfinished instead of claiming completion.
