# RustServer — AWS Parameter Store: структура ключей

```text
/rustserver/
├── secrets/
│   ├── github-bootstrap-token
│   ├── github-updater-token
│   ├── github-plugins-token
│   ├── google-client-id
│   ├── google-client-secret
│   ├── admin-username
│   └── admin-password
├── tls/
│   ├── certificate
│   └── private-key
├── topology/
│   ├── public-domain
│   ├── public-base-url
│   ├── web-url
│   ├── auth-url
│   ├── updater-url
│   ├── control-url
│   ├── versions-url
│   ├── plugins-url
│   ├── snapshots-url
│   ├── rcon-url
│   └── rcon-grpc-url
├── config/
│   ├── updater-release-channel
│   ├── updater-bind-address
│   ├── updater-port
│   └── rcon-password
└── rust/
    ├── server-path
    ├── server-port
    ├── query-port
    ├── level
    ├── seed
    ├── world-size
    ├── max-players
    ├── hostname
    ├── description
    ├── tick-rate
    ├── save-interval
    └── identity
```
