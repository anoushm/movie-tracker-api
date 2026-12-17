# Movie Tracker API: Infrastructure

Infrastructure as Code (IaC) for the Movie Tracker API on Azure Container Apps, with Bicep. This file is the setup and operations reference; the root [`README.md`](../README.md) is the product and architecture overview.

## Architecture

**Deployed Azure resources (`main.bicep` and modules).** The user-assigned managed identity (MI) gives the Container App its role edges to Key Vault, ACR (Azure Container Registry) and Cosmos DB. The GitHub OIDC (OpenID Connect) principal gets its own Key Vault and Cosmos roles so workflow runs can authenticate.

```mermaid
flowchart LR
    MI["User-assigned MI<br/>movie-tracker-api-identity"]
    GH["GitHub OIDC principal"]
    KV["Key Vault<br/>movie-tracker-kv"]
    ACR["ACR<br/>movietracker"]
    COS["Cosmos DB<br/>movie-tracker-cosmos<br/>serverless + vector"]
    ENV["Container Apps Env<br/>movie-tracker-env"]
    APP["Container App<br/>movie-tracker-api"]
    LAW["Log Analytics<br/>movie-tracker-law"]
    AI["App Insights<br/>movie-tracker-ai"]
    OWN["RG Owner role<br/>budget email target"]
    BUD["Budget<br/>movie-tracker-budget"]
    MI -->|Secrets User| KV
    MI -->|AcrPull| ACR
    MI -->|Data Contributor| COS
    GH -->|Secrets User| KV
    GH -->|Data Contributor| COS
    APP --> MI
    APP --> ENV
    APP -->|image| ACR
    ENV --> LAW
    AI --> LAW
    APP --> AI
    BUD --> OWN
```

## File structure

**One module per concern.**

| File | Purpose |
|---|---|
| `main.bicep` | Top-level template; composes every module |
| `cosmos.bicep` | Cosmos account (serverless + NoSQL vector search), database `database`, container `chat-sessions`, data-plane role grant |
| `container-app.bicep` | Container App with Key Vault secret refs and env vars |
| `container-app-environment.bicep` | Container Apps Environment module (unused at the top level today; environment is inlined in `main.bicep`) |
| `acr.bicep` | Azure Container Registry |
| `acr-pull-role.bicep` | AcrPull role module (unused at the top level today; role is assigned inline in `main.bicep`) |
| `key-vault.bicep` | Key Vault, RBAC (Role-Based Access Control) enabled, SKU (Stock Keeping Unit, i.e. pricing tier) per environment type |
| `rbac.bicep` | User Key Vault Administrator access (only when `userPrincipalId` is set) |
| `log-analytics.bicep`, `app-insights.bicep` | Observability modules (unused at the top level today; both resources are inlined in `main.bicep`) |
| `budget.bicep` | Monthly cost budget with 80% actual and 100% forecast alerts |
| `demo.parameters.json` | Demo parameter values |
| `main.json` | ARM compiled output |

## Prerequisites

### 1. Key Vault secrets

**Four secrets, all pulled at Container App deploy time.** These must exist before the first infra deploy, or the Container App resource creation fails.

| Secret name | Description | How to obtain |
|---|---|---|
| `azure-openai-key` | Azure OpenAI API key | Azure Portal: Cognitive Services, Keys |
| `themoviedb-api-key` | TheMovieDB API key | <https://www.themoviedb.org/settings/api> |
| `omdb-api-key` | OMDb API key | <https://www.omdbapi.com/apikey.aspx> |
| `github-copilot-token` | GitHub fine-grained Copilot token for the critic agent | <https://github.com/settings/tokens>, fine-grained token with the Copilot Requests permission |

Set them:

```bash
az keyvault secret set --vault-name movie-tracker-kv --name azure-openai-key --value "<your-azure-openai-key>"
az keyvault secret set --vault-name movie-tracker-kv --name themoviedb-api-key --value "<your-themoviedb-key>"
az keyvault secret set --vault-name movie-tracker-kv --name omdb-api-key --value "<your-omdb-key>"
az keyvault secret set --vault-name movie-tracker-kv --name github-copilot-token --value "<your-github-copilot-token>"
```

Verify:

```bash
az keyvault secret list --vault-name movie-tracker-kv --query "[].name" -o tsv
```

Expected output:

```text
azure-openai-key
themoviedb-api-key
omdb-api-key
github-copilot-token
```

The `github-copilot-token` is a soft dependency: if it is missing or invalid, the critic step is skipped and the turn still succeeds.

### 2. Azure resources

| Resource | Name |
|---|---|
| Resource Group | `RG-MovieTracker-Demo` |
| Container Registry | `movietracker.azurecr.io` |
| Container Apps Environment | `movie-tracker-env` |
| Container App | `movie-tracker-api` |
| User-assigned Managed Identity | `movie-tracker-api-identity` |
| Key Vault | `movie-tracker-kv` |
| Cosmos DB account | `movie-tracker-cosmos` (database `database`, container `chat-sessions`) |
| Log Analytics | `movie-tracker-law` |
| App Insights | `movie-tracker-ai` |
| Budget | `movie-tracker-budget` |

## First-time deployment

**Two passes on a clean resource group.** On a brand-new resource group the Key Vault does not exist yet, so the secret setup commands cannot run until the vault is created. Run the infra deploy twice: once to create the vault (container app secret references then fail to resolve, which is expected), then set the four secrets, then re-run the infra deploy.

Before the first deploy, update `demo.parameters.json` for your own tenant:

- `userPrincipalId`: your Microsoft Entra object id (`az ad signed-in-user show --query id -o tsv`); the baked-in value belongs to another user and your run will not get Key Vault Administrator otherwise.
- `githubOidcPrincipalId`: the object id of the GitHub OIDC service principal for *your* fork; the baked-in value authorises the original repository's workflows, not yours.

1. **Create the resource group and Key Vault** (first partial deploy; container app resource may fail):

   ```bash
   az group create --name RG-MovieTracker-Demo --location westus3
   az deployment group create \
     --resource-group RG-MovieTracker-Demo \
     --template-file infrastructure/main.bicep \
     --parameters infrastructure/demo.parameters.json
   ```

2. **Add every Key Vault secret** (see Prerequisites).

3. **Re-run the infra deploy** so the Container App resource picks up the now-resolvable secret references:

   ```bash
   az deployment group create \
     --resource-group RG-MovieTracker-Demo \
     --template-file infrastructure/main.bicep \
     --parameters infrastructure/demo.parameters.json
   ```

4. **Build and push the first container image** (from the repository root):

   ```bash
   az acr build --registry movietracker --image movie-tracker-api:latest -f MovieTracker.Api/Dockerfile MovieTracker.Api/
   ```

   On a clean resource group the infra deploy brings the Container App up on `mcr.microsoft.com/k8se/quickstart:latest` because the `containerImage` parameter has that default. After the first `az acr build`, update the Container App:

   ```bash
   az containerapp update -n movie-tracker-api -g RG-MovieTracker-Demo \
     --image movietracker.azurecr.io/movie-tracker-api:latest
   ```

In the GitHub Actions workflow, subsequent infra deploys read the live image via `az containerapp show` and pass it back through the `containerImage` parameter, so the deploy does not downgrade the running image. For manual `az deployment group create` runs, pass `--parameters containerImage=<current-tag>` yourself to get the same behavior. The `acr-build-push` and `infra-deploy` workflows share a GitHub Actions `concurrency: movie-tracker-aca-deploy` group so they never race on the Container App's image field.

## Parameters (`main.bicep`)

**Required parameters** are `cosmosAccountName`, `githubOidcPrincipalId` and `budgetAmount`; every other parameter defaults to the demo value.

| Parameter | Description | Default / demo value |
|---|---|---|
| `location` | Azure region | `resourceGroup().location` (`westus3` in demo) |
| `containerAppName` | Container App name | `movie-tracker-api` |
| `environmentName` | Container Apps Environment name | `movie-tracker-env` |
| `logAnalyticsName` | Log Analytics workspace name | `movie-tracker-law` |
| `appInsightsName` | Application Insights name | `movie-tracker-ai` |
| `keyVaultName` | Key Vault name | `movie-tracker-kv` |
| `userPrincipalId` | Optional user principal id to grant Key Vault Administrator | empty |
| `environmentType` | `demo`, `dev`, `staging`, `prod` | `demo` |
| `acrName` | ACR name | `movietracker` |
| `containerImage` | Container image | `mcr.microsoft.com/k8se/quickstart:latest` |
| `containerCpu` | CPU cores | `0.5` (demo: `0.25`) |
| `containerMemory` | Memory | `1Gi` (demo: `0.5Gi`) |
| `targetPort` | Container target port | `8080` |
| `externalIngress` | External ingress on or off | `true` |
| `minReplicas` | Minimum replicas (0 = scale to zero) | `0` |
| `maxReplicas` | Maximum replicas | `5` (demo: `3`) |
| `cosmosAccountName` | Cosmos DB account name (required) | `movie-tracker-cosmos` |
| `githubOidcPrincipalId` | Object id of the GitHub OIDC service principal; grants Key Vault Secrets User and Cosmos data role (required) | demo value in parameters file |
| `budgetAmount` | Monthly cost budget in subscription currency | `50` in demo |

## Outputs (`main.bicep`)

**The deployment prints every id a caller needs** to drive the Container App, ACR, Key Vault, managed identity and Cosmos account.

| Output | Description |
|---|---|
| `containerAppFqdn` | Container App fully qualified domain name |
| `containerAppUrl` | Full HTTPS URL |
| `environmentId` | Container Apps Environment resource id |
| `logAnalyticsWorkspaceId` | Log Analytics workspace id |
| `appInsightsConnectionString` | App Insights connection string |
| `appInsightsInstrumentationKey` | App Insights instrumentation key |
| `containerAppId` | Container App resource id |
| `containerAppName` | Container App name |
| `acrLoginServer` | ACR login server |
| `acrRegistryId` | ACR resource id |
| `keyVaultUri` | Key Vault URI |
| `keyVaultName` | Key Vault name |
| `keyVaultId` | Key Vault resource id |
| `managedIdentityId` | User-assigned managed identity resource id |
| `managedIdentityPrincipalId` | User-assigned managed identity principal id |
| `cosmosAccountName` | Cosmos DB account name |
| `cosmosEndpoint` | Cosmos DB endpoint |
| `cosmosDatabaseName` | Cosmos DB database name |

## Security and managed identity

**One user-assigned MI for the app, one OIDC principal for workflows.**

- **User-assigned managed identity** (`movie-tracker-api-identity`) with three role edges:
  - **Key Vault Secrets User** on `movie-tracker-kv`.
  - **AcrPull** on `movietracker`.
  - **Cosmos DB Built-in Data Contributor** on `movie-tracker-cosmos` (assigned in `cosmos.bicep`).
- **GitHub OIDC service principal** also gets Key Vault Secrets User and the Cosmos data-plane role, so both the API-build workflow and the eval harness workflow can reach Key Vault and Cosmos without stored secrets.
- **Key Vault**: RBAC-enabled, soft-delete on, SKU is `premium` for `prod` and `standard` otherwise.
- **Optional user grant**: setting `userPrincipalId` grants that principal Key Vault Administrator via `rbac.bicep`.

## Cost budget

**Alert-only, two thresholds, email to the Owner role.** `movie-tracker-budget` is a `Microsoft.Consumption/budgets` resource at the resource-group scope; it sends email notifications to anyone in the `Owner` role on `RG-MovieTracker-Demo` and stops or scales nothing.

| Notification | Threshold | Metric |
|---|---|---|
| 1 | 80% | Actual cost |
| 2 | 100% | Forecasted cost |

## Secret rotation

**Set the new value in Key Vault, then update or restart the Container App** so it pulls the rotated secret.

```bash
az keyvault secret set --vault-name movie-tracker-kv --name azure-openai-key --value "<new-key>"
```

```bash
az containerapp revision restart -n movie-tracker-api -g RG-MovieTracker-Demo --revision <revision-name>
# or:
az containerapp update -n movie-tracker-api -g RG-MovieTracker-Demo
```

## Cosmos DB local development

**Same account as production, over the public endpoint.** The API talks to the deployed Cosmos account from your laptop, authenticating as *you* via `az login`; no connection string is used.

### Deployed account

- Account: `movie-tracker-cosmos`
- Resource group: `RG-MovieTracker-Demo`
- Region: `westus3`
- Database: `database`
- Container: `chat-sessions`

### Configuration keys

The API reads three non-secret Cosmos keys plus one Key Vault-backed Copilot secret:

| Key | Local value | Where it comes from in Azure |
|-----|-------------|------------------------------|
| `Cosmos:Endpoint` | `https://movie-tracker-cosmos.documents.azure.com:443/` | `Cosmos__Endpoint` env var on the Container App |
| `Cosmos:Database` | `database` | `appsettings.json` (also `Cosmos__Database` on the Container App) |
| `Cosmos:Container` | `chat-sessions` | `appsettings.json` (also `Cosmos__Container` on the Container App) |
| `GitHubCopilot:Token` | Pulled from Key Vault secret `github-copilot-token` via `MovieTrackerKeyVaultSecretManager` | `GitHubCopilot__Token` env var on the Container App (Key Vault-referenced secret) |

Only `Cosmos:Endpoint` needs to be supplied locally; create the gitignored `MovieTracker.Api/appsettings.Development.json` from the template in Local Development below with your `Azure:TenantId`, `KeyVault:Uri` and `Cosmos:Endpoint`.

Startup fails fast if any of the three Cosmos keys is missing.

### Local Development

The local flow is `az login` plus `dotnet run` under the Development ASP.NET Core environment. No `set` commands for secrets, no .NET user-secrets, no secret material on disk.

The eval harness (`MovieTracker.Evals`) always runs in Development (its `HarnessHost` selects it). For the API, Development must be active so `appsettings.Development.json` is loaded; set it through a `MovieTracker.Api/Properties/launchSettings.json` with `ASPNETCORE_ENVIRONMENT=Development` (gitignored, per developer), or export `$env:ASPNETCORE_ENVIRONMENT = "Development"` in the shell before `dotnet run --project MovieTracker.Api`.

The API and the eval harness both pick up:

- Secrets (`AzureOpenAI:ApiKey`, `TheMovieDb:Api-Key`, `OpenMovieDb:Api-Key`) from `movie-tracker-kv` via the Azure Key Vault configuration provider, authenticated as you through `AzureCliCredential`.
- Non-secret endpoint values (`Azure:TenantId`, `KeyVault:Uri`, `Cosmos:Endpoint`) from a local, gitignored `MovieTracker.Api/appsettings.Development.json`:

  ```json
  {
    "Azure":    { "TenantId": "<your-tenant-guid>" },
    "KeyVault": { "Uri":      "https://movie-tracker-kv.vault.azure.net/" },
    "Cosmos":   { "Endpoint": "https://movie-tracker-cosmos.documents.azure.com:443/" }
  }
  ```

The "am I in Azure?" switch is the `CONTAINER_APP_NAME` environment variable (the Container Apps platform sets it). Locally that variable is unset, so `AZURE_CLIENT_ID` and `AZURE_TOKEN_CREDENTIALS` are irrelevant; stale values from earlier experiments do not affect the local credential chain.

### `AZURE_CLIENT_ID` and `AZURE_TOKEN_CREDENTIALS` locally

These variables are only meaningful inside the Container App. Locally the app checks `CONTAINER_APP_NAME`, which is unset, so neither affects the credential chain; the API uses `AzureCliCredential` with the configured `Azure:TenantId`. You do not need to clear them.

### One-time data-plane role grant (per developer)

The account has `disableLocalAuth: true`, so you need the built-in **Cosmos DB Built-in Data Contributor** role (`00000000-0000-0000-0000-000000000002`) on your own user principal before the probe will succeed. Run once:

```powershell
az cosmosdb sql role assignment create --account-name movie-tracker-cosmos --resource-group RG-MovieTracker-Demo --scope "/" --principal-id (az ad signed-in-user show --query id -o tsv) --role-definition-id 00000000-0000-0000-0000-000000000002
```

### Verify

```powershell
az login
dotnet run --project MovieTracker.Api/MovieTracker.Api.csproj
# then, from a second terminal, against the port shown in the console (e.g. 5000):
curl http://localhost:5000/health/cosmos
```

Expected body:

```json
{"status":"ok","account":"movie-tracker-cosmos.documents.azure.com","database":"database","container":"chat-sessions"}
```

A 503 with `reason: "authorization"` immediately after granting the role is expected; Cosmos data-plane role propagation can take up to a minute. Retry.

## CI/CD (Continuous Integration / Continuous Delivery) with GitHub Actions

**Three workflows, OIDC auth.** All live under `.github/workflows/`. The `acr-build-push` and `infra-deploy` workflows share the `movie-tracker-aca-deploy` concurrency group; `eval` does not.

- `acr-build-push.yml` triggers on push to `main` under `MovieTracker.Api/**` or `.github/workflows/acr-build-push.yml`, plus `workflow_dispatch`. It computes `IMAGE_TAG=${run_number}-${short_sha}`, runs `az acr build`, updates the Container App to the new tag, then purges old ACR image tags while keeping the last two.
- `infra-deploy.yml` triggers on push to `main`, PR targeting `main` (both under `infrastructure/**` or `.github/workflows/infra-deploy.yml`), plus `workflow_dispatch` on any branch. Validate runs on every trigger, What-If on PR, Deploy on `main` push or on a `workflow_dispatch` run against `main` (a dispatch from another branch validates but does not deploy).
- The What-If and Deploy jobs each read the live Container App image via `az containerapp show` and pass it back through the `containerImage` parameter so infra deploys never downgrade the running image.
- `eval.yml` is `workflow_dispatch` only; it runs `dotnet run --project MovieTracker.Evals`, writes a job summary and uploads `MovieTracker.Evals/results/last-run.json` as an artifact.

All three use the shared GitHub Actions secrets `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` on the federated OIDC principal.

## Troubleshooting

**Three `az containerapp` one-liners.**

Logs:

```bash
az containerapp logs show --name movie-tracker-api --resource-group RG-MovieTracker-Demo --follow
```

Current revision:

```bash
az containerapp show --name movie-tracker-api --resource-group RG-MovieTracker-Demo --query "properties.latestRevisionFqdn" -o tsv
```

Restart the latest revision:

```bash
az containerapp revision restart --name movie-tracker-api --resource-group RG-MovieTracker-Demo \
  --revision $(az containerapp revision list --name movie-tracker-api --resource-group RG-MovieTracker-Demo --query "[0].name" -o tsv)
```
