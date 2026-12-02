# Dependency-inventarisatie – NFR-6.1

## 1. Doel

Deze inventarisatie brengt de gebruikte externe dependencies en versies binnen het CargoHub-project in kaart. Dit vormt de basis voor het controleren van kwetsbaarheden, het configureren van Dependabot en het beheren van updates.

## 2. Gebruikte technologieën en package managers

Het project gebruikt de volgende technologieën:

- **Backend:** C# / .NET 10
- **Database:** PostgreSQL
- **Dashboard:** Python en JavaScript
- **Testframework:** xUnit
- **CI/CD:** GitHub Actions
- **Containerisatie:** Docker en Docker Compose

## 3. NuGet-dependencies

De volgende directe NuGet-dependencies zijn aangetroffen in de `.csproj`-bestanden.

### 3.1 API – `api-csharp/CargoHub.Api.csproj`

| Package | Versie |
|---|---:|
| Microsoft.EntityFrameworkCore.Design | 10.0.13 |
| Microsoft.EntityFrameworkCore.Relational | 10.0.13 |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.3 |
| Swashbuckle.AspNetCore | 10.2.3 |

### 3.2 Unit tests – `tests/CargoHub.Api.Tests/CargoHub.Api.Tests.csproj`

| Package | Versie |
|---|---:|
| coverlet.collector | 6.0.4 |
| Microsoft.EntityFrameworkCore.InMemory | 10.0.0 |
| Microsoft.NET.Test.Sdk | 17.14.1 |
| xunit | 2.9.3 |
| xunit.runner.visualstudio | 3.1.4 |

### 3.3 Integration tests – `api-csharp/Tests/CargoHub.Api.IntegrationTests.csproj`

| Package | Versie |
|---|---:|
| coverlet.collector | 6.0.4 |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.13 |
| Microsoft.NET.Test.Sdk | 17.14.1 |
| xunit | 2.9.3 |
| xunit.runner.visualstudio | 3.1.4 |

### 3.4 Overige testprojecten

De volgende projecten bevatten geen expliciete `PackageReference`-vermeldingen:

- `tests/CargoHub.ClassificationChecks/CargoHub.ClassificationChecks.csproj`
- `tests/CargoHub.SchemaChecks/CargoHub.SchemaChecks.csproj`
- `tests/CargoHub.ShipmentChecks/CargoHub.ShipmentChecks.csproj`
- `tests/CargoHub.TransferChecks/CargoHub.TransferChecks.csproj`

Deze projecten gebruiken wel projectreferenties en/of frameworkreferenties.

## 4. .NET tool

In `.config/dotnet-tools.json` is de volgende lokale tool vastgelegd:

| Tool | Versie |
|---|---:|
| dotnet-ef | 10.0.13 |

## 5. Docker-images

De volgende basisimages en service-images zijn aangetroffen:

| Image | Gebruikte versie/tag | Locatie |
|---|---|---|
| mcr.microsoft.com/dotnet/aspnet | 10.0 | `deployment/csharp/Dockerfile` |
| postgres | 16-alpine | `deployment/csharp/compose.yml` |
| nginx | 1.28-alpine | `deployment/csharp/compose.yml` |
| nginx | 1.28-alpine | `deployment/dashboard/https-compose.yml` |
| postgres | 16 | `api-csharp/Tests/compose.yml` |
| postgres | 17 | `compose.schema-tests.yml` |
| postgres | 16 | `.github/workflows/csharp-tests.yml` |

## 6. GitHub Actions

De volgende Actions worden gebruikt in de CI-workflows:

| Action | Versie | Workflow |
|---|---|---|
| actions/checkout | v4 | csharp-tests.yml en dashboard-tests.yml |
| actions/setup-dotnet | v4 | csharp-tests.yml |
| actions/upload-artifact | v4 | csharp-tests.yml |
| actions/setup-python | v5 | dashboard-tests.yml |

De C#-workflow gebruikt .NET 10 en PostgreSQL 16. De dashboard-workflow voert Python-tests, Node.js-controles en shell-syntaxcontroles uit.

## 7. Ontbrekende of niet aangetroffen dependencybestanden

In de repository zijn tijdens deze inventarisatie geen gebruikelijke dependency-manifesten of lockbestanden aangetroffen voor Python en JavaScript, zoals:

- `requirements.txt`
- `pyproject.toml`
- `Pipfile`
- `package.json`
- `package-lock.json`
- `yarn.lock`
- `pnpm-lock.yaml`

Ook is geen `Directory.Packages.props` aangetroffen.

Dit betekent dat op basis van de huidige inventarisatie geen volledig overzicht van eventuele Python- en JavaScript-dependencies en hun vastgezette versies kan worden opgesteld.

## 8. Conclusie

De belangrijkste expliciet vastgelegde dependencies bevinden zich in de drie C#-projecten met NuGet-packageverwijzingen. Daarnaast gebruikt het project Docker-images, een lokale .NET-tool en GitHub Actions.

Er zijn in totaal zeven `.csproj`-bestanden aangetroffen. Drie daarvan bevatten directe NuGet-packageverwijzingen; de overige vier bevatten geen expliciete `PackageReference`-vermeldingen.

Deze inventarisatie bevat de rechtstreeks gedeclareerde dependencies. Transitive dependencies zijn hierin nog niet opgenomen. Daarvoor is een aanvullende controle van de opgeloste dependencyboom nodig.

## 9. Vervolgstappen

Op basis van deze inventarisatie worden de volgende werkzaamheden uitgevoerd:

1. Bestaande kwetsbaarheden in dependencies controleren (NFR-6.2).
2. Dependabot configureren voor de relevante ecosystemen (NFR-6.3).
3. Update-pull requests beoordelen en verwerken (NFR-6.4).
4. CI-controles na dependency-updates uitvoeren (NFR-6.5).

## 10. Kwetsbaarhedencontrole (NFR-6.2)

**Controledatum:** 2 december 2026  
**Gebruikte tool:** GitHub Dependabot alerts

### Resultaat
Dependabot alerts is ingeschakeld voor de repository. Tijdens de controle zijn er geen openstaande kwetsbaarheidsmeldingen gevonden.

### Beoordeling
- **Critical:** Geen meldingen.
- **High:** Geen meldingen.
- **Moderate:** Geen meldingen.
- **Low:** Geen meldingen.

### Conclusie
Op basis van de beschikbare Dependabot-meldingen zijn er momenteel geen bekende kwetsbare dependencies die actie vereisen.

De controle wordt periodiek herhaald om nieuwe kwetsbaarheden tijdig te signaleren.

## 11. CI-controles na dependency-updates (NFR-6.5)

**Controledatum:** 2 december 2026

### Automatische controles
Dependency-update pull requests worden automatisch gecontroleerd via GitHub Actions.

- **C# API:** de workflow `CargoHub CI and SSH deployment` voert `dotnet restore`, `dotnet build` en `dotnet test` uit tegen PostgreSQL.
- **Dashboard:** de workflow `Administration dashboard checks` voert Python-unittests en JavaScript- en shell-syntaxcontroles uit wanneer relevante dashboardbestanden wijzigen.
- Release- en VPS-deployjobs worden niet uitgevoerd voor pull requests. Deze worden pas uitgevoerd bij wijzigingen op `main`.

### Resultaat
Tijdens de beoordeling van Dependabot-updates zijn zowel succesvolle als mislukte CI-controles waargenomen. Zo slaagden de controles voor onder andere PR #117 en #118. PR #126 (Swashbuckle.AspNetCore 11) faalde door breaking changes in de code.

### Conclusie
De automatische build- en testcontroles maken zichtbaar wanneer een dependency-update problemen veroorzaakt. Een mislukte controle kan zo vóór integratie worden onderzocht en opgelost.

Om te garanderen dat updates met mislukte controles niet kunnen worden gemerged, moeten de relevante statuschecks als verplichte controles zijn ingesteld in de branch protection of ruleset.
