# FR-2 - Accounts, API-sleutels en rollen

> Sinds FR-3 (7 december 2026) is de beheerscope aangescherpt: root beheert admins, admins beheren users. De onderstaande FR-2-rechtenmatrix beschrijft de oorspronkelijke basis. Gebruik voor actueel accountbeheer [FR-3-Accountbeheer.md](FR-3-Accountbeheer.md).

Jeffrey Doornbos - implementatie van issues #46 tot en met #52.

## Werking

Een request naar een C#-controller moet de header `API_KEY` bevatten. De API zoekt de SHA-256-hash van de sleutel op in PostgreSQL en controleert zowel het account als de sleutel. Daarna moeten **de rol én de sleutelrechten** toegang geven. Accounts en rechten worden bij ieder request opnieuw gelezen; deactiveren of intrekken werkt vanaf het volgende request.

```mermaid
sequenceDiagram
    participant Client as Bruno / Swagger / app
    participant Auth as ASP.NET authenticatie
    participant DB as PostgreSQL
    participant Policy as Centrale autorisatie
    participant API as Controller
    Client->>Auth: Request + API_KEY
    Auth->>DB: Zoek sleutelhash + actief account
    alt Sleutel ontbreekt, ongeldig of inactief
        Auth-->>Client: 401 Unauthorized
    else Geldige sleutel
        Auth->>Policy: Accountrol + endpoint_access
        alt Rol of sleutel staat actie niet toe
            Policy-->>Client: 403 Forbidden
        else Beide staan de actie toe
            Policy->>API: Voer bestaande endpoint uit
            API-->>Client: Bestaande JSON + statuscode
        end
    end
```

De publieke `/api/v2/health`, `/health/ready`, de API-basis-URL en de Swagger-documentatie blijven beschikbaar zonder sleutel. Voor het uitvoeren van controllerrequests via Swagger is wel een sleutel nodig. Lokaal is de standaardroute `/api/v1`; op de VPS is `Api__Version=v2` ingesteld. De oude Python-service blijft ongewijzigd.

## Rollenmatrix

| Actie | root | admin | user |
| --- | --- | --- | --- |
| Bedrijfsgegevens lezen, GET/HEAD | Ja | Ja | Ja |
| Bedrijfsgegevens wijzigen, POST/PUT/PATCH/DELETE | Ja | Ja | Nee |
| Accounts bekijken, maken en wijzigen | Ja | Nee | Nee |
| API-sleutels maken, bekijken en intrekken | Ja | Nee | Nee |

Dit is de gekozen invulling van de rollen uit het board; de issues specificeren geen verdere rechtenmatrix. De centrale lijst staat in `api-csharp/Security/AccessRules.cs`. Onbekende rollen, resources en methodes zijn standaard verboden. Toevoegen van een nieuwe controller verleent niet automatisch rechten: alle controllers vereisen dezelfde policy, en nieuwe resources moeten expliciet aan de matrix worden toegevoegd.

`endpoint_access` gebruikt het legacy-formaat, bijvoorbeeld:

```json
{
  "items": { "GET": true },
  "item_groups": { "GET": true, "POST": false }
}
```

Deze sleutel mag alleen de genoemde resources lezen, ook wanneer het account root is. Voor volledige sleutelrechten bestaat `{"*":{"*":true}}`. Een specifieke resource vervangt de algemene wildcard voor die resource; ontbrekende methodes zijn dan verboden. Een expliciete `false` gaat vóór een methodewildcard. Scope-rechten kunnen een rol nooit uitbreiden: een user met wildcardrechten kan niet schrijven. Onderliggende routes zoals `/items/{id}/inventory` vallen onder de hoofdresource `items`.

## Datamodel en opslag

```mermaid
erDiagram
    ACCOUNT ||--o{ API_KEY : bezit
    ACCOUNT {
        int id PK
        string name
        string email UK
        string role "root, admin, user"
        bool is_active
        timestamptz created_at
    }
    API_KEY {
        int id PK
        int account_id FK
        string key_hash UK
        string app
        jsonb endpoint_access
        bool is_active
        timestamptz created_at
    }
```

De EF-migratie `AddAccountRoleBasedAccess` voegt twee tabellen toe. Verplichte naam, unieke genormaliseerde e-mail, toegestane rol, unieke sleutelhash en de accountrelatie worden in PostgreSQL afgedwongen. De bestaande bedrijfsdata wordt niet herschreven. Verwijderen van een account met sleutels wordt door de foreign key tegengehouden.

Nieuwe sleutels bevatten 32 cryptografisch willekeurige bytes (256 bits). Alleen SHA-256 wordt opgeslagen; de sleutel is geen gebruikerswachtwoord. De originele sleutel verschijnt uitsluitend bij het aanmaken in de response, met `Cache-Control: no-store`. Lijst-endpoints tonen geen sleutel of hash. Gebruik buiten localhost **HTTPS** om de header onderweg te beschermen. Zet sleutels niet in queryparameters, Git, screenshots, issuebeschrijvingen of logs.

`app` en `endpoint_access` zijn behouden. Het oude `data/user.json` wordt niet automatisch geïmporteerd: er is geen betrouwbare accountrol/e-mailkoppeling en die oude sleutels staan leesbaar in de brondata. Maak voor V2 nieuwe accounts en sleutels; V1 blijft zijn eigen sleutelcontrole gebruiken.

## Eerste root-account lokaal initialiseren

Bootstrap is een expliciet CLI-commando, geen publiek endpoint en geen automatische seed bij starten. Vooraf moeten de databaseverbinding en migraties correct zijn ingesteld.

```bash
dotnet ef database update --project api-csharp
```

Open daarna een **Bash**-shell. Genereer een willekeurige sleutel van bijvoorbeeld 64 hextekens met je wachtwoordmanager of `openssl rand -hex 32`, en bewaar die in je wachtwoordmanager. Voer de sleutel hieronder verborgen in; er staat bewust geen standaardwachtwoord in de repository.

```bash
export Bootstrap__Root__Name='Jeffrey Doornbos'
export Bootstrap__Root__Email='jouw-email@example.com'
read -r -s -p 'Root API key: ' Bootstrap__Root__ApiKey
printf '\n'
export Bootstrap__Root__ApiKey

dotnet run --project api-csharp --no-launch-profile -- --bootstrap-root
unset Bootstrap__Root__ApiKey Bootstrap__Root__Name Bootstrap__Root__Email
```

Het commando stopt daarna, zonder webserver te starten. Het maakt alleen bij een lege accounttabel het eerste root-account met een volledige sleutel aan. Een PostgreSQL-transactieslot voorkomt dubbele initialisatie. Herhalen verandert bestaande accounts of sleutels niet, ook niet met andere invoer. Ontbrekende configuratie leidt tot een fout zonder gedeeltelijke accountgegevens. De sleutel wordt niet naar de console geschreven.

Start vervolgens de API normaal, open Swagger, klik **Authorize** en vul alleen de sleutel in. In Bruno: header `API_KEY`, waarde je sleutel, geen Bearer-prefix.

## Account- en sleutelbeheer

Onderstaande paden gebruiken V2. Lokaal met standaardconfiguratie vervang je `v2` door `v1`. Alle zes beheeracties vereisen root én de passende sleutelrechten.

| Methode en endpoint | Actie | Normale uitkomst | Overige uitkomsten |
| --- | --- | --- | --- |
| `GET /api/v2/accounts` | Accounts bekijken | 200 | 401, 403 |
| `POST /api/v2/accounts` | Account aanmaken | 201 + account | 400, 409 dubbele e-mail, 401, 403 |
| `PUT /api/v2/accounts/{id}` | Naam, e-mail, rol en actiefstatus vervangen | 200 + account | 400, 404, 409, 401, 403 |
| `GET /api/v2/api_keys/{accountId}` | Sleutelmetadata van account bekijken | 200 | 404, 401, 403 |
| `POST /api/v2/api_keys/{accountId}` | Sleutel genereren en koppelen | 201 + eenmalige `api_key` | 400 ongeldige scope, 404, 409 inactief account, 401, 403 |
| `DELETE /api/v2/api_keys/{id}` | Sleutel intrekken | 204 | 404, 409 eigen sleutel, 401, 403 |

Voorbeeld `POST /accounts`:

```json
{"name":"Voorbeeld gebruiker","email":"gebruiker@example.com","role":"user"}
```

Gebruik het ontvangen account-ID voor `POST /api_keys/{accountId}`:

```json
{"app":"Handscanner","endpoint_access":{"items":{"GET":true},"warehouses":{"GET":true}}}
```

Een account mag meerdere sleutels hebben. Een account uitschakelen blokkeert al zijn sleutels; opnieuw activeren maakt niet-ingetrokken sleutels weer bruikbaar. Root-accounts kunnen via deze eerste versie niet worden gewijzigd of gedeactiveerd (409), om de beheertoegang te beschermen. Om een root-sleutel te roteren: maak met root eerst een tweede volledige root-sleutel, controleer die, en trek met de nieuwe sleutel de oude in. De sleutel van het huidige request kan niet zichzelf intrekken (409).

Accounts en sleutels staan in Swagger onder **Accounts en API-sleutels - Jeffrey**, met voorbeelden en 401/403-uitleg. Bewaar nieuwe sleutels direct; je kunt ze later niet opnieuw ophalen.

## Uitrollen naar de bestaande VPS

Deze featurebranch wijzigt de live-server niet automatisch. Merge en productie-uitrol zijn afzonderlijke stappen. Tijdens de eerste overgang naar RBAC:

1. Werk `/opt/cargohub-v2/deploy.py` bij met de versie uit deze branch, via beheerders-SSH. De normale ZIP-release vervangt dit serverscript niet. De oude probe verwacht zonder sleutel een magazijnlijst; met RBAC geeft dat 401 en stopt de uitrol vóór omschakelen.
2. Laat de geteste release via de bestaande pipeline uitrollen. De migratie maakt de twee nieuwe tabellen. De bestaande database en Python-service blijven bestaan.
3. Initialiseer het eerste root-account expliciet op de nieuwe actieve container. Gebruik `deployment.json` om te bepalen of dat `api-blue` of `api-green` is.

Voorbeeld in een root-shell op de VPS, met `api-green` als actieve container:

```bash
sudo -i
cd /opt/cargohub-v2
export Bootstrap__Root__Name='Jeffrey Doornbos'
export Bootstrap__Root__Email='jouw-email@example.com'
read -r -s -p 'Root API key: ' Bootstrap__Root__ApiKey
printf '\n'
export Bootstrap__Root__ApiKey

docker compose run --rm --no-deps \
  -e Bootstrap__Root__Name -e Bootstrap__Root__Email -e Bootstrap__Root__ApiKey \
  api-green --bootstrap-root
unset Bootstrap__Root__ApiKey Bootstrap__Root__Name Bootstrap__Root__Email
```

De secrets gaan alleen via de omgeving van het eenmalige proces, niet in de image of de repository. Deel geen root-sleutel met de GitHub-runner of Uptime Kuma. De deployprobe controleert readiness inclusief databaseconnectiviteit, publieke health en Swagger. De pipeline controleert ook dat warehouses zonder sleutel 401 geeft. De CRUD-functionaliteit met echte authenticatie wordt in CI met een eigen PostgreSQL-database getest.

De toepassing vereist sleutels zodra de nieuwe versie actief is. Maak tijdens de overgang de root en benodigde clientaccounts aan voordat je teamgenoten V2 weer laat testen. V1 blijft beschikbaar. Dit is een bewuste toegangswijziging: bestaande anonieme V2-clients krijgen voortaan 401.

## Uitgevoerde verificatie op 2 december 2026

- `dotnet test CargoHub.sln --configuration Release`: 338 unitcases en 74 integratiecases geslaagd (412 totaal).
- Losse classificatieverifier: 71 controles geslaagd met echte HTTP en PostgreSQL.
- Schemaverifier: 72 controles geslaagd, inclusief migraties omlaag en opnieuw toepassen. De oude verzenddatumfixture is daarbij expliciet op UTC-middernacht gezet, zodat de bestaande beveiliging tegen tijdverlies bij rollback behouden blijft.
- Echt API-proces met expliciete CLI-bootstrap: eerste aanmaak en herhaling gecontroleerd; health 200, zonder sleutel 401, met root-sleutel 200; alle 83 Swagger-operaties verwijzen naar API_KEY-authenticatie.

## Tests en aansluiting op teamwerk

De gewone CRUD-tests gebruiken echte authenticatie met een uitsluitend voor tests bedoelde root-account in hun eigen tijdelijke database. Er is geen testschakelaar die autorisatie uitschakelt. De losse classificatieverifier is hierop aangepast.

De tests behandelen:

- Alle combinaties van de drie rollen, bekende resources en ondersteunde HTTP-methodes.
- Ontbrekende, ongeldige, dubbele en ingetrokken sleutels; inactieve accounts; sleutels in queryparameters worden niet geaccepteerd.
- Toegestane lees- en schrijfacties, verboden accountbeheer, een vervalste rolheader en begrensde root-sleutels.
- Accountaanmaak, meerdere sleutels, intrekken, blokkeren, unieke e-mails en geen sleutel/hash in lijstresponses.
- Versie V2, Swagger-securityschema en 401/403-documentatie voor iedere controlleractie.
- Publieke health met ongeldige sleutel en zonder bereikbare database.
- Eerste root-aanmaak, gelijktijdige bootstrap, herhalen, ontbrekende configuratie en echte PostgreSQL-constraints.

Gebruik de bestaande testconfiguratie uit `api-csharp/Tests/README.md` en voer uit:

```bash
dotnet test CargoHub.sln --configuration Release
```

Frameworkreferentie: [ASP.NET Core-authenticatie](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/) en [Npgsql JSON-opslag](https://www.npgsql.org/efcore/mapping/json.html). Verdere auditlogging en PII-versleuteling hebben eigen boardtaken; deze laag levert daarvoor account-ID, rol, sleutel-ID en app als claims, zonder de originele sleutel.
