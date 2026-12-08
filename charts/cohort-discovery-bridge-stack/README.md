# cohort-discovery-bridge-stack

The Cohort Discovery Bridge for a shared cluster: the `cohort-discovery-bridge` chart as an Argo CD
Application, its PostgreSQL database, its Secrets from Vault and NetworkPolicies.

## What this chart deploys

| Template | Kind | Name | Sync wave | Condition |
|---|---|---|---|---|
| secrets.yaml | VaultSecret | `cofind-bridge-secret`, `cofind-bridge-postgres-secret` | 1 | `secrets.provider: vault` |
| postgres.yaml | CloudNativePG Cluster | `postgres` (Services `postgres-rw`, `postgres-ro`) | 3 | always |
| postgres.yaml | ObjectStore, ScheduledBackup | `postgres-store`, `postgres-backup` | 3 | `postgres.backups.enabled` |
| postgres.yaml | PodMonitor | `postgres-pm` | 4 | `global.monitoring.enabled` |
| bridge.yaml | Application | `cohort-discovery-bridge` | 5 | `bridge.enabled` |
| netpol.yaml | NetworkPolicy | see **Network policies** | none | `networkPolicy.enabled` |

## What must already exist

- The CloudNativePG operator with the Barman Cloud plugin, the Vault operator
  (`redhatcop.redhat.io` VaultSecrets), the Prometheus operator, Argo CD and Stakater Reloader.
- The Argo CD project `global.argoProject`, allowed to deploy to `global.namespace`, and the
  `harbor.federated-analytics.ac.uk/5s-tes/chart` registry registered with Argo CD.
- The Vault keys below.
- The Task API, the 5S-TES Submission API and S3 store the Bridge talks to.

## What this chart does not install

The Task API (such as Hutch Relay), 5S-TES, the S3 store, Keycloak or Vault. No Velero Schedule:
the only data is the database, which CloudNativePG backs up.

## Vault reference

All keys live in one KV secret at `vault.secretPath`.

| Vault key | Secret | Secret key |
|---|---|---|
| `postgres_password` | `cofind-bridge-postgres-secret` | `password` (the database owner `cofind_bridge`) |
| `postgres_password` | `cofind-bridge-secret` | inside `connectionString` |
| `tes_token` | `cofind-bridge-secret` | `tesToken` |
| `s3_access_key` | `cofind-bridge-secret` | `s3AccessKey` |
| `s3_secret_key` | `cofind-bridge-secret` | `s3SecretKey` |
| `hangfire_password` | `cofind-bridge-secret` | `hangfirePassword` |
| `collection_password_0`, `collection_password_1`, ... | `cofind-bridge-secret` | `collectionPassword0`, `collectionPassword1`, ... one per entry in `bridge.cohortDiscovery.collections`, by position |

With `postgres.backups.enabled`, `cofind-bridge-postgres-secret` also reads
`postgres.backups.vault.accessKeyField` and `secretKeyField` from `postgres.backups.vault.path`, an
existing path, into `backupAccessKey` and `backupSecretKey`.

With `secrets.provider: existing`, no VaultSecret renders and both Secrets must already exist with
these names and keys.

## Network policies

All ingress and egress in `global.namespace` is denied, then:

| Policy | Allows |
|---|---|
| `allow-same-namespace` | Any pod to any pod in the namespace, which covers the Bridge to `postgres-rw` |
| `allow-dns` | DNS to `networkPolicy.dnsIPs` |
| `allow-bridge-egress` | The Bridge to `networkPolicy.bridgeEgress`, only when that list is set |
| `allow-cnpg` | The CloudNativePG operator and Prometheus to the database; the database to the API server and, with backups on, the backup store |
| `allow-extra-ingress`, `allow-extra-egress` | `networkPolicy.extraIngress`, `extraEgress` for every pod |

**`networkPolicy.bridgeEgress` must be set.** The Bridge calls the Task API, the 5S-TES Submission
API and S3, all outside this namespace. With the list empty, those calls are blocked. Each entry is
a NetworkPolicy egress rule, for example an `ipBlock` and port per service.

## Keycloak

None. The Bridge logs in to the Task API with basic auth per collection and to 5S-TES with the
static `tes_token`.

## Set these on another cluster

| Value | SERP prod default |
|---|---|
| global.storageClass | ceph-block |
| global.trustClusterCa | `overlay-castore` / `ca-certificates.crt` |
| networkPolicy.dnsIPs | `10.54.0.10/32`, `169.254.20.10/32` |
| networkPolicy.apiServerIPs | the five SERP prod API server addresses |
| networkPolicy.prometheusNamespace | hiru-mgmt-monitoring |
| networkPolicy.cnpgOperatorNamespace | cnpg-system |
| networkPolicy.backupStoreNamespace | rook-ceph |

## Parameters

| Name | Description | Default |
|---|---|---|
| global.argoProject | Argo CD project of the Application. | `cohort-discovery-bridge` |
| global.namespace | Namespace everything goes in. Required. | `serp-AAAA-cohort-discovery-bridge` |
| global.storageClass | Storage class of the database. | `ceph-block` |
| global.trustClusterCa | CA bundle settings, passed to the Bridge. | `overlay-castore` bundle, enabled |
| global.monitoring.enabled | Render the database PodMonitor. | `true` |
| secrets.provider | `vault` renders the VaultSecrets; `existing` expects the Secrets. | `vault` |
| vault.role | Vault Kubernetes-auth role. Required. | `AAAA_TENANT` |
| vault.secretPath | KV path of this stack's keys. Required. | `kvv2/data/prod/AAAA_TENANT/cohort-discovery-bridge` |
| vault.authPath | Vault auth mount. | `kubernetes` |
| vault.serviceAccount | ServiceAccount the operator logs in as. | `default` |
| bridge.enabled | Deploy the Bridge Application. | `true` |
| bridge.chartVersion | `cohort-discovery-bridge` chart version. | `1.0.0` |
| bridge.imageVersion | Bridge image tag. | `1.0.0` |
| bridge.imagePullSecrets | Pull secrets, passed to the Bridge. | `[]` |
| bridge.resources | Bridge requests and limits. | 50m / 192Mi request, 384Mi limit |
| bridge.cohortDiscovery.baseUrl | Task API base URL. Required. | `https://cohort-discovery.example.ac.uk/link_connector_api` |
| bridge.cohortDiscovery.project | 5S-TES project the tasks run under. Required. | `AAAA_PROJECT` |
| bridge.cohortDiscovery.pollIntervalSeconds | Seconds between Task API polls. | `10` |
| bridge.cohortDiscovery.collections | `collectionId`, `treName`, `username` per collection. Required. | one placeholder entry |
| bridge.tes.baseUrl | 5S-TES Submission API base URL. Required. | `https://submission-api.example.ac.uk` |
| bridge.tes.submitPath | Path tasks are posted to. | `/v1/tasks` |
| bridge.tes.pollIntervalSeconds | Seconds between checks on submitted tasks. | `20` |
| bridge.tes.timeoutSeconds | Request timeout. | `480` |
| bridge.tes.submissionExpiryMinutes | Minutes before an unfinished submission is given up. | `10` |
| bridge.s3.serviceUrl | S3 endpoint for TES results. Required. | `https://s3.example.ac.uk` |
| bridge.s3.region | S3 region. | `us-east-1` |
| bridge.s3.useSsl | HTTPS to S3. | `true` |
| bridge.s3.forcePathStyle | Path-style S3 addressing. | `true` |
| bridge.hangfire.username | Hangfire dashboard user. | `admin` |
| postgres.instances | Database instances. | `1` |
| postgres.imageTag | CloudNativePG PostgreSQL image tag. | `16.15` |
| postgres.storageSize | Database volume size. | `2Gi` |
| postgres.resources | Database requests and limits. | 100m / 256Mi request, 512Mi limit |
| postgres.backups.enabled | Barman Cloud backups. | `true` |
| postgres.backups.destinationPath | Backup bucket path. Required with backups. | `s3://AAAA_BUCKET/cohort-discovery-bridge` |
| postgres.backups.endpointURL | Backup S3 endpoint. Required with backups. | `AAAA_S3_ENDPOINT` |
| postgres.backups.endpointCASecret | Secret holding the backup store's CA as `ca.crt`. | `AAAA_CA_SECRET` |
| postgres.backups.retention | How long backups are kept. | `30d` |
| postgres.backups.schedule | Base backup schedule, six fields, seconds first. | `0 0 2 * * *` |
| postgres.backups.vault.path | Existing Vault path of the backup store's keys. | `AAAA_EXISTING_BACKUP_CREDENTIAL_PATH` |
| postgres.backups.vault.accessKeyField | Its access key field. | `access_key` |
| postgres.backups.vault.secretKeyField | Its secret key field. | `secret_key` |
| networkPolicy.enabled | Render the NetworkPolicies. | `true` |
| networkPolicy.dnsIPs | Node-local DNS addresses. | SERP prod |
| networkPolicy.apiServerIPs | API server addresses, for the database. | SERP prod |
| networkPolicy.prometheusNamespace | Prometheus namespace. | `hiru-mgmt-monitoring` |
| networkPolicy.cnpgOperatorNamespace | CloudNativePG operator namespace. | `cnpg-system` |
| networkPolicy.backupStoreNamespace | Backup store namespace. | `rook-ceph` |
| networkPolicy.bridgeEgress | Egress rules for the Bridge's outside calls. | `[]` |
| networkPolicy.extraIngress | Extra ingress rules for every pod. | `[]` |
| networkPolicy.extraEgress | Extra egress rules for every pod. | `[]` |
