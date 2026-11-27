# RustServer — AWS Systems Manager Parameter Store

**Canonical inventory:** `rust-server-platform/docs/architecture/aws-parameter-store.md`  
**AWS region:** `eu-central-1` (Frankfurt)  
**Tier:** `Standard` (max. 4 KiB per parameter)  
**Recorded:** 2026-10-27 — 13 parameter names returned by the operator's AWS CLI.

## Parameter hierarchy

```text
/rustserver/
├── operator/
│   ├── connection-env                String
│   └── ssh/
│       └── private-key               SecureString
├── rust/
│   └── server-env                    String
├── secrets/
│   ├── admin-password                SecureString
│   ├── admin-username                String
│   ├── github-bootstrap-token        SecureString
│   ├── github-plugins-token          SecureString
│   ├── github-updater-token          SecureString
│   ├── google-client-id              SecureString
│   └── google-client-secret          SecureString
├── tls/
│   └── development/
│       ├── certificate               SecureString
│       └── private-key               SecureString
└── topology/
    └── env                           String
```

## Meaning and destinations

| Parameter path under `/rustserver/` | Purpose / expected form |
| --- | --- |
| `operator/connection-env` | Entire Windows Operator connection configuration: `SSH_HOST`, `SSH_USER`, `SSH_PORT`, `SSH_KEY`, `UPDATER_PORT`, `TUNNEL_LOCAL_PORT`. |
| `operator/ssh/private-key` | Private SSH key for the **Windows operator only**; materialize at the local path referenced by `SSH_KEY`. Never send to VM/VPS. |
| `rust/server-env` | Complete `rust-server.env` for `/etc/rustserver/rust-server.env`. |
| `secrets/admin-username` | `ADMIN_USERNAME` for initial Auth provisioning. |
| `secrets/admin-password` | `ADMIN_PASSWORD` for initial Auth provisioning; review its retention after initialization. |
| `secrets/github-bootstrap-token` | `GITHUB_BOOTSTRAP_TOKEN` for bootstrap archive access. |
| `secrets/github-updater-token` | `GITHUB_UPDATER_TOKEN` for private service releases. |
| `secrets/github-plugins-token` | `GITHUB_PLUGINS_TOKEN` for plugin/config repositories. |
| `secrets/google-client-id` | `GOOGLE_CLIENT_ID` for RustServer.Auth (stored encrypted). |
| `secrets/google-client-secret` | `GOOGLE_CLIENT_SECRET` for RustServer.Auth. |
| `tls/development/certificate` | Development `mkcert` server certificate (`rust-clean.pem`), not the local root CA key. |
| `tls/development/private-key` | Matching development server private key (`rust-clean-key.pem`). |
| `topology/env` | Entire multi-line `topology.env` for `/etc/rustserver/topology.env`. |

## Scope and rules

- This file documents **parameter names, types and meanings only**. Never commit parameter values, PEM contents, access keys, or recovered `.env` files.
- For `SecureString` use the existing AWS-managed KMS key `alias/aws/ssm`.
- Store multi-line `.env` files as `String`, **not `StringList`**. The operator reported the types checked; the actual values were not inspected as part of this document.
- The AWS CLI profile is `rustserver-installer` on the **Windows operator**. AWS credentials are not required on VM/VPS; the operator fetches parameters and passes only required installation data through SSH.
- `Clean` removes the entire RustServer installation, including `/etc/rustserver/`. Do not preserve generated local copies as a clean-install workaround. **Update/Rollback are different operations** and must preserve state according to their existing contracts.
- Operator retrieves all parameters on Windows and passes installation data through SSH. The AWS-neutral remote helper writes Rust/topology/TLS to their canonical host paths before the existing Bootstrap reaches Nginx. Production remains unavailable until a separate production TLS source is configured.
- `rcon-password` is intentionally **not stored**: Bootstrap generates it. Production TLS is **not yet configured**; development `mkcert` certificates must not be used for public HTTPS. Never store or transfer `rootCA-key.pem`.
- Keep parameter paths stable; when changing this inventory, update this file and the relevant operator configuration together. Do not split the single `.env` parameters into separate AWS keys.
