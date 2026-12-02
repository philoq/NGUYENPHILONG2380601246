# Phase 1 and 2 regression checks

Estimate phase 2: run `--estimate-checks`, optionally with
`--estimate-fixture=docs/evidence/kg4-estimates-phase2-20261110/generated-fixture.json`.
The fixture is synthetic InMemory data. `node tests/estimate-panel.test.cjs`
uses that response to check the new estimate panel. No SQL database is modified.

Timing/identity regression: `--planning-place-checks` optionally accepts
`--planning-fixture=docs/evidence/kg4-timing-20261110/saved-fixture.json` to export
the synthetic save/reopen response. Run `node tests/itinerary-calendar.test.cjs
--fixture=docs/evidence/kg4-timing-20261110/saved-fixture.json` from the repository
root to check the actual response through the ICS helper. No user trip is modified.

KG-4 acceptance adds opt-in commands `--kg4-acceptance-checks` and
`--kg4-ui-fixture`. Both require isolated InMemory providers for legacy and KG;
the latter serves a loopback-only synthetic API on port 5014 for a separate web
build on port 3014. It never registers SQL or calls a model/real route provider.
The current signed-in local session may authenticate against the local JWT
configuration; keys and credentials are never printed or changed. Stop the fixture
to discard the in-memory data. See `docs/KG-4-NGHIEM-THU-VAN-HANH.md` for scenarios,
build separation, evidence and the explicit limits of real-data acceptance.

Knowledge graph KG-0/KG-1 is included in the complete regression run. Use
`--kg-checks` for isolated InMemory checks or `--kg-sql-checks` for a disposable
SQL Server database with its own migrations and SQL constraints/triggers. The SQL
test creates only a generated `TravelPlannerKgTest_<guid>` database and drops it
in `finally`; the application database is not a test fixture. See
`docs/KG-0-KG-1-TRIEN-KHAI.md` for contracts, deployment and acceptance cases.

KG-2 is also included. `--kg2-checks` uses fake Wikidata JSON and a fake HTTP
handler; `--kg-sql-checks` runs KG-1 and KG-2 against the isolated SQL database.
It tests checkpoint/retry/cancellation, parser evidence, source revisions, no
canonical writes and source-network boundaries. HTTP integration explicitly
disables the real collector. See `docs/KG-2-THU-THAP-WIKIDATA.md`.

Run from the repository root:

```powershell
dotnet run --project tests/Phase1.Regression/Phase1.Regression.csproj
```

The checks use an isolated EF Core InMemory database. They cover the GET route
attribute, full itinerary access for owner/member/pending invite/outsider, declining
only one's own pending invitation, retaining accepted memberships, removing pending
invitations, and inviting the same user again. No real database or Gemini API calls
are used.

The same command also runs Phase 2 checks: BCrypt registration/change and legacy
SHA-256 upgrades, protected account writes and public DTO serialization, AI JWT
ownership/validation, hub membership/identity/revocation and query-token scope.
It then starts a temporary local Kestrel server using InMemory storage for HTTP
and real WebSocket checks. Local socket permissions are required. It does not use
SQL Server, real users or external AI calls.

New passwords have 8–128 characters. Existing shorter passwords remain valid for
login and migrate on successful authentication. New hashes use enhanced BCrypt
with a SHA-384 prehash (work factor 12), prefixed with `bcrypt-sha384:` to distinguish
them from legacy SHA-256 and standard BCrypt. The prehash preserves long passwords
without BCrypt's 72-byte truncation; the existing 255-character database column fits
the stored format, so no schema migration is needed.

`PUT /api/Users/{id}` now accepts profile fields only, and both PUT and DELETE are
limited to the signed-in user's own ID. Registration still accepts `PasswordHash`
as the existing client wire name for the plaintext password. AI save ignores the
client's `OwnerId`. All hubs require JWT; only accepted members/owner can join
trip hubs, even when the itinerary is public. Browser query tokens are accepted
only under the four hub routes. Clients resend the latest token and rejoin groups
after reconnecting. A removed member's live connections are removed from groups.
The connection registry is local to one API process; a multi-instance deployment
will need shared subscription tracking and a SignalR backplane.

Phase 2 manual checks:

1. Log in with an existing SHA-256 account. Verify that login works and the stored
   hash changes once; a wrong password must not change it. Register a new account
   and change its password on each client.
2. On both web apps and Flutter, open chat, comments and notifications (web), and
   live location (Flutter). Reconnect the transport and verify updates continue.
3. Remove a connected member and verify their trip subscription no longer receives
   updates and their subsequent hub requests are denied.
4. Attempt foreign account edits/deletes and forged AI ownership; verify rejection
   or JWT ownership. Confirm responses containing nested User models omit hashes.

Flutter booking checks (from `travel_planner_app`):

```powershell
flutter test --no-pub test/booking_flow_test.dart
```

These cover the bookingId response contract, API errors, missing bookingId, viewing
the deposit, mock confirmation and retrying detail loading without creating another
booking.

Manual checks with a running API and app:

1. Sign in as owner and accepted member; open full private itinerary. A pending
   invite or outsider should receive 403; a missing itinerary should receive 404.
2. Decline an invitation on web and Flutter; refresh the pending list. Invite the
   user again and accept the new invitation. Simulate a network failure: Flutter
   must retain the invitation and offer another attempt.
3. Book on Flutter with valid dates/contact details. Verify the booking ID, total,
   deposit and pending status; then confirm the explicitly labeled mock payment.
   The API is configured through ApiConfig (Android emulator uses port 5004).
4. Fail the detail request after creating a booking. Retry from the order screen;
   no new booking should be created. Invalid contact fields should block submission.

Payments remain simulated in Phase 1; VNPay integration belongs to a later phase.
