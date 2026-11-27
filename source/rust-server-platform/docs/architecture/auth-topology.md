# Auth topology

`RUSTSERVER_AUTH_URL` is required in the platform topology file. Its sole initial
value is in `config/topology.env.example`; Auth and Control have no defaults.
Auth binds the validated HTTP loopback URL, Control uses it for the internal
permissions request, and Bootstrap renders Nginx upstreams from it.

Auth's systemd unit imports both auth.env (credentials) and topology.env
(address). Control already imports topology. Bootstrap renders the Auth
readiness port into Updater's existing registry schema. HealthHost is inherited
from [Defaults], as required by released Updater bundles. Registry rendering
rejects an Auth host different from that shared host; Nginx rendering still
supports all validated loopback URLs. It refuses an
existing registration that disagrees with topology. Updater itself does not
consume topology dynamically, so changing a port requires rendering/reviewing
Nginx and updating the Auth readiness registration, refreshing Updater's
applications, and restarting both services.

See the Auth address and port migration in `deploy/bootstrap/README.md`.
Existing units and topology files are preserved; coordinate the three releases
and the explicit migration before activation. No database or credential changes.

Auth template rendering uses `bash deploy/bootstrap/lib/render-auth-topology.sh`.
It reads the environment file as data and needs only Bash and sed. The older
Auth/PluginCatalog registry migrations still require Python; replacing them
is outside this change.
