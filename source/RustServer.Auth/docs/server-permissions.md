# Internal server permissions — contract v1

GET `${RUSTSERVER_AUTH_URL}/api/internal/server-permissions`

Control reads `RUSTSERVER_AUTH_URL` from the same platform topology as Auth.
Requests require neither an API key nor a cookie session.

- Successful request: 200 with the complete roster below and `Cache-Control: no-store`.
- Database failures fail the request; no partial roster is returned.

```json
{
  "users": [
    {"userId":"identity-1","userName":"admin","steamId64":"76561198123456789","role":"Admin"},
    {"userId":"identity-2","userName":"mod","steamId64":null,"role":"Moderator"}
  ]
}
```

Rows are ordered by ordinal userId with one row per privileged user. Admin wins
when both roles are assigned; Player-only users are excluded. Steam logins must
use provider `Steam`. ProviderKey must be a canonical 17-digit public individual
Steam ID (desktop instance, nonzero account), or that ID after exactly
`https://steamcommunity.com/openid/id/` or `http://steamcommunity.com/openid/id/`.
Whitespace, alternate hosts, query strings, trailing paths, and malformed IDs
are rejected. Missing or invalid logins, or multiple different IDs for one user,
produce null. Equivalent URL/raw keys for one user resolve to the same ID;
duplicate IDs across users remain visible for Control to block unsafe Apply.
A mixture of valid and invalid logins also produces null.

## API security boundary

Auth exposes this endpoint on its configured loopback listener. It does not
provide public proxy configuration or manage network access rules. Callers
must treat the returned privileged-user roster as internal service data.

## Authorization and contract validation

Role seeding now includes Moderator and remains idempotent. Admin/Player are
granted only during initial account creation in an empty database. Later starts
never repair or regrant existing users' roles. The initial administrator name
comes only from `ADMIN_USERNAME`; it does not designate an irrevocable
administrator or infer an installer from arbitrary current Admin accounts.

OpenAPI is generated at runtime through the existing AddAuthOpenApi pipeline,
with a 200 response and no authentication security requirement for this endpoint.
There is no checked-in generated contract artifact. Regenerate by running in
Development and requesting `/openapi/v1.json`. Integration tests verify the
JSON property names and anonymous access.

Run `dotnet build RustServer.Auth.slnx --configuration Release` and
`dotnet test RustServer.Auth.slnx --configuration Release`. The GitHub Actions
workflow runs both on feature pushes and pull requests.
