# API Gateway (Ocelot) — CA#2 Task 1

An Ocelot API gateway in front of the Bizcord **Messaging** microservice. It gives
the client a single entry point and keeps the microservice's real endpoints (and
their auth) abstracted behind one host:port.

The gateway is a standalone ASP.NET Core app (`.NET 10`, Ocelot 25) living in
`apps/api-gateway/`. It is cloned/derived from the course starter
(`patrickstolc/api-gateway`) and configured for our own routes. The microservice
itself stays in `apps/messaging-microservice/` and runs separately.

## Why a gateway

- **Single entry point** — the client talks to `http://localhost:8080` only, and
  never needs to know where the Messaging service actually lives.
- **Routing** — the gateway maps clean public paths to the microservice's
  internal paths and forwards the request.
- **Authentication & authorization at the edge** — tokens are validated once, at
  the gateway, and only authenticated requests reach the service.
- **Claim transformation** — the gateway forwards trusted identity (user id,
  role) from the validated token as headers, so the service receives identity it
  can trust instead of relying on client-supplied values.

## Routing configuration (Task 01)

Routes live in `src/Configuration/ocelot.messaging.json` (Ocelot merges
`src/Configuration/ocelot.*.json` into a generated `ocelot.json` at startup —
never edit the generated file). The gateway runs on `http://localhost:8080`; the
Messaging service is addressed at `host.docker.internal:5099` (its `dotnet run`
port) because the gateway runs inside Docker.

| Upstream (gateway) | Method | Downstream (Messaging) | Auth |
|---|---|---|---|
| `/messaging/health` | GET | `/health` | public |
| `/messaging/whoami` | GET | `/whoami` | Bearer |
| `/messaging/channels` | GET | `/channels` | Bearer |
| `/messaging/channels` | POST | `/channels` | Bearer + scope `channel.write` |
| `/messaging/channels/{channelId}` | GET | `/channels/{channelId}` | Bearer |
| `/messaging/channels/{channelId}/messages` | GET | `/channels/{channelId}/messages` | Bearer |
| `/messaging/channels/{channelId}/messages` | POST | `/channels/{channelId}/messages` | Bearer + scope `channel.write` |
| `/messaging/channels/{channelId}/members` | GET | `/channels/{channelId}/members` | Bearer |
| `/messaging/channels/{channelId}/members` | POST | `/channels/{channelId}/members` | Bearer + scope `channel.write` |
| `/messaging/channels/{channelId}/members/{userId}/role` | PATCH | `/channels/{channelId}/members/{userId}/role` | Bearer + role `admin` |

The `DownstreamHostAndPorts` uses `host.docker.internal` because inside the
gateway container `localhost` would be the gateway itself. If you run the gateway
with the .NET CLI instead of Docker, change the host to `localhost`.

## Authentication & authorization (Task 02)

Authentication is enforced at the gateway: a route with `AuthenticationOptions`
requires a valid JWT (`Bearer` scheme, `AuthenticationProviderKeys: ["Bearer"]`).
The gateway validates the token's signature and lifetime using the shared local
demo signing key (`appsettings.Development.json`) and then forwards the request.

Authorization is layered on top:

- **Scope-based** — `AllowedScopes` inside `AuthenticationOptions`. Write
  operations require the `channel.write` scope; a read-only token (e.g.
  `scope: channel.read`) is rejected.
- **Role-based** — `RouteClaimsRequirement` checks a claim value. The role-change
  endpoint requires `role: admin`; a `member` token is rejected.

Incoming claim names are preserved (`MapInboundClaims = false`), so `sub`, `role`
and `scope` can be referenced directly in the route configuration.

### Claim transformation

The gateway forwards trusted identity to the service so the service never has to
trust a client-supplied user id. Each protected route includes:

```json
"AddHeadersToRequest": {
  "X-UserId": "Claims[sub] > value",
  "X-Role":   "Claims[role] > value"
}
```

The starter removes any incoming `X-UserId` / `X-Role` header *before* applying
this transformation (see `src/Program.cs`), so a client cannot spoof the identity
by sending those headers itself — the values can only come from the validated
token.

To make this observable, the Messaging service exposes a `GET /whoami` endpoint
that simply echoes the `X-UserId` / `X-Role` headers it received. Through the
gateway it returns the token's claims; called directly (bypassing the gateway) it
returns whatever the caller supplied.

## Running it

1. **Messaging service** (needs RabbitMQ — see its own `docker-compose.yml`):

   ```sh
   cd apps/messaging-microservice
   dotnet run --project src/MessagingService/MessagingService.csproj
   # listens on http://localhost:5099
   ```

2. **Gateway** (Docker):

   ```sh
   cd apps/api-gateway
   docker compose up --build
   # http://localhost:8080  ·  Swagger at http://localhost:8080/swagger
   ```

The gateway does not start the microservice, its database or the broker — start
them yourself. Rebuild the gateway (`docker compose up --build`) after editing the
route files.

## Verifying

The gateway exposes a local **token faucet** (`POST /faucet`) that signs a JWT
with whatever claims you ask for. It is a teaching tool, not a login provider.

Mint three tokens and check each route behaves:

```sh
GW=http://localhost:8080

# 1) read-only member
curl -sS -X POST $GW/faucet -H 'Content-Type: application/json' \
  -d '{"claims":{"sub":"student-123","role":"member","scope":"channel.read"}}'
# 2) writer member
curl -sS -X POST $GW/faucet -H 'Content-Type: application/json' \
  -d '{"claims":{"sub":"student-123","role":"member","scope":"channel.write"}}'
# 3) admin
curl -sS -X POST $GW/faucet -H 'Content-Type: application/json' \
  -d '{"claims":{"sub":"admin-1","role":"admin","scope":"channel.write"}}'
```

Copy each response's `value` into `Authorization: Bearer <token>`, then:

```sh
# public — no token needed
curl -i $GW/messaging/health

# read — reader token works, no token / bad token → 401
curl -i $GW/messaging/channels -H 'Authorization: Bearer <reader-token>'

# write — reader token → 403, writer token → 201/200
curl -i -X POST $GW/messaging/channels -H 'Authorization: Bearer <writer-token>' \
  -H 'Content-Type: application/json' -d '{"name":"general","description":"…"}'

# role change — member token → 403, admin token → 200
curl -i -X PATCH $GW/messaging/channels/<id>/members/<uid>/role \
  -H 'Authorization: Bearer <admin-token>' \
  -H 'Content-Type: application/json' -d '{"roleType":"Moderator","changedBy":"admin-1"}'
```

To confirm claim transformation, use `/messaging/whoami`:

```sh
# a token whose sub is a GUID
SUB=11111111-2222-3333-4444-555555555555
TOK=$(curl -sS -X POST $GW/faucet -H 'Content-Type: application/json' \
  -d "{\"claims\":{\"sub\":\"$SUB\",\"role\":\"moderator\"}}" | jq -r .value)

# client tries to spoof identity — the gateway strips these and uses the token
curl -sS $GW/messaging/whoami \
  -H "Authorization: Bearer $TOK" \
  -H "X-UserId: HACKED-BOBBY" -H "X-Role: superadmin"
# -> {"userId":"11111111-2222-3333-4444-555555555555","role":"moderator"}

# the same call straight to the service (bypassing the gateway) leaks the spoofed values
curl -sS http://localhost:5099/whoami -H "X-UserId: HACKED-BOBBY"
# -> {"userId":"HACKED-BOBBY", ...}
```

The first call proves the forwarded identity comes from the validated token, not
the client; the second shows why the service must not be exposed directly.

> **Note on direct calls.** Authentication only protects requests that pass
> through the gateway. A direct call to the microservice (e.g. `:5099/channels`)
> bypasses it, so a real deployment must prevent that bypass before trusting the
> forwarded `X-UserId` / `X-Role` headers.
