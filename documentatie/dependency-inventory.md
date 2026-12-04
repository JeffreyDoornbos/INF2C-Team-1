# Dependency-inventarisatie – NFR-6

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
- **Package manager backend:** NuGet

## 3. NuGet-dependencies

De volgende directe NuGet-dependencies zijn aangetroffen in de `.csproj`-bestanden. De versies zijn bijgewerkt op basis van de gemergede Dependabot-pull requests.

### 3.1 API – `api-csharp/CargoHub.Api.csproj`

| Package | Versie |
|---|---:|
| Microsoft.EntityFrameworkCore.Design | 10.0.13 |
| Microsoft.EntityFrameworkCore.Relational | 10.0.15 |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4 |
| Swashbuckle.AspNetCore | 10.2.3 |

### 3.2 Unit tests – `tests/CargoHub.Api.Tests/CargoHub.Api.Tests.csproj`

| Package | Versie |
|---|---:|
| coverlet.collector | 10.1.1 |
| Microsoft.EntityFrameworkCore.InMemory | 10.0.15 |
| Microsoft.NET.Test.Sdk | 18.12.0 |
| xunit | 2.9.3 |
| xunit.runner.visualstudio | 4.0.1 |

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
|---|---:|---|
| actions/checkout | v4 | `csharp-tests.yml` en `dashboard-tests.yml` |
| actions/setup-dotnet | v6 | `csharp-tests.yml` |
| actions/upload-artifact | v7 | `csharp-tests.yml` |
| actions/download-artifact | v4 | `csharp-tests.yml` |
| actions/setup-python | v7 | `dashboard-tests.yml` |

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

## 8. Conclusie inventarisatie

De belangrijkste expliciet vastgelegde dependencies bevinden zich in de C#-projecten met NuGet-packageverwijzingen. Daarnaast gebruikt het project Docker-images, een lokale .NET-tool en GitHub Actions.

Er zijn zeven `.csproj`-bestanden aangetroffen. Drie daarvan bevatten directe NuGet-packageverwijzingen; de overige vier bevatten geen expliciete `PackageReference`-vermeldingen.

Deze inventarisatie bevat de rechtstreeks gedeclareerde dependencies. Transitive dependencies zijn hierin nog niet opgenomen. Daarvoor is een aanvullende controle van de opgeloste dependencyboom nodig.

## 9. Vervolgstappen

Op basis van deze inventarisatie zijn de volgende werkzaamheden uitgevoerd:

1. Bestaande kwetsbaarheden in dependencies controleren (NFR-6.2).
2. Dependabot configureren voor de relevante ecosystemen (NFR-6.3).
3. Update-pull requests beoordelen en verwerken (NFR-6.4).
4. CI-controles na dependency-updates controleren (NFR-6.5).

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

Op basis van de beschikbare Dependabot-meldingen zijn er op het moment van controle geen bekende kwetsbaarheidsmeldingen die actie vereisen.

De controle wordt periodiek herhaald om nieuwe kwetsbaarheden tijdig te signaleren.

## 11. CI-controles na dependency-updates (NFR-6.5)

**Controledatum:** 2 december 2026

### Automatische controles

Dependency-update pull requests worden automatisch gecontroleerd via GitHub Actions.

- **C# API:** de workflow `CargoHub CI and SSH deployment` voert `dotnet restore`, `dotnet build` en `dotnet test` uit tegen PostgreSQL.
- **Dashboard:** de workflow `Administration dashboard checks` voert Python-unittests en JavaScript- en shell-syntaxcontroles uit wanneer relevante dashboardbestanden wijzigen.
- Release- en VPS-deployjobs worden niet uitgevoerd voor pull requests. Deze worden pas uitgevoerd bij wijzigingen op `main`.

### Resultaat

Tijdens de beoordeling van Dependabot-updates zijn zowel succesvolle als mislukte CI-controles waargenomen.

- De controles voor onder andere PR #117 en PR #118 zijn succesvol afgerond.
- PR #126 (Swashbuckle.AspNetCore 11) faalde door breaking changes in de code.

### Conclusie

De automatische build- en testcontroles maken zichtbaar wanneer een dependency-update problemen veroorzaakt. Een mislukte controle kan zo vóór integratie worden onderzocht en opgelost.

Om te garanderen dat updates met mislukte controles niet kunnen worden gemerged, moeten de relevante statuschecks als verplichte controles zijn ingesteld in de branch protection of ruleset.

## 12. Beoordeling van openstaande Dependabot-updates (NFR-6.4)

Tijdens de beoordeling zijn meerdere Dependabot-pull requests onderzocht.

### Verwerkte updates

De volgende updates zijn succesvol gemerged:

- PR #114 – `actions/upload-artifact` bijgewerkt naar v7.
- PR #117 – `actions/setup-python` bijgewerkt naar v7.
- PR #118 – `actions/setup-dotnet` bijgewerkt naar v6.
- PR #120 – `coverlet.collector` bijgewerkt naar 10.1.1.
- PR #123 – `Microsoft.EntityFrameworkCore.InMemory` bijgewerkt naar 10.0.15.
- PR #124 – `Microsoft.EntityFrameworkCore.Relational` bijgewerkt naar 10.0.15 en `Npgsql.EntityFrameworkCore.PostgreSQL` naar 10.0.4.
- PR #125 – `Microsoft.NET.Test.Sdk` bijgewerkt naar 18.12.0.
- PR #127 – `xunit.runner.visualstudio` bijgewerkt naar 4.0.1.

### Uitgestelde updates

De volgende updates zijn niet gemerged omdat eerst aanvullende compatibiliteitscontroles of codeaanpassingen nodig zijn:

- PR #113 – .NET ASP.NET-runtime 10 naar 11. Het project gebruikt momenteel .NET 10.
- PR #115 – `actions/download-artifact` v4 naar v8. De compatibiliteit met de VPS-runner moet nog worden gecontroleerd.
- PR #116 – `actions/checkout` v4 naar v7. De runnercompatibiliteit moet worden gecontroleerd en mergeconflicten moeten worden opgelost.
- PR #119 – `dotnet-ef` 10 naar 11. Dit sluit nog niet aan op de huidige .NET 10- en EF Core 10-versies.
- PR #126 – `Swashbuckle.AspNetCore` 10 naar 11. De build faalt door breaking changes in Swashbuckle en OpenAPI.NET.

PR #121 is door Dependabot gesloten omdat de update niet langer nodig was na andere dependencywijzigingen.

### Conclusie

De Dependabot-updates zijn beoordeeld op versiecompatibiliteit, CI-resultaten en mogelijke breaking changes. Geschikte updates zijn gemerged. Updates met risico's of aanvullende vereisten zijn bewust uitgesteld en toegelicht in de betreffende pull requests.

Zo worden dependency-updates gecontroleerd verwerkt in plaats van automatisch zonder beoordeling geïntegreerd.


## 13. Eindcontrole en activering op main

**Controledatum:** 4 december 2026

- De configuratie wordt actief zodra `.github/dependabot.yml` in de standaardbranch `main` staat.
- NuGet controleert de API, unit- en integratietests en de lokale `dotnet-ef`-tool. Het pad naar de integratietests is `/api-csharp/Tests`.
- `docker` controleert het runtime-Dockerfile in `/deployment/csharp`. Service-images in de Compose-bestanden worden afzonderlijk gecontroleerd met `docker-compose`, ook in de test- en dashboardmappen.
- Alle ecosystemen worden wekelijks op maandag om 09:00 uur (`Europe/Amsterdam`) gecontroleerd, met maximaal vijf open versie-update-PR's per ecosysteem.
- `main` vereist een pull request en een geslaagde `Build and test with PostgreSQL`-check van GitHub Actions. Dit geldt ook voor beheerders; force-pushes en verwijderen van main zijn geblokkeerd. Een afzonderlijke reviewgoedkeuring is niet verplicht ingesteld.
- De Dependabot-alerts zijn opnieuw opgevraagd: er zijn op deze controledatum geen openstaande meldingen. Dit is geen garantie dat alle dependencies kwetsbaarheidsvrij zijn.
- De redenen voor het uitstellen van PR's #113, #115, #116, #119 en #126 zijn in de documentatie én in Arturs PR-opmerkingen gecontroleerd. Deze updates worden in deze afronding niet gemerged of gesloten.
- De configuratie bevat geen automatische merge-instelling. Toekomstige updates doorlopen dezelfde PR- en CI-controles; de uitgestelde compatibiliteitsvragen blijven apart beoordeeld worden.

Referenties: [Dependabot-configuratie](https://docs.github.com/en/code-security/concepts/supply-chain-security/about-the-dependabot-yml-file) en [ondersteunde ecosystemen, inclusief Docker Compose](https://docs.github.com/en/code-security/reference/supply-chain-security/supported-ecosystems-and-repositories).
