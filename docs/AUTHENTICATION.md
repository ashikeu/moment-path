# Moment Path — Authentication and Sessions

Last updated 2026-11-25 (Phase 2).

## 1. The rule

**Google Sign-In is the only authentication method.** There is no password field, no
registration form, no forgot-password flow and no reset-password flow anywhere in this product,
on either side. A widget test asserts that the words "Password", "Forgot password",
"Create account", "Sign up" and "Email" appear nowhere on the sign-in screen, and that it
contains no text input at all.

First sign-in creates the account server-side, so a separate registration step would be a screen
with nothing to do.

## 2. The security model in one paragraph

A Google ID token proves who the user is exactly once, at exchange time, and is then discarded.
Everything afterwards uses a session this backend issued and can revoke. The access token is a
short-lived signed JWT; the long-lived part of the session is a refresh token that rotates on
every use, is stored only as a SHA-256 hash, and whose reuse is treated as evidence of theft.

## 3. Flow

```
Android app                          Backend                        Google
    │                                    │                              │
    │ 1. authenticate()                  │                              │
    │    serverClientId = web client ID  │                              │
    │───────────────────────────────────────────────────────────────────►│
    │◄─────────────────── Google ID token (aud = web client ID) ─────────│
    │                                    │                              │
    │ 2. POST /api/v1/auth/google        │                              │
    │    { idToken }                     │                              │
    │───────────────────────────────────►│ 3. GoogleJsonWebSignature    │
    │                                    │    .ValidateAsync(aud = ours)│
    │                                    │─────────────────────────────►│
    │                                    │◄──── signing certificates ───│
    │                                    │ 4. find or create account    │
    │                                    │    by sub, issue session     │
    │◄── access token + refresh token + profile ──│                     │
```

**Why `serverClientId` matters.** Passing the OAuth *web* client ID makes Google issue a token
whose audience is the backend. Without it the token is addressed to the app, and the backend
correctly refuses it.

**Why the audience is checked explicitly.** Without an expected audience,
`GoogleJsonWebSignature.ValidateAsync` accepts a token minted for *any* Google client. An
attacker could then present a token obtained by a completely unrelated app and be accepted.

**What the client is not trusted for.** The request body carries the ID token and nothing else.
Subject, email, display name and avatar are all read from the token after verification. If the
client could supply them, any caller could claim to be any account.

## 4. Identity

- The identity key is the Google `sub` claim, stored in `ExternalIdentities`.
- Email is stored as **profile data only**, and its index is deliberately **not** unique. A
  Google account's address can change; its subject cannot. A test asserts that two different
  subjects sharing one email address produce two accounts rather than one hijacking the other.
- Duplicate prevention is the unique index on `(Provider, Subject)`, not an application-level
  check. An integration test fires five concurrent first-time sign-ins and asserts exactly one
  account is created and exactly one response reports `isNewAccount`.

## 5. Session tokens

| | Access token | Refresh token |
|---|---|---|
| Form | Signed JWT (HS256) | 32 random bytes, base64url |
| Lifetime | 15 minutes | 30 days |
| Stored server-side | not at all | SHA-256 hash only |
| Revocable | no, expires | yes, immediately |
| Claims | `sub` (our user id), `mp_sid` (session id), `jti`, `iss`, `aud`, `exp`, `nbf`, `iat` | n/a |

The access token carries **only** what authorization needs. No email, no display name, no
location: a JWT is readable by anyone holding it, so every extra claim is data published to the
device and to anything that intercepts it.

The refresh token is hashed with plain SHA-256 rather than a password KDF. The input is 256 bits
of cryptographic randomness, so there is no dictionary to attack; the hash exists so that a
database disclosure yields no usable tokens.

Clock skew tolerance on validation is 30 seconds, not the library default of five minutes, which
would keep an expired 15-minute token working for a third of its lifetime again.

## 6. Rotation and replay detection

Every refresh issues a new session and marks the old one `ReplacedBySessionId`. Presenting an
already-rotated refresh token means someone captured it, because the legitimate client holds the
newer one.

The response is to **revoke every session for that user**, not just the presented one. We cannot
tell attacker from victim at that moment, so the user signs in again and the thief gains nothing.
Both the service unit test and the integration test assert that the legitimate newer token dies
too.

Reported to the client as `session_revoked` rather than a distinct replay code: that is what
happened from the client's point of view, and it avoids telling a caller holding a stolen token
that the theft was detected.

### Single-flight renewal on the device

Because reuse is treated as theft, the app must never refresh twice in parallel. Renewal goes
through one shared future in `AuthController.forceRefresh`, so several requests failing at once
trigger one refresh. A test drives three concurrent renewals and asserts the refresh token is
sent exactly once. Without this, a burst of expired-token requests would revoke the user's own
sessions.

## 7. Endpoints

| Method | Path | Auth | Notes |
|---|---|---|---|
| POST | `/api/v1/auth/google` | none | Exchange an ID token. Creates the account on first use. |
| POST | `/api/v1/auth/refresh` | none | Rotates the refresh token. |
| POST | `/api/v1/auth/signout` | none | Revokes the session. **Always 204**, whether or not the token existed. |
| GET | `/api/v1/users/me` | bearer | The owner's own profile. No endpoint takes a user id. |

Sign-out answers identically for a valid and an invalid token on purpose. Reporting the
difference would turn it into an oracle for testing whether a captured refresh token is still
live.

`/users/me` reads the user id from the validated token, never from a route or query parameter.
There is deliberately no "fetch user by id" endpoint: when other users' profiles become visible
in Phase 9, that will be a separate contract with relationship checks, not this one with a
parameter bolted on.

Failure mapping: invalid Google token or unknown refresh token → `401 unauthenticated`; expired
session → `401 session_expired`; revoked or replayed → `401 session_revoked`; suspended account
→ `403 forbidden`.

## 8. Rate limiting

The authentication endpoints have their own policy: **20 requests per 5 minutes per IP**, against
the global 300 per minute. These are the endpoints worth attacking — each one costs public-key
verification or a database write — and a legitimate client signs in rarely and refreshes about
once per access-token lifetime.

Limits are configuration (`RateLimits` section) rather than constants, so the integration suite
can stay within them and one focused test can deliberately exceed a tiny limit to prove the
rejection returns the standard envelope with code `rate_limited`.

## 9. Secrets and configuration

| Setting | Where it lives | Secret? |
|---|---|---|
| `GoogleAuth:ClientId` | `appsettings.json` | **No.** A client ID ships inside every APK. |
| `Jwt:SigningKey` | `dotnet user-secrets` in development, environment variable elsewhere | **Yes.** Never committed. |
| `Jwt:Issuer`, `Jwt:Audience`, lifetimes | `appsettings.json` | No |
| `PublicLocation:Secret` | `dotnet user-secrets` in development, environment variable elsewhere | **Yes, and the most consequential one here.** Never committed. |

`PublicLocation:Secret` is not an authentication setting, and it is in this table because this is
where the project's secrets are listed. It is **base64**, decoding to at least 32 bytes, and the
application refuses to start without a usable one (D-73). Generate one with
`openssl rand -base64 32`.

A stolen signing key forges sessions until it is rotated, and the damage stops there. This key turns
every coordinate the product has ever published back into the real one, retroactively and
permanently, because the published points are already in the world and the stored ones never move.
**It must not live wherever the database lives:** a backup holding both is a backup of everybody's
exact locations. Nothing in code can enforce that, which is why it is written here.

The signing key is 48 bytes of cryptographic randomness, base64url-encoded. Both options objects
are validated with `ValidateOnStart`, so a missing or too-short key fails at start-up rather than
on the first sign-in, where it would look like a client bug. `JwtTokenService` independently
refuses a key shorter than 32 bytes.

The OAuth client *secret* is never needed by this architecture and must never appear in the app
or the repository.

## 10. Device-side storage

Tokens live in platform secure storage (`flutter_secure_storage`), **not** in the app's Drift
database alongside ordinary settings. On Android that is Keystore-backed with AES-GCM and
RSA-OAEP key wrapping, so tokens are not readable from a filesystem copy or a backup extraction.

`resetOnError` is left at its default of true: if the Keystore entry becomes unreadable, which
happens after some reinstall-and-restore sequences, the stored value is discarded and the user
signs in again. The alternative is an app that throws on every launch forever.

At launch, a session whose refresh token has already expired is cleared rather than left to fail
on the first request, and a merely stale access token is renewed before the first request pays
for it.

## 11. Android configuration

| Item | Value |
|---|---|
| Package name | `com.softechlimited.moment_path_app` |
| Web client ID (`serverClientId`, and the backend's expected audience) | `317773376438-6ccc1v16risuv59e2omcuohq5sd0eqmb.apps.googleusercontent.com` |
| Registered Android SHA-1 (debug key, currently signs release builds) | `53:4A:BC:03:AC:FA:CE:F9:89:EB:60:82:67:73:8B:8A:E8:46:A7:B1` |

An Android OAuth client must exist in the same Google Cloud project with that package name and
that fingerprint, in addition to the web client. Without it, sign-in fails on device even though
the web client ID is correct — and the failure mode is a **silent cancellation**, not an error
message, which is why it is worth checking first when sign-in does not work.

Whenever the signing key changes, re-check what actually signed the build:

```
apksigner verify --print-certs build/app/outputs/flutter-apk/app-release.apk
```

A real release keystore is still required before publishing — tracked as I-20.

## 12. Client-side failure handling

`GoogleSignInService` translates the plugin's exception codes into outcomes the UI can act on:

| Outcome | Shown to the user |
|---|---|
| `cancelled` | **Nothing.** Dismissing the sheet is a choice, not an error. |
| `interrupted` | "Sign-in was interrupted. Check your connection and try again." |
| `configurationError` | Says the build is not configured and names the fingerprint/client ID mismatch, because the user can do nothing about it and a generic "sign-in failed" would send them in circles. |
| `noIdToken` | Google returned an account but no token; retry. |

A refusal from our own backend (`401`/`403`) signs the user out locally, because retrying cannot
help. A network or server failure during refresh leaves the session intact: the session is
probably still valid and only this attempt failed.

## 13. What the automated tests do not cover

The live `GoogleJsonWebSignature.ValidateAsync` path is **not** exercised by automated tests.
Doing so would require tokens signed by Google's private keys. The integration suite substitutes
only the verifier; everything else is production code. The real verification path is exercised by
manual sign-in on a device, and until that has been done it is not recorded as verified.

What *is* covered automatically: all seven rejection classifications through the service, account
creation and reuse, profile refresh, the email-is-not-identity rule, concurrent account creation,
rotation, replay revocation, expiry, sign-out semantics, and every failure-to-status mapping.
