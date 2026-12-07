# Infrastructure

Every customer has its own installation ([ADR-14](../docs/adr/0014-single-tenant-installations.md)):
an **API** and a **worker** against **one** SQL Server database of its own, with its own file
folder. On our servers that is an IIS site and a Windows service per customer (`iis/`, below); the
container profiles (ADR-11) remain. `Gggs:Platform:DeploymentProfile` picks the adapters at startup.

| | Cloud | OnPremise |
|---|---|---|
| Defined by | `bicep/` | `onprem/` |
| Compute | Container Apps | Docker Compose, or IIS |
| Database | Azure SQL elastic pool | Customer's SQL Server 2019+ |
| Integration events | In-process, delivered by the worker from the outbox | Same |
| External messaging (future integrations only) | Service Bus topic | RabbitMQ topic exchange |
| Documents | Blob, one container per customer | File share, one folder per customer |
| Secrets | Key Vault | Encrypted local file (Data Protection) |
| Telemetry | Azure Monitor (OTLP) | Seq, Grafana or any OTLP collector |

## IIS: one site per customer (our servers)

`iis/` holds the scripts for the hosting decided in ADR-14. Run them in an elevated PowerShell as a
Windows account that is also a sysadmin on the SQL Server. They have been syntax-checked but not
yet run against a real IIS server: try them on a test server first.

```powershell
# On a build machine: API (with the Angular app in wwwroot), worker and migration bundle.
.\infra\iis\Publish-Release.ps1 -Output D:\PeopleOS\releases\2026-12-07

# A new customer: add it in the platform console first, then
.\infra\iis\New-CustomerSite.ps1 -CustomerCode acme -HostName acme.nutsandbolts.example -SqlServer sql01 `
    -AdministratorEmail owner@acme.example -PlatformConnectionString $nab `
    -TlsCertificateThumbprint <tls> -TokenCertificateThumbprint <signing> -Release D:\PeopleOS\releases\2026-12-07

# Every customer, one at a time: backup, offline, migrate, copy, setup, start, health check.
.\infra\iis\Update-CustomerSites.ps1 -Release D:\PeopleOS\releases\2026-12-08 -BackupFolder E:\Backups
```

`New-CustomerSite.ps1` creates the database `peopleos_<code>` and a read/write login, applies the
migrations, creates the IIS app pool and site and the worker service (`PeopleOS-Worker-<code>`,
running as its own virtual account), writes `appsettings.Production.json` for both, and runs
`Gggs.Worker --init <administrator email>`, which gives the installation every module's defaults
and emails the administrator an invitation. It is safe to run again.

Each installation keeps, under `D:\PeopleOS\<code>\`: `files` (documents - they exist nowhere
else), `keys` (the Data Protection key ring the site and the worker share; lose it and every
encrypted field and stored credential becomes unreadable), `secrets` and `customer.json`. Back up
`files`, `keys` and the database.

**Sizing.** Each customer runs two processes. Allow roughly 300-500 MB of memory per customer at
rest (more under load and during payroll runs) on top of SQL Server.

## Cloud

> **Not yet validated.** These templates have not been compiled or deployed — no Azure CLI was
> available on the machine where they were written. Before trusting them, run the lint and
> what-if steps below, and expect to correct API versions and property names.

```bash
az bicep build --file infra/bicep/main.bicep            # compile
az deployment group what-if \
  --resource-group gggs-dev-rg \
  --template-file infra/bicep/main.bicep \
  --parameters infra/bicep/environments/dev.bicepparam  # preview
```

Production differs from the lower environments in ways that cost money, and only those ways: zone
redundancy, Business Critical SQL, Premium Service Bus, geo-redundant storage, and longer
retention. A QA bill should not look like a production one.

Each customer is its own deployment with its own database (ADR-14); the platform console keeps the
register of customers and their licences. These templates still describe the earlier single shared
deployment and need reworking per customer before use.

The Service Bus namespace is still provisioned, but nothing in the application uses it yet: module
events are delivered in-process (ADR-12). It stays for the external integrations planned in M11 and
can be removed from `main.bicep` until then if the cost matters.

### Not in the templates yet

Private endpoints and the virtual network are referenced by `publicNetworkAccess: 'Disabled'` but
not yet defined, so a first deployment will leave services unable to reach SQL, Key Vault and
Storage. Front Door and the WAF are also missing. Both are needed before a real environment.

## On-premise

`onprem/` is the release bundle handed to a customer:

```
compose.onprem.yml   services, volumes and the OnPremise profile
install.ps1          idempotent install and upgrade
images/*.tar         application images, for servers with no registry access
migrations/*.exe     self-contained EF migration bundles - no SDK needed on the server
bundle.json          version manifest
```

```powershell
.\install.ps1 -SqlConnectionString "Server=sql01;Database=gggs;Integrated Security=True;Encrypt=True"
```

The script backs up the database, loads the images, applies migrations **before** starting the new
containers (expand/contract means new schema is readable by old code, not the reverse), then waits
for `/health/ready` before reporting success. Running it again is how an upgrade happens.

### What the customer must back up

- **`gggs.env`** — generated credentials.
- **The `gggs-dataprotection` volume** — the keys protecting the local secret store. Lose these and
  every stored integration credential becomes unreadable, even though the file survives.
- **`gggs-storage`** — employee documents. These exist nowhere else.
- **The SQL databases** — on the customer's own backup schedule.

### Cloud-only capabilities

Multi-region data residency, elastic pools, auto-failover groups and managed malware scanning have
no on-premise equivalent. Document scanning on-premise needs a ClamAV or ICAP adapter, which is not
built yet.
