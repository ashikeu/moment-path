# Moment Path — API Conventions

Last updated 2026-11-25 (Phase 1). Conventions established here apply to every endpoint added
in later phases.

## 1. Versioning

URL-segment versioning: `/api/v{version}/...`, for example `/api/v1/ping`.

- `AssumeDefaultVersionWhenUnspecified` is **off**. A client must state the version it was built
  against, so an unversioned call fails loudly instead of silently binding to whatever the
  server currently considers default.
- `ReportApiVersions` is on, so responses advertise supported versions.
- Health endpoints are deliberately unversioned (`/health/live`, `/health/db`): they describe
  the process, not the product contract.

## 2. Success responses

JSON, camelCase (ASP.NET Core default). Each endpoint has a named contract type in
`MomentPath.Contracts`, never an anonymous object, so the mobile client and the server share one
definition of the payload.

## 3. Error responses

Every failure returns one shape:

```json
{
  "error": {
    "code": "not_found",
    "message": "The requested resource does not exist.",
    "traceId": "0HNQB2CS2UOS3:00000001",
    "details": null
  }
}
```

- `code` comes from `ErrorCodes` and is part of the public contract: codes may be added, never
  renamed or repurposed. Clients branch on `code`, never on `message`.
- `message` is diagnostic, written for developers. The Flutter client maps `code` and failure
  kind to its own user-facing text and never shows `message` to a user.
- `traceId` correlates with the server log entry and is surfaced in the app's error views and
  diagnostics screen.
- `details` is populated only for `validation_failed`, one entry per offending field.

The envelope covers paths that never reach a controller as well: unmatched routes, wrong
methods, framework-level 401 and 403, rate-limit rejections, and unhandled exceptions. That
uniformity is enforced by `UseStatusCodePages`, `InvalidModelStateResponseFactory`, the rate
limiter's `OnRejected`, and `GlobalExceptionHandler`, with an explicitly configured fallback so
the middleware never drops back to RFC 7807 ProblemDetails and give clients a second shape to
parse.

### Current error codes

`validation_failed` · `malformed_request` · `unsupported_api_version` · `unauthenticated` ·
`session_expired` · `session_revoked` · `forbidden` · `not_found` · `conflict` · `rate_limited` ·
`internal_error` · `dependency_unavailable`

### Information disclosure

No exception message, type name or stack trace is ever returned, **in any environment**. During
development the API is published through a public ngrok tunnel, so "development only" disclosure
would in practice be internet-facing. This is asserted by a test that throws an exception whose
message contains a password, a server name and a coordinate pair, then verifies none of it
appears in the response body.

## 4. Rate limiting

Two fixed-window limiters, both partitioned by client IP with no queue:

| Policy | Limit | Applies to |
|---|---|---|
| global | 300 / minute | every endpoint |
| `authentication` | 20 / 5 minutes | `/api/v1/auth/*` |

Rejections return `429` with the standard envelope, code `rate_limited`, and a `Retry-After`
header. Health endpoints are exempt, because the diagnostics screen polls them: throttling them
would break the one tool for diagnosing a connectivity problem exactly when it is needed.

Both limits come from the `RateLimits` configuration section rather than being constants. The
right value depends on deployment and on how many users share an egress IP, and the integration
suite needs to drive the limiter deliberately. Hard-coded limits would have meant either a
flaky suite or an untested limiter.

Client IP is resolved from forwarded headers, so the limiter partitions by real device rather
than by the tunnel.

## 5. Reverse proxy and TLS

`UseForwardedHeaders` is enabled for `X-Forwarded-For` and `X-Forwarded-Proto`, with the known
networks and proxies lists cleared, because the tunnel endpoint is not a known address.

**HTTPS redirection is deliberately disabled.** ngrok terminates TLS and forwards plain HTTP to
localhost; a redirect would bounce the device to an `https://localhost` URL that does not exist
on the phone. The clearing of the proxy allow-list and the absence of redirection are both
development accommodations that must be revisited before any real deployment.

## 6. Endpoints implemented so far

| Method | Path | Auth | Purpose |
|---|---|---|---|
| GET | `/api/v1/ping` | none | Reachability, API version, server time for clock-skew detection |
| GET | `/health/live` | none | Liveness. Runs no checks, so it answers while SQL Server is down |
| GET | `/health/db` | none | Readiness, including SQL Server connectivity |
| GET | `/openapi/v1.json` | none, Development only | Generated OpenAPI document, one per API version |
| POST | `/api/v1/auth/google` | none | Exchange a Google ID token for a session; creates the account on first use |
| POST | `/api/v1/auth/refresh` | none | Rotate the refresh token |
| POST | `/api/v1/auth/signout` | none | Revoke a session; always 204 |
| GET | `/api/v1/users/me` | bearer | The profile of the signed-in owner |

See `AUTHENTICATION.md` for the session model, rotation and replay handling.

Health payloads carry structured per-check results so the in-app diagnostics screen can show
which dependency failed. They deliberately **discard** the health checks' own descriptions and
exception text, which routinely contain the server name, instance and credential mode — asserted
by a test that scans the response for connection-string fragments.

## 7. Conventions for later phases

- Cursor-based pagination for feeds and lists, not offset.
- Idempotency keys on every create that a mobile client may retry; the key is generated on the
  device and stored in the outbox so a retry cannot duplicate server state.
- Separate response contracts per audience (`Owner…`, `Mate…`, `Public…`), so exact coordinates
  are not a member of any publicly reachable type. See `ARCHITECTURE.md` section 2.2.
