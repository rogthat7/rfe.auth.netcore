# Product Key & Signed Lease Licensing Integration (`sa-gallery` & RFE Apps)

This document defines the public wire protocol, signed lease JWT/JWKS contract, `sa-gallery` (`RfeAuthEnabled = false`) backend integration blueprint, and production rollout checklist for `rfe-auth-api` Product Key Licensing.

---

## 1. Protocol Overview

Client applications authenticate deployments using an opaque, high-entropy product key (`rfe_lic_<base64url>`) issued by `rfe-auth-api`. During verification, `rfe-auth-api` binds an `InstanceId` seat and returns a short-lived, offline-verifiable **ES256** (`ECDsa` P-256) signed lease JWT (`typ: "rfe-license+jwt"`).

### 1.1 Public & Key-Authenticated Endpoints

| Method & Route | Auth | Purpose |
| :--- | :--- | :--- |
| `POST /api/licenses/verify` | `[AllowAnonymous]` (Product Key) | Verify product key, enforce app binding / status / expiry / origin / `MaxInstances`, upsert activation seat, and mint signed lease JWT. |
| `POST /api/licenses/deactivate` | `[AllowAnonymous]` (Product Key) | Gracefully release an `InstanceId` activation seat (`Status = "Deactivated"`). |
| `GET /.well-known/license-jwks.json` | `[AllowAnonymous]` | Standard ES256 JWKS (`Cache-Control: public, max-age=3600`) containing current and any configured `PreviousPublicKeys`. |
| `GET /api/licenses/jwks.json` | `[AllowAnonymous]` | Alias for `/.well-known/license-jwks.json`. |

#### `POST /api/licenses/verify` Request & Response

Request:
```json
{
  "productKey": "rfe_lic_...",
  "appId": "sa-gallery",
  "instanceId": "sa-gallery-prod-01",
  "origin": "https://sa-gallery.example.com",
  "appVersion": "1.0.0"
}
```

Success (`200 OK`):
```json
{
  "success": true,
  "data": {
    "valid": true,
    "leaseToken": "eyJhbGciOiJFUzI1NiIsImtpZCI6Ii4uLiIsInR5cCI6InJmZS1saWNlbnNlK2p3dCJ9...",
    "expiresAt": "2026-12-09T12:00:00Z",
    "leaseTtlSeconds": 86400,
    "graceSeconds": 259200,
    "license": {
      "licenseId": "00000000-0000-0000-0000-000000000000",
      "appId": "sa-gallery",
      "keyPrefix": "rfe_lic_aB3x9K1m",
      "status": "Active",
      "expiresAt": null,
      "maxInstances": 2,
      "activeInstances": 1,
      "allowedOrigins": ["https://sa-gallery.example.com"],
      "features": { "tier": "pro" }
    }
  }
}
```

#### Machine-Readable Error Codes

Client backends MUST treat `401` and `403` responses with these `error` codes as **hard rejections** (purge any cached lease immediately and do not enter offline grace):

| HTTP Status | `error` Code | Meaning |
| :--- | :--- | :--- |
| `400` | `invalid_request` | Missing `productKey`, `appId`, or `instanceId`. |
| `401` | `invalid_key` | Key does not exist or belongs to a different application. |
| `403` | `license_revoked` | License was permanently revoked by an admin. |
| `403` | `license_suspended` | License is temporarily suspended by an admin. |
| `403` | `license_expired` | Hard `ExpiresAt` timestamp has passed. |
| `403` | `origin_not_allowed` | Requesting `origin` is not in the license's normalized `allowedOrigins`. |
| `403` | `instance_limit_exceeded` | `MaxInstances` active seats are already occupied by other `InstanceId`s. |

---

### 1.2 Signed Lease JWT & JWKS Specification

- **Header:** `alg: "ES256"`, `typ: "rfe-license+jwt"`, `kid: "<rfc7638-ec-thumbprint>"`
- **Claims:**
  - `iss`: `rfe-auth-api` issuer URL (e.g. `https://rfe-auth-api.onrender.com/`)
  - `aud`: Application slug (e.g. `"sa-gallery"`)
  - `sub`: `LicenseId` (GUID string)
  - `jti`: Unique token ID (GUID string)
  - `iat` / `nbf`: UTC issued-at / not-before Unix seconds
  - `exp`: `min(UtcNow + LeaseTtlSeconds, License.ExpiresAt)` (never outlives hard license expiry)
  - `app`: Application slug (`"sa-gallery"`)
  - `key_prefix`: Non-secret key prefix (e.g. `"rfe_lic_aB3x9K1m"`)
  - `instance_id`: Bound `InstanceId`
  - `max_instances`: Integer seat limit
  - `allowed_origins`: JSON array of normalized `scheme://host[:port]` origins (omitted if unrestricted)
  - `features`: Parsed `MetadataJson` entitlements object (omitted if unset)
  - `license_expires_at`: Unix seconds of hard `License.ExpiresAt` (omitted if perpetual)
  - `grace_seconds`: Recommended offline grace window in seconds (default `259200` = 72h)

---

## 2. `sa-gallery` Reference Architecture (`RfeAuthEnabled = false`)

When `RfeAuth:Enabled` is `false`, `sa-gallery` uses local user authentication instead of OIDC/PKCE against `rfe-auth`. To enforce commercial/deployment licensing in that mode without exposing `rfe-auth` secrets, integrate the client verification state machine below.

### 2.1 Configuration Contract (`sa-gallery`)

```json
{
  "RfeAuth": {
    "Enabled": false
  },
  "Licensing": {
    "AuthorityUrl": "https://rfe-auth-api.onrender.com",
    "AppId": "sa-gallery",
    "ProductKey": "",
    "InstanceId": "",
    "Origin": "https://sa-gallery.example.com",
    "LeaseTtlFallbackGraceHours": 72,
    "RefreshIntervalHours": 6,
    "PinnedJwksJson": ""
  }
}
```

### 2.2 Stable `InstanceId` Rule

**Do NOT default `InstanceId` to bare `Environment.MachineName` on Docker or Render.** Container hostnames change on every deploy/scale event and will exhaust `MaxInstances` seats.

Resolve `InstanceId` in strict priority order:
1. Explicit `Licensing:InstanceId` environment variable / config value (recommended for single-replica Render deployments, e.g. `sa-gallery-prod-01`).
2. Persisted `instance_id` loaded from `sa-gallery`'s own PostgreSQL settings table or persistent disk volume.
3. Generate `Guid.NewGuid().ToString("N")` **once**, persist it to the database/volume, and reuse it across restarts.

### 2.3 Startup, Background Refresh & Render Cold-Start State Machine

`rfe-auth-api` runs on Render's free tier (`plan: free` in `render.yaml`) and may experience 30–60s cold starts after idling.

1. **Local Lease Store:** Persist `{ leaseToken, jwksJson, lastVerifiedAt, lastHardErrorCode }` in `sa-gallery`'s database or persistent volume.
2. **Startup Verification:**
   - Load cached `leaseToken` and `jwksJson` (falling back to `Licensing:PinnedJwksJson` if `jwksJson` is not cached yet).
   - If a valid cached or in-grace `leaseToken` exists, **do not block startup** waiting for Render to wake up — trigger a non-blocking 10s background refresh.
   - If no valid cached lease exists (first boot / purged lease), call `POST {AuthorityUrl}/api/licenses/verify` with a **25–35s timeout** and 1–2 retries on transient 5xx/timeout errors.
   - Fetch `GET {AuthorityUrl}/.well-known/license-jwks.json` on initial boot and whenever a lease JWT arrives with an unknown `kid`.
3. **Background Refresh (`BackgroundService`):**
   - Refresh every `RefreshIntervalHours` (e.g., `6h`, or at 50% of remaining `leaseTtlSeconds`) with small random jitter.
   - **Hard Rejection (`401` / `403`):** Immediately purge the cached `leaseToken` from local storage and transition `LicenseState` to `Invalid` / `Revoked`.
   - **Transient Failure (5xx, DNS, timeout, Render cold start):** Preserve the cached `leaseToken` and remain operational while within the grace window.
4. **Local Lease Validation (`ILicenseStateProvider`):**
   - Verify ES256 signature against cached JWKS (`ValidateIssuer = true`, `ValidateAudience = true` -> `"sa-gallery"`, `ClockSkew = TimeSpan.FromMinutes(5)`, `ValidateLifetime = false` initially so grace can be evaluated explicitly).
   - Verify custom claims:
     - `app == "sa-gallery"`
     - `instance_id == currentInstanceId`
     - If `allowed_origins` claim is present, verify normalized `Licensing:Origin` is included.
   - Evaluate expiry state against UTC now:
     - If `license_expires_at` is present and `now > license_expires_at`: **`Expired`** (hard expiry; **never** enter grace past `license_expires_at`).
     - Else if `now <= jwt.ValidTo`: **`Valid`**.
     - Else if `now <= jwt.ValidTo + graceWindow` (from `grace_seconds` claim or `LeaseTtlFallbackGraceHours`): **`Grace`** (operational; emit warning log).
     - Else: **`Expired`** (fail closed).

### 2.4 `LicenseEnforcementMiddleware` & Login Gate

When `RfeAuth:Enabled == false`:
- Register `LicenseEnforcementMiddleware` after health checks and before protected endpoints.
- **Allowlist:** `/health`, `/ready`, and (if runtime activation UI is enabled) `/api/license/status` and `/api/license/activate`.
- **Gate:** Reject all protected API endpoints **and** local login endpoints (e.g., `POST /api/auth/login`) with `403 Forbidden` when `LicenseState` is not `Valid` or `Grace`:
  ```json
  {
    "error": "license_invalid",
    "reason": "license_expired"
  }
  ```

---

## 3. Self-Service Request & Approval Portal

Deployments without an issued Product Key (for example, `sa-gallery` rendering a **"License Required / Unconfigured"** screen when `RfeAuthEnabled = false`) can send operators directly to the self-service portal in `rfe.auth.web` instead of asking them to contact an admin out-of-band.

### 3.1 `sa-gallery` Portal Deep-Link UX

Link from the client app's unconfigured / license-required banner or settings screen to:

```text
https://rfe-auth-web.onrender.com/request-license?appId=sa-gallery&instanceId=<instanceId>&origin=<urlEncodedOrigin>
```

Supported query parameters on `/request-license`:
- `appId`: Pre-selects the target application slug (e.g. `sa-gallery`).
- `instanceId`: Pre-fills the deployment's stable `InstanceId` (e.g. `sa-gallery-prod-01`).
- `origin`: URL-encoded deployment origin (e.g. `https%3A%2F%2Fsa-gallery.example.com`).
- `org` / `email` *(optional)*: Pre-fills organization and requester email.
- `mode=status&requestId=<guid>&trackingCode=<rfe_req_...>` *(optional)*: Opens the **Check Status** tab directly.

### 3.2 Public Request & Status Endpoints

| Method & Route | Auth & Rate Limit | Purpose |
| :--- | :--- | :--- |
| `POST /api/licenses/requests` | `[AllowAnonymous]`, `5 req / 15 min` per IP | Submit a Product Key request; returns `requestId` and a **one-time** `rfe_req_...` `trackingCode`. |
| `GET /api/licenses/requests/status` | `[AllowAnonymous]`, `30 req / 1 min` per IP | Check request status via `requestId` + (`email` or `trackingCode`). |

#### `POST /api/licenses/requests` Request & Response

Request:
```json
{
  "appId": "sa-gallery",
  "requesterName": "Alex Rivera",
  "requesterEmail": "alex@example.com",
  "organization": "Example Studio",
  "instanceId": "sa-gallery-prod-01",
  "origin": "https://sa-gallery.example.com",
  "requestedMaxInstances": 2,
  "useCaseNotes": "Production gallery deployment",
  "companyWebsite": ""
}
```
*(Note: `companyWebsite` is a hidden honeypot field; automated clients should omit it or leave it empty.)*

Success (`201 Created`):
```json
{
  "success": true,
  "data": {
    "requestId": "11111111-1111-1111-1111-111111111111",
    "appId": "sa-gallery",
    "status": "Pending",
    "trackingCode": "rfe_req_...",
    "createdAt": "2026-12-09T02:30:00Z"
  }
}
```

Request & Status Error Codes:
- `400 invalid_request`: Validation failed (invalid email, `requestedMaxInstances` outside `1..50`, non-HTTP(S) `origin`, or missing status verifier).
- `404 application_not_found`: Target `appId` does not exist.
- `409 duplicate_pending_request`: A `Pending` request already exists for the same `(appId, requesterEmail, instanceId)`.
- `429 pending_request_limit_exceeded`: Requester email has reached the pending request cap (`3` pending requests per email).
- `429 rate_limit_exceeded`: IP exceeded ASP.NET Core fixed-window limit (`5 req / 15 min` on submit, `30 req / 1 min` on status).
- `404 request_not_found` *(status lookup)*: Returned uniformly whenever `requestId` does not exist or neither `email` nor `trackingCode` matches.

#### `GET /api/licenses/requests/status` Contract

Query: `GET /api/licenses/requests/status?requestId=<guid>&trackingCode=<rfe_req_...>` (or `&email=<requesterEmail>`).

Success (`200 OK`):
```json
{
  "success": true,
  "data": {
    "requestId": "11111111-1111-1111-1111-111111111111",
    "appId": "sa-gallery",
    "organization": "Example Studio",
    "requestedMaxInstances": 2,
    "status": "Approved",
    "createdAt": "2026-12-09T02:30:00Z",
    "reviewedAt": "2026-12-09T02:35:00Z",
    "reviewNotes": "Approved for production",
    "issuedKeyPrefix": "rfe_lic_aB3x9K1m"
  }
}
```
*(Privacy guarantee: the status endpoint exposes only `issuedKeyPrefix`, never the plaintext `productKey`.)*

### 3.3 Admin Review Flow (`rfe.auth.web` & `AdminOnly` API)

1. Admins review pending submissions in `rfe.auth.web` under **Applications -> License Requests** (or via `?tab=requests&app=sa-gallery`).
2. Backing `AdminOnly` endpoints:
   - `GET /api/licenses/requests?status=&appId=` — Lists requests sorted `Pending` first, then `CreatedAt DESC`.
   - `POST /api/licenses/requests/{requestId}/approve` — Atomically (`SELECT ... FOR UPDATE`) approves the request, issues a new `rfe_lic_...` Product Key (returning the plaintext `productKey` once in `data.license.productKey`), and optionally emails the requester (`sendEmail`, default `true`). Pass `allowedOrigins: []` to explicitly clear origin restrictions.
   - `POST /api/licenses/requests/{requestId}/reject` — Atomically rejects the request with optional `reason` and optional email notification (`sendEmail`).

---

## 4. Signing Key Generation, `sa-gallery` Registration & Rollout Checklist

### 4.1 Generate an ECDSA P-256 Signing Keypair

Run locally (never commit the private key):

```bash
# Generate PKCS#8 PEM private key (P-256 / prime256v1)
openssl ecparam -name prime256v1 -genkey -noout | openssl pkcs8 -topk8 -nocrypt -out license-private.pem

# Optional: inspect public key for pinning/rotation
openssl ec -in license-private.pem -pubout -out license-public.pem

# Format as single-line \n-escaped string for Render env var LicenseSigning__PrivateKeyPem
awk '{printf "%s\\n", $0}' license-private.pem
```

Also generate a random 32-byte hex pepper for `LicenseSigning__KeyPepper`:

```bash
openssl rand -hex 32
```

### 4.2 Configure Render (`rfe-auth-api`) Before Deploying

In the Render Dashboard for `rfe-auth-api` -> **Environment**:
1. Set `LicenseSigning__PrivateKeyPem` = single-line `\n`-escaped (or multiline) PKCS#8 PEM from §4.1.
2. Set `LicenseSigning__KeyPepper` = 64-char hex secret from §4.1 (keep stable across deploys; changing it invalidates existing `KeyHash` lookups).
3. Leave `LicenseSigning__PreviousPublicKeys` empty initially (populate with semicolon-delimited public PEMs or JWKs during key rotation).
4. Confirm `LicenseSigning__DefaultLeaseTtlSeconds` (`86400`) and `LicenseSigning__DefaultGraceSeconds` (`259200`) match `render.yaml`.
5. Deploy `rfe-auth-api` and confirm EF Core startup migrations (`20261208144300_AddProductKeyLicensing` and `20261209022922_AddLicenseRequests`) complete cleanly.

### 4.3 Register `sa-gallery` & Issue the First Product Key

1. Sign in as an `"Admin"` user on `rfe-auth` (`POST /api/auth/login` or `rfe.auth.web` PKCE login) to obtain an Admin Bearer token.
2. Register `sa-gallery` (requires an `"Admin"` Bearer token since `POST /api/applications` enforces `[Authorize(Policy = "AdminOnly")]`):
   ```bash
   curl -X POST https://rfe-auth-api.onrender.com/api/applications \
     -H "Authorization: Bearer <ADMIN_BEARER_TOKEN>" \
     -H "Content-Type: application/json" \
     -d '{
       "appId": "sa-gallery",
       "displayName": "SA Gallery",
       "description": "SA Gallery backend application",
       "allowedRoles": ["appUser", "Admin"]
     }'
   ```
3. Issue a product key for `sa-gallery` (plaintext `productKey` is returned **once**):
   ```bash
   curl -X POST https://rfe-auth-api.onrender.com/api/licenses \
     -H "Authorization: Bearer <ADMIN_BEARER_TOKEN>" \
     -H "Content-Type: application/json" \
     -d '{
       "appId": "sa-gallery",
       "label": "SA Gallery Production",
       "maxInstances": 2,
       "allowedOrigins": ["https://sa-gallery.example.com"],
       "metadata": { "tier": "pro" }
     }'
   ```
4. Verify JWKS discovery and test verification:
   ```bash
   curl https://rfe-auth-api.onrender.com/.well-known/license-jwks.json

   curl -X POST https://rfe-auth-api.onrender.com/api/licenses/verify \
     -H "Content-Type: application/json" \
     -d '{
       "productKey": "<PLAINTEXT_KEY_FROM_STEP_3>",
       "appId": "sa-gallery",
       "instanceId": "sa-gallery-prod-01",
       "origin": "https://sa-gallery.example.com",
       "appVersion": "1.0.0"
     }'
   ```
5. Configure `sa-gallery` environment variables (`RfeAuth__Enabled=false`, `Licensing__AuthorityUrl=https://rfe-auth-api.onrender.com`, `Licensing__AppId=sa-gallery`, `Licensing__ProductKey=<PLAINTEXT_KEY>`, `Licensing__InstanceId=sa-gallery-prod-01`, `Licensing__Origin=https://sa-gallery.example.com`).
