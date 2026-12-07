# FR-3 - Accountbeheer en soft delete

Jeffrey Doornbos - 7 december 2026. Aansluiting op kaarten #85, #86, #87 en #88.

## Resultaat en rechten

De PO-afspraak uit het board is geïmplementeerd: **root beheert admins, admins beheren users**. De controle gebeurt zowel op het endpoint als op het type van het doelaccount. Een geldige API-sleutel moet daarnaast de betreffende resource en HTTP-methode toestaan.

| Aanvrager | Accounts bekijken, maken, wijzigen en deactiveren |
| --- | --- |
| root | Alleen accounts met rol admin |
| admin | Alleen accounts met rol user |
| user | Geen accountbeheer |

Binnen het toegestane accounttype mag de beheerder alle accounts beheren. Er is in deze kaart geen extra eigenaarschap per admin of bedrijf geïntroduceerd. De lijst is automatisch op dit accounttype gefilterd en bevat ook inactieve accounts voor beheer en historie.

Rollen wijzigen via PUT is verboden. De API laat geen root-accounts aanmaken of aanpassen: het eerste root-account wordt via de bestaande expliciete bootstrap gemaakt. Daardoor kan een admin geen root- of adminrechten toekennen en kan root niet direct gewone users beheren.

## Endpoints

Op de VPS is het ingestelde pad `/api/v2`; zonder versieconfiguratie lokaal `/api/v1`.

| Methode en pad | Gedrag | Statuscodes |
| --- | --- | --- |
| `GET /api/v2/accounts` | Alleen accounts van het toegestane type | 200, 401, 403 |
| `GET /api/v2/accounts/{id}` | Eén toegestaan account, ook na deactiveren | 200, 401, 403, 404 |
| `POST /api/v2/accounts` | Root maakt admin; admin maakt user | 201, 400, 401, 403, 409 |
| `PUT /api/v2/accounts/{id}` | Naam, e-mail en actiefstatus wijzigen; rol behouden | 200, 400, 401, 403, 404, 409 |
| `DELETE /api/v2/accounts/{id}` | Soft delete en alle sleutels intrekken | 204, 401, 403, 404 |

Ontbrekende, ongeldige, ingetrokken of aan een inactief account gekoppelde sleutels geven 401. Verkeerde rollen, doelaccounttypen, rolwissels of onvoldoende sleutelrechten geven 403. Onbekende IDs geven 404. Ongeldige JSON of invoer geeft 400. Een reeds gebruikte e-mail geeft 409 zonder gevoelige details in het foutantwoord.

Naam en e-mail zijn verplicht. Naam heeft maximaal 120 tekens en e-mail maximaal 254. E-mailadressen worden getrimd en naar kleine letters omgezet. De bestaande unieke constraints en de PII-emailhash blijven van toepassing, ook voor gedeactiveerde accounts.

## Soft delete en sleutelintrekking

`DELETE` verwijdert geen account of sleutelrecords uit PostgreSQL. Het account krijgt `is_active=false` en alle bijbehorende sleutels krijgen `is_active=false`. Account-ID, e-mail, aanmaaktijd en sleutelrelaties blijven bestaan. Bestaande auditverwijzingen kunnen daardoor hetzelfde account-ID blijven gebruiken; deze feature voegt zelf geen nieuw auditlogformaat toe.

Herhaald verwijderen door een bevoegde beheerder geeft opnieuw 204. PUT met `is_active=false` trekt ook alle sleutels in. Bij heractiveren via PUT worden oude sleutels **niet** opnieuw geldig: daarvoor moet bewust een nieuwe sleutel worden uitgegeven.

Het wijzigen/deactiveren van een account en het uitgeven van een sleutel gebruiken hetzelfde PostgreSQL-rijslot (`FOR UPDATE`) binnen een transactie. Een gelijktijdige sleuteluitgifte en verwijdering eindigt zo zonder actieve sleutels voor het verwijderde account. De authenticatielaag leest account- en sleutelstatus bij ieder request opnieuw.

## Aansluiting op sleutelbeheer en encryptie

Om de beheerscope niet via `/api_keys` te kunnen omzeilen, volgen sleuteluitgifte, metadata en intrekking dezelfde accounttypegrenzen. Root kan daarnaast eigen root-sleutels roteren. De gebruikte sleutel kan zichzelf niet intrekken; daarvoor blijft de bestaande 409-controle gelden.

Bij de oorspronkelijke FR-3-oplevering bleef FR-4 open. De aansluitende [FR-4-uitbreiding](FR-4-API-sleutelbeheer.md) beperkt users tot één actieve sleutel en voegt atomair vervangen toe. Admins en roots mogen meerdere sleutels behouden. De onderstaande testaantallen beschrijven de FR-3-oplevering.

Er zijn geen nieuwe databasemigraties nodig. De bestaande actieve vlaggen en sleutelrelatie worden gebruikt. De nieuwe accountacties zijn ook met ingeschakelde PII-versleuteling getest: naam en e-mail blijven versleuteld opgeslagen, authenticatie werkt en unieke e-mailcontrole blijft bestaan.

Swagger bevat alle vijf accountacties onder **Accounts en API-sleutels - Jeffrey**, met de actuele beheerscope, statuscodes en voorbeelden. Het standaardvoorbeeld maakt een admin aan voor een root-sessie; als admin kies je `role: "user"`.

## Testdekking

`AccountManagementTests` bevat:

- Alle 27 combinaties van aanvrager, doelaccounttype en GET/PUT/DELETE, met controle van blijvende gegevens.
- Alle negen rolcombinaties bij accountaanmaak.
- Gefilterde lijsten, verboden promoties en wijzigingen buiten de beheerscope.
- Soft delete, herhalen, behoud van ID en historie, intrekking van meerdere sleutels en heractiveren zonder herstel van oude sleutels.
- Gelijktijdige sleuteluitgifte en soft delete.
- Sleutelbeheer buiten de toegestane accountscope, ongeldige invoer en onbekende IDs.

De bestaande RBAC- en PII-tests zijn aangepast aan de nieuwe beheerscope. De encrypted-RBAC-test blijft de versleutelde opslag, e-mailhash, authenticatie en foutresponses controleren. Tests gebruiken aparte tijdelijke PostgreSQL-databases; de reviewdemo gebruikt een eigen lokale kopie van de demodatabase.

```bash
dotnet test CargoHub.sln --configuration Release
```

Voor de encrypted-RBAC-test is de bestaande goedgekeurde lokale GDPR-testserver op poort 55433 of de GitHub Actions-testomgeving nodig. Negen aanvullende GDPR-migratietests vragen bovendien hun eigen expliciete omgevingsvariabele; zonder die configuratie worden die overgeslagen en niet als geslaagd geteld.

## Verificatieresultaat

Op 7 december 2026: 351 unitcases en 129 integratiecases geslaagd (480 totaal); 9 aanvullende GDPR-databasecases bewust overgeslagen zonder hun extra configuratie. De encrypted-RBAC-integratietest is wel uitgevoerd op de goedgekeurde lokale PostgreSQL-testserver en slaagt.

Van de integratiecases zijn 51 nieuwe FR-3-scenario’s. De lokale HTTP-demo slaagt voor 24 controles. Het integration-coverage-rapport meet 84,9% regelcoverage van de API; AccountsController, AccountManagementService en ApiKeysController worden voor 100% van hun regels geraakt. Dit is geen claim van volledige pad- of branchdekking. Unit- en integratiepercentages worden niet bij elkaar opgeteld.
