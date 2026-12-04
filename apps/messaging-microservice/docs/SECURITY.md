# Security (W45) — MessagingService

## Task 01 — East/West security

Internal (service-to-service) endpoints are protected with **JWT + a role claim**.
The `GET /internal/ping` endpoint requires a token whose `role` claim is
`internal-service`.

- **Authentication** — JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer`).
  A missing or invalid token returns `401`.
- **Authorization** — role-based. A valid token without `role: internal-service`
  returns `403`.
- **Mechanism** — the signing key is validated with `IssuerSigningKey`
  (HS256), `RoleClaimType = "role"` and `MapInboundClaims = false` so the role
  claim keeps its name.

The API gateway applies the same check for east/west routes via Ocelot
(`AuthenticationProviderKeys: ["Bearer"]` + `RouteClaimsRequirement:
{ "role": "internal-service" }`); the service also enforces it directly so a
caller cannot bypass the gateway.

## Task 02 — HashiCorp Vault

The east/west signing key is **not** in source. At startup the service reads it
from Vault (`secret/data/messaging` → `SigningKey`) using the KV v2 HTTP API and
a scoped, read-only token supplied via `VAULT_TOKEN`. If Vault is unavailable it
falls back to `Security:SigningKey` (local dev only).

Run Vault (local dev, HTTP, no TLS):

```sh
docker compose up -d vault          # config in vault/config.hcl
docker compose exec vault sh        # then: vault login  (root token)
vault secrets enable -path=secret kv-v2
vault kv put secret/messaging SigningKey=east-west-local-dev-signing-key-change-before-real-deployment-2026
printf 'path "secret/data/messaging" { capabilities = ["read"] }' | \
  vault policy write messaging-read -
vault token create -policy=messaging-read -no-default-policy -ttl=1h
```

Run the service with `VAULT_TOKEN` set; it logs
`Loaded east/west signing key from Vault.`

### Testing

- `/internal/ping` without a token → `401`; with a token lacking the role → `403`;
  with `role: internal-service` → `200`.
- Vault: an invalid token → `403`; reading another path → `403`; after
  `docker compose restart vault` the secret is unreachable until unsealed, and the
  service falls back gracefully.
