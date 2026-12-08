# cohort-discovery-bridge

The Cohort Discovery Bridge. It polls a Cohort Discovery Task API (such as Hutch Relay) for
availability and distribution jobs, runs each one as a 5S-TES task, reads the result from S3 and
posts it back.

## What this chart deploys

| Component | Templates | Kind | Condition |
|---|---|---|---|
| bridge | bridge/deployment.yaml, bridge/service.yaml | Deployment, Service | bridge.enabled |
| | serviceaccount.yaml | ServiceAccount | serviceAccount.create |

The Service is `cofind-bridge` on port 80. The app serves `/health` (the probes), `/` and the
Hangfire dashboard at `/hangfire` (basic auth). The Bridge only makes outbound calls, so there is
no Ingress. To open the dashboard, run
`kubectl port-forward svc/cofind-bridge 8080:80 -n <namespace>` and browse to
`http://localhost:8080/hangfire`.

## What must already exist

- The Secret below.
- A PostgreSQL database the connection string points at. The app applies its EF Core migrations
  and creates Hangfire's tables on start.
- The Task API, the 5S-TES Submission API and the S3 store it reads results from.
- The trust bundle ConfigMap (`trustClusterCa.configMapName`), when `trustClusterCa.enabled`.

## What this chart does not install

PostgreSQL, the Task API, 5S-TES or an object store. The `cohort-discovery-bridge-stack` chart
provides the database and the Secret.

## Secrets

This chart does not create this Secret. The stack chart creates it from Vault.

| Secret | Key | Used for |
|---|---|---|
| `cofind-bridge-secret` | `connectionString` | PostgreSQL connection (`ConnectionStrings:DefaultConnection`) |
| | `tesToken` | Bearer token for the 5S-TES Submission API (`Tes:Token`) |
| | `s3AccessKey`, `s3SecretKey` | S3 login for TES results (`S3:AccessKey`, `S3:SecretKey`) |
| | `hangfirePassword` | Hangfire dashboard password (`Hangfire:Password`) |
| | `collectionPassword0`, `collectionPassword1`, ... | Task API password of each entry in `bridge.cohortDiscovery.collections`, by position |

## Set these on another cluster

| Value | SERP prod default |
|---|---|
| trustClusterCa.configMapName | overlay-castore |
| trustClusterCa.key | ca-certificates.crt |

## Parameters

| Name | Description | Default |
|---|---|---|
| nameOverride | Replaces the chart name in labels. | `""` |
| fullnameOverride | Prefix of object names. | `cofind` |
| imagePullSecrets | Pull secrets for the image. | `[]` |
| serviceAccount.create | Create a ServiceAccount. | `true` |
| serviceAccount.annotations | Its annotations. | `{}` |
| serviceAccount.name | Its name; empty uses the full name. | `""` |
| podSecurityContext | Pod security context. | `{}` |
| securityContext | Container security context. | non-root 1000, read-only root, no capabilities |
| trustClusterCa.enabled | Mount the cluster CA bundle over the system one. | `true` |
| trustClusterCa.configMapName | ConfigMap holding the bundle. | `overlay-castore` |
| trustClusterCa.key | Key in that ConfigMap. | `ca-certificates.crt` |
| trustClusterCa.mountPath | Where it is mounted. | `/etc/ssl/certs/ca-certificates.crt` |
| reloader.enabled | Restart the pod when its Secret changes (Stakater Reloader). | `true` |
| global.tag | Image tag when `bridge.image.tag` is empty. | `1.0.0` |
| global.config.aspnetEnvironment | `ASPNETCORE_ENVIRONMENT`. | `Development` |
| bridge.enabled | Deploy the Bridge. | `true` |
| bridge.image.repository | Image. | `harbor.federated-analytics.ac.uk/5s-tes/cohort-discovery-bridge` |
| bridge.image.tag | Image tag; empty uses `global.tag`. | `""` |
| bridge.image.pullPolicy | Pull policy. | `IfNotPresent` |
| bridge.containerPort | Port the app listens on. | `8080` |
| bridge.resources | Requests and limits. | 50m / 192Mi request, 384Mi limit |
| bridge.service.type | Service type. | `ClusterIP` |
| bridge.secretName | The Secret in **Secrets**. | `cofind-bridge-secret` |
| bridge.cohortDiscovery.baseUrl | Task API base URL (`Bridge:CohortDiscoveryBaseUrl`). | `http://relay/link_connector_api` |
| bridge.cohortDiscovery.project | 5S-TES project the tasks run under (`Bridge:Project`). | `Testing` |
| bridge.cohortDiscovery.pollIntervalSeconds | Seconds between Task API polls (`Bridge:PollIntervalSeconds`). | `10` |
| bridge.cohortDiscovery.collections | Collections this Bridge serves: `collectionId`, `treName`, `username` each. Passwords come from the Secret. | one `DEMO` collection |
| bridge.tes.baseUrl | 5S-TES Submission API base URL (`Tes:BaseUrl`). | `http://submission-api` |
| bridge.tes.submitPath | Path tasks are posted to (`Tes:SubmitPath`). | `/v1/tasks` |
| bridge.tes.pollIntervalSeconds | Seconds between checks on submitted tasks (`Tes:PollIntervalSeconds`). | `20` |
| bridge.tes.timeoutSeconds | Request timeout (`Tes:TimeoutSeconds`). | `480` |
| bridge.tes.submissionExpiryMinutes | Minutes before an unfinished submission is given up (`Tes:SubmissionExpiryMinutes`). | `10` |
| bridge.s3.serviceUrl | S3 endpoint for TES results (`S3:ServiceUrl`). | `http://rustfs-svc:9000` |
| bridge.s3.region | S3 region. | `us-east-1` |
| bridge.s3.useSsl | HTTPS to S3. | `false` |
| bridge.s3.forcePathStyle | Path-style S3 addressing. | `true` |
| bridge.hangfire.username | Hangfire dashboard user. | `admin` |

## Notes

- **One replica, always.** Each pod polls every configured collection, so a second pod would take
  the same jobs. The Deployment is fixed at one replica with the `Recreate` strategy.
- **Collection passwords are matched by position.** The first entry in
  `bridge.cohortDiscovery.collections` reads `collectionPassword0`, the next `collectionPassword1`.
  Reordering the list means reordering the Secret's keys.
- **The image registry is provisional.** `bridge.image.repository` and the Renovate hint assume the
  5S-TES Harbor project; change both if the image is published elsewhere.
