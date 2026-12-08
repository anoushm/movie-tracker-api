# Movie Tracker API

A .NET 10 movie-assistant API using Azure OpenAI and TheMovieDB. Deployed to Azure Container Apps via Bicep.

## Prerequisites

### 1. Key Vault Secrets (Required Before Deployment)

The Azure Container App pulls secrets from Key Vault at deployment time. **These secrets must exist in Key Vault BEFORE deploying the infrastructure**, otherwise the Container App deployment will fail.

| Secret Name | Description | How to Obtain |
|-------------|-------------|---------------|
| `azure-openai-key` | Azure OpenAI API key | Azure Portal → Cognitive Services → Keys |
| `themoviedb-api-key` | TheMovieDB API key | https://www.themoviedb.org/settings/api |
| `omdb-api-key` | OMDb API key | https://www.omdbapi.com/apikey.aspx |
| `github-copilot-token` | GitHub fine-grained Copilot token for the critic agent | https://github.com/settings/tokens — fine-grained token with the Copilot Requests permission |

#### Setup Commands

```bash
# Set Azure OpenAI key
az keyvault secret set --vault-name movie-tracker-kv --name azure-openai-key --value "<your-azure-openai-key>"

# Set TheMovieDB key
az keyvault secret set --vault-name movie-tracker-kv --name themoviedb-api-key --value "<your-themoviedb-key>"

# Set OMDb key
az keyvault secret set --vault-name movie-tracker-kv --name omdb-api-key --value "<your-omdb-key>"

# Set GitHub Copilot token
az keyvault secret set --vault-name movie-tracker-kv --name github-copilot-token --value "<your-github-copilot-token>"
```

#### Verify Secrets Exist

```bash
az keyvault secret list --vault-name movie-tracker-kv --query "[].name" -o tsv
```

Expected output:
```
azure-openai-key
themoviedb-api-key
omdb-api-key
github-copilot-token
```

> ⚠️ **Important**: If you deploy the Container App before these secrets exist, the deployment will fail with a Key Vault reference error. Always run the setup commands above first.

### 2. Azure Resources

The following resources are provisioned by the Bicep templates:

- Resource Group: `RG-MovieTracker-Demo`
- Container Registry: `movietracker.azurecr.io`
- Container Apps Environment: `movie-tracker-env`
- Container App: `movie-tracker-api`
- Key Vault: `movie-tracker-kv`
- Azure OpenAI: `movie-tracker-openai` (in `Rg-Movie-Tracker`)

## Deployment

### First-Time Setup

1. **Add secrets to Key Vault** (see Prerequisites above)

2. **Deploy infrastructure:**
   ```bash
   cd infrastructure
   az deployment group create \
     --resource-group RG-MovieTracker-Demo \
     --template-file main.bicep \
     --parameters demo.parameters.json
   ```

3. **Build and push container image:**
   ```bash
   az acr build --registry movietracker --image movie-tracker-api:latest .
   ```

### Subsequent Deployments

CI/CD via GitHub Actions handles deployments automatically on push to `main`.

## Secret Rotation

To rotate secrets:

1. Update the secret in Key Vault:
   ```bash
   az keyvault secret set --vault-name movie-tracker-kv --name azure-openai-key --value "<new-key>"
   ```

2. Restart the Container App to pull new secret:
   ```bash
   az containerapp revision restart -n movie-tracker-api -g RG-MovieTracker-Demo --revision <revision-name>
   ```

   Or create a new revision:
   ```bash
   az containerapp update -n movie-tracker-api -g RG-MovieTracker-Demo
   ```

## Local Development

The local flow is `az login` plus `dotnet run` under the Development ASP.NET Core environment. No `set` commands for secrets, no .NET user-secrets, no secret material on disk. The eval harness (`MovieTracker.Evals`) always runs in Development (its `HarnessHost` selects it). For the API itself, Development must be active so `appsettings.Development.json` is loaded — either through a `MovieTracker.Api/Properties/launchSettings.json` with `ASPNETCORE_ENVIRONMENT=Development` (gitignored, per developer) or by exporting `$env:ASPNETCORE_ENVIRONMENT = "Development"` in the shell before `dotnet run --project MovieTracker.Api`.

The API and the eval harness both pick up:

- Secrets (`AzureOpenAI:ApiKey`, `TheMovieDb:Api-Key`, `OpenMovieDb:Api-Key`) from `movie-tracker-kv` via the Azure Key Vault configuration provider, authenticated as you through `AzureCliCredential`.
- Non-secret endpoint values (`Azure:TenantId`, `KeyVault:Uri`, `Cosmos:Endpoint`) from a local, gitignored `MovieTracker.Api/appsettings.Development.json`:

  ```json
  {
    "Azure":    { "TenantId": "cf732866-97a2-4a44-8301-be829baafe11" },
    "KeyVault": { "Uri":      "https://movie-tracker-kv.vault.azure.net/" },
    "Cosmos":   { "Endpoint": "https://movie-tracker-cosmos.documents.azure.com:443/" }
  }
  ```

The "am I in Azure?" switch is the `CONTAINER_APP_NAME` environment variable (the Container Apps platform sets it). Locally, that variable is unset, so `AZURE_CLIENT_ID` and `AZURE_TOKEN_CREDENTIALS` are irrelevant — stale values from earlier experiments do not affect the local credential chain.

## Cosmos DB Local Development

The API talks to the deployed Cosmos account from your laptop over the public endpoint, authenticating as *you* via `az login`. No connection string is ever used; local and deployed runs read from the same account.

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

Only `Cosmos:Endpoint` needs to be supplied locally, and the local, gitignored `appsettings.Development.json` (see Local Development above) already contains it along with `Azure:TenantId` and `KeyVault:Uri`.

Startup fails fast if any of the three Cosmos keys is missing.

### `AZURE_CLIENT_ID` and `AZURE_TOKEN_CREDENTIALS` locally

These variables are only meaningful inside the Container App. Locally the app checks `CONTAINER_APP_NAME`, which is unset, so neither `AZURE_CLIENT_ID` nor `AZURE_TOKEN_CREDENTIALS` affect the credential chain — the API uses `AzureCliCredential` with the configured `Azure:TenantId`. You do not need to clear them.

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

A 503 with `reason: "authorization"` immediately after granting the role is expected — Cosmos data-plane role propagation can take up to a minute. Retry.

## API Endpoints

| Endpoint | Description |
|----------|-------------|
| `GET /api/chat/start` | Create a new chat session; returns `{ chatId }` |
| `POST /api/chat/{chatId}/ask` | Ask the movie assistant a question; returns the full chat history as `ChatMessageResponse` |
| `POST /api/chat/{chatId}/ask/v2` | Ask the movie assistant a question; returns only the new assistant turn as `ChatTurnResponse` |
| `GET /health` | Liveness probe |
| `GET /health/ready` | Readiness probe |
| `GET /health/cosmos` | Cosmos DB connectivity probe (real read round trip via managed identity) |
| `GET /health/tmdb` | TheMovieDB connectivity probe |
| `GET /health/openai` | Azure OpenAI connectivity probe |
| `GET /version` | Build info and environment |

## Architecture

```
┌──────────────────────────────────────────────────────────────┐
│                    Azure Container Apps                       │
│  ┌─────────────────┐    ┌─────────────────┐                  │
│  │ movie-tracker-  │───▶│   Key Vault     │                  │
│  │      api        │    │ (secrets pull)  │                  │
│  └────────┬────────┘    └─────────────────┘                  │
│           │                                                   │
└───────────┼───────────────────────────────────────────────────┘
            │
            ▼
   ┌────────────────┐         ┌─────────────────┐
   │  Azure OpenAI  │         │   TheMovieDB    │
   │ (gpt-5-4-mini) │         │      API        │
   └────────────────┘         └─────────────────┘
```

### Chat turn flow (multi-agent)

```mermaid
flowchart TD
    Q["User question"] --> R["Resolver agent<br/>resolved / ambiguous / none"]
    Q --> F["Funny fact<br/>Wikipedia + LLM, runs in parallel"]
    R -->|ambiguous| C["Clarifying question<br/>funny fact dropped"]
    R -->|resolved or none| M["Main agent"]
    F -.-> M
    M -->|fact + Wikipedia summary| K["Critic: Claude Haiku 5.5<br/>via Copilot SDK"]
    M -->|no fact| A["Answer<br/>/ask and /ask/v2, same shape"]
    K -->|supported: fact kept| A
    K -->|unsupported: fact dropped| A
    K -->|error or timeout: fact kept| A
    C --> A
```
