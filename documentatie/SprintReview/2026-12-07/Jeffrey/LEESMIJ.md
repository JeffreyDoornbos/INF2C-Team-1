# Sprintreview 7 december - Jeffrey

## Wat laat ik zien?

Mijn werk: FR-2 (rollen, accounts en API-sleutels) en FR-3 (accountbeheer volgens de PO-afspraak en soft delete).

**De afspraak:** root beheert admins; admins beheren users. Users mogen bedrijfsgegevens lezen. Een API-sleutel kan die rechten verder beperken. Zonder geldige sleutel krijg je 401; met onvoldoende rechten 403.

De review-API draait lokaal op **http://localhost:5268/swagger/index.html**, met V2-routes. Hij gebruikt een aparte PostgreSQL-kopie `cargohub_review_20261207`; de oorspronkelijke `cargohub_demo`, de JSON-bestanden en de VPS zijn door deze voorbereiding niet gewijzigd.

## Demo in ongeveer vier minuten

De demoaccounts staan klaar: Jeffrey als root, `Sprintdemo admin` (account-ID **2**) en `Sprintdemo user` (account-ID **3**). De sleutels staan privé buiten Git. Met onderstaande commando's kopieer je telkens de juiste sleutel. Klik in Swagger op **Authorize**, verwijder eventueel de vorige autorisatie, plak de sleutel en bevestig. Inloggen gebeurt met de API-sleutel, niet met een e-mailadres of wachtwoord.

### 1. Ontbrekende authenticatie

Verwijder de autorisatie in Swagger. Voer `GET /api/v2/warehouses` uit.

**Verwacht: 401.** Zeg: "Zonder geldige sleutel kan iemand geen bedrijfsgegevens ophalen."

### 2. Root beheert admins

```bash
pbcopy < "$HOME/.codex/local-cargohub/sprint-review-20261207/root.key"
```

Autoriseer als root. Voer `GET /api/v2/accounts` uit: **200**, met alleen admins. Voer daarna `GET /api/v2/accounts/3` uit: **403**, omdat ID 3 een user is.

Zeg: "Root beheert volgens onze afspraak alleen admins. Ook een root-request wordt dus op het doelaccount gecontroleerd."

### 3. Admin beheert users

```bash
pbcopy < "$HOME/.codex/local-cargohub/sprint-review-20261207/admin.key"
```

Autoriseer als admin. `GET /api/v2/accounts` geeft **200**, met alleen users. `GET /api/v2/accounts/3` geeft **200** met het demoaccount.

Eventueel kun je met POST een extra user maken:

```json
{"name":"Review gebruiker","email":"review-extra-20261207@example.invalid","role":"user"}
```

**Verwacht: 201.** Gebruik telkens een nieuwe e-mail; een herhaling geeft bewust **409**. Verander de rol in de body naar `admin` of `root`: **403**. De beheerder kan zichzelf dus geen hogere rechten geven.

### 4. User mag lezen, maar niet beheren of schrijven

```bash
pbcopy < "$HOME/.codex/local-cargohub/sprint-review-20261207/user.key"
```

Autoriseer als user. `GET /api/v2/warehouses`: **200**. `GET /api/v2/accounts`: **403**. `POST /api/v2/item_groups` met de Swagger-voorbeeldbody: **403**.

Zeg: "Een geldige sleutel alleen is niet voldoende; de rol en de sleutelrechten moeten de actie allebei toestaan."

### 5. Soft delete trekt toegang in

Autoriseer opnieuw als admin en voer `DELETE /api/v2/accounts/3` uit: **204**. Nogmaals uitvoeren geeft opnieuw **204**. Haal het account opnieuw op: **200**, maar nu `is_active: false`. Het ID en de historie blijven bestaan.

Autoriseer vervolgens met dezelfde user-sleutel en voer `GET /api/v2/warehouses` uit: **401**. De sleutel is direct ongeldig. Ook na het weer activeren van het account blijft deze oude sleutel ingetrokken; er is een nieuwe sleutel nodig.

Na deze stap kun je de demo herstellen met het voorbereidingsscript hieronder. Kopieer daarna de nieuwe `user.key` als je opnieuw wilt autoriseren.

### Extra, alleen als er tijd is: beperkte root-sleutel

```bash
pbcopy < "$HOME/.codex/local-cargohub/sprint-review-20261207/limited.key"
```

`GET /api/v2/warehouses`: **200**. `GET /api/v2/accounts`: **403**. Dit is een sleutel van hetzelfde root-account, maar de sleutel is alleen voor warehouses toegestaan.

## Automatisch laten zien dat het werkt

Vanuit de projectmap:

```bash
python3 documentatie/SprintReview/2026-12-07/Jeffrey/demo_rbac.py --prepare
```

Het script werkt uitsluitend tegen localhost. Het controleert 24 echte HTTP-scenario's, waaronder bedrijfs-CRUD, verboden acties, accountbeheer, soft delete en blijvende sleutelintrekking. Na afloop staan de demoaccounts weer actief klaar, heeft de user een nieuwe sleutel en is de tijdelijke artikelgroep opgeruimd. Bestaande bedrijfsrecords worden niet overschreven. Sleutels worden niet in de uitvoer of het resultatenbestand geschreven.

De geregistreerde antwoorden staan in `demo-resultaten.json`. Dit zijn functionele controles; de gemeten tijden zijn geen performancebenchmark.

## Tests, coverage en CI/CD toelichten

- **Resultaat:** 480 tests geslaagd: 351 unitcases en 129 integratiecases. Daarvan zijn 51 nieuwe FR-3-scenario's. Negen aanvullende GDPR-databasecases zijn overgeslagen wegens hun aparte configuratie en worden niet als geslaagd geteld.
- **Encryptie:** de encrypted-RBAC-integratietest is wel uitgevoerd op een afzonderlijke goedgekeurde PostgreSQL-testserver en slaagt. De lokale Swagger-demo richt zich op RBAC en accountbeheer; hij demonstreert geen volledige PII-migratie.
- **Coverage:** het lokale integratierapport meet 84,9% regelcoverage van de API. De regels van AccountsController, AccountManagementService en ApiKeysController zijn voor 100% geraakt. Dat betekent niet dat iedere mogelijke situatie bewezen is; daarvoor testen we expliciet ook verboden rolcombinaties, invoerfouten en gelijktijdige requests.
- **Pipeline:** een push of PR voert automatisch build en tests met PostgreSQL uit. Op main is een PR met geslaagde PostgreSQL-check verplicht, ook voor beheerders. Alleen main start release en deploy. De reviewdemo draait lokaal; FR-2/FR-3 zijn via dev geïntegreerd en hoeven daarvoor niet naar de VPS.
- **Uitbreidbaarheid:** FR-3 gebruikt het bestaande accountmodel, de centrale rechtenmatrix en sleutelcontrole. Er was geen nieuwe databasemigratie nodig. Een gedeelde accountservice coördineert accountwrites en sleuteluitgifte; bestaande RBAC- en encryptietests blijven werken.

## Korte spreektekst

"Mijn focus lag op rollen, toegangscontrole en accountbeheer. We controleren nu niet alleen of een sleutel geldig is, maar ook wat de rol mag en welk type account iemand probeert te beheren. Root beheert admins en admins beheren users. Bij verwijderen bewaren we het account voor de historie, maar trekken we alle sleutels in. Ik laat dat zo zien met 200, 401, 403 en 204.

Het nut van de tests is dat we zowel toegestane als verboden acties controleren. We testen ook gelijktijdige sleuteluitgifte en verwijderen. Coverage helpt om gemiste code te zien, maar de inhoudelijke assertions bewijzen of de rechten en opgeslagen gegevens kloppen. Dezelfde tests lopen in de pipeline voordat we mergen."

## Laatste sprint

FR-4 staat nog open: het beleid van één actieve sleutel per user, expliciete sleutelvervanging en de bijbehorende beheertests. De koppeling en scopecontrole zijn al aanwezig, maar FR-4 is daarmee nog niet volledig afgerond. Stem eventuele vervaldatums en de precieze vervangingsworkflow af met de PO.

## Als de lokale API opnieuw gestart moet worden

De voorbereide code staat in de aparte checkout `/tmp/cargohub-review/dev`, op de FR-3-featurebranch. Met de bestaande lokale PostgreSQL-server:

```bash
cd /tmp/cargohub-review/dev
ConnectionStrings__CargoHub='Host=/tmp;Database=cargohub_review_20261207;Username=jeffreydoornbos' \
Api__Version=v2 ASPNETCORE_ENVIRONMENT=Development Swagger__Enabled=true \
dotnet run --project api-csharp --configuration Release --no-build --no-launch-profile -- --urls http://localhost:5268
```

Na een herstart of het verdwijnen van deze tijdelijke checkout: haal de gemergde dev-code opnieuw op, bouw die en gebruik dezelfde reviewdatabase. Voer de PII-migratie niet stilzwijgend op een andere database uit.
