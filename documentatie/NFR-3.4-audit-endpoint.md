# NFR 3.4 Auditgegevens opvragen

Issue [#76](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/76) voegt `GET /api/v1/access/audits` toe. Met de bestaande versieconfiguratie `Api:Version=v2` is dit `GET /api/v2/access/audits`. Er is geen extra onbeveiligde route buiten het API-prefix.

De implementatie is aangesloten op de accountauthenticatie en het sleutelbeheer die tijdens deze taak op main beschikbaar kwamen, bronbasis fcc72d2 (inclusief #75). Er worden geen nieuwe accounts, API-keys of authenticatiebypasses geïntroduceerd.

## Gebruik en toegang

Alleen een actief, geauthenticeerd rootaccount met een actieve API-key waarvan `endpoint_access` de resource `access` en methode `GET` toestaat, mag gegevens opvragen. De bestaande wildcardscope geldt ook. De centrale AccessRules kent `access` nu expliciet als afzonderlijke root-only resource; admins krijgen hierdoor geen extra rechten. De controller controleert daarnaast de rootclaim op dezelfde geauthenticeerde identity. API-key- en rolheaders worden niet rechtstreeks als identiteit vertrouwd.

Voorbeeld van een sleutel-scope, via de bestaande beheerfunctie toe te kennen:

```json
{"access":{"GET":true}}
```

Een verzoek in Bruno:

```text
GET http://localhost:5000/api/v2/access/audits?from=2026-12-01T00:00:00Z&to=2026-12-07T23:59:59.999Z&page=1&size=50
API_KEY: gebruik-je-bestaande-root-sleutel
```

Pas poort en API-versie aan jullie host aan. Bewaar de echte sleutel uitsluitend in een lokale geheime Bruno-variabele, niet in dit document of Git. Swagger toont de vier queryparameters en de API_KEY-beveiliging.

## Periode en pagina's

`from` en `to` zijn verplicht en moeten een ISO 8601-tijdstip met expliciete tijdzone bevatten. `Z` is UTC; andere offsets worden naar UTC omgerekend. Beide grenzen tellen mee. Een periode mag maximaal 31 maal 24 uur beslaan en from mag niet na to liggen. Alleen een datum of een tijd zonder offset wordt afgewezen. Encodeer een plus in een queryoffset als `%2B`.

`page` begint bij 1 en is standaard 1. `size` is standaard 50, minimaal 1 en maximaal 200. Ongeldige, dubbele en onbekende queryparameters geven 400. De response bevat `data`, `page`, `size`, `total_count` en `total_pages`. Een lege periode heeft data [] en total_pages 0. Een pagina voorbij het einde is geldig en bevat data []. Records staan oplopend op UTC-timestamp en daarna request_id; bron en regelpositie vormen een interne laatste sortering bij gelijke waarden.

Paginering is geen blijvende snapshot over meerdere HTTP-aanvragen. Wanneer de bestanden tussen pagina-aanvragen veranderen, kunnen totalen of pagina's veranderen. De reader leest per bestand de lengte bij openen en volgt geen nieuwe toevoegingen tijdens die leesactie. De auditrequest zelf wordt pas na de response gelogd en wordt dus niet recursief in dezelfde response opgenomen.

## Bestanden en privacy

De reader opent alleen de vaste namen `access-dd-mm-yyyy.log` voor de relevante UTC-dagen in de geconfigureerde mappen. Een request kan geen map of bestandsnaam kiezen. De eigen logmap komt uit AccessLog:Directory. `Audit:AdditionalDirectories` kan maximaal acht extra mappen bevatten. Docker Compose monteert het logvolume van de andere slot op `/app/logs/peer:ro` en configureert die map als extra leesbron. De eigen map blijft schrijfbaar. Het image bereidt beide mountpunten met de applicatiegebruiker als eigenaar voor.

De reader voegt beide bronnen samen en verwijdert geen records als request-ID's toevallig gelijk zijn. Hij retourneert uitsluitend de tien velden van schema 1.0; extra velden, dubbele JSON-properties, ongeldige waarden of een ander schema worden niet ongecontroleerd doorgegeven. API-keys, bodies en ruwe logregels worden niet teruggestuurd. Het endpoint voegt `Cache-Control: no-store` toe.

De scan is begrensd tot 32 MiB en 100.000 regels per aanvraag. Het maximum geldt samen voor alle bronnen. Een regel mag maximaal 16.384 tekens bevatten. Een corrupt bestand, onvolledige laatste regel, overschreden scanlimiet, symlink of onbereikbare peerbron geeft een generieke 503. Er wordt geen gedeeltelijke dataset als volledig resultaat aangeboden en er worden geen paden of ruwe regels in de foutmelding geplaatst. Een onvolledige regel tijdens gelijktijdig schrijven kan tijdelijk 503 geven; probeer dan opnieuw. Bij een limietoverschrijding kiest root een kleinere periode. De reader wijzigt of repareert geen bestanden.

Wanneer de eigen map nog niet bestaat is de lokale geschiedenis leeg. Een geconfigureerde peerbron die ontbreekt wordt als storing behandeld. Alleen bestaande dagbestanden worden gelezen; voor dagen zonder bestand zijn er geen records. De reader kan op basis van bestanden niet vaststellen of eerdere logregels ooit door een beheerder verwijderd zijn. Bewaartermijn en technische onveranderbaarheid blijven afzonderlijke beheerafspraken.

## Verwachte responses

| Situatie | Status |
|---|---|
| Actieve root-key met access/GET-recht en geldige aanvraag | 200 |
| Geen, onbekende of ingetrokken API-key | 401 |
| Admin, user of root-key zonder benodigde scope | 403 |
| Ongeldige periode of paginaparameters | 400 |
| Corrupte, onvolledige of onbereikbare historie; scanlimiet bereikt | 503 |

## Testbewijs

De gerichte suite bevat 59 tests: de 24 bestaande access-logtests, zeven privacytests en 28 auditgevallen. De auditgevallen controleren toegang, queryvalidatie, lege/eerste/laatste pagina, een extreem hoog paginanummer, inclusieve grenzen, offsets, samenvoegen van twee bronnen, ontbrekende peer, corrupte gegevens en scanlimiet.

Zeven gevallen gebruiken de echte ApiKeyAuthenticationHandler en CargoHubAccessHandler met fictieve accounts en gehashte sleutels in een tijdelijke EF InMemory-database. Daarmee zijn de productie-handler en centrale policy over HTTP getoetst, inclusief root zonder scope en een ingetrokken sleutel. Dit is geen PostgreSQL-integratieproef of encryptiemigratietest. De overige autorisatiegevallen gebruiken uitsluitend in de testhost aangemaakte identities; die testmiddleware wordt niet in Program.cs opgenomen.

Resultaten van 7 december 2026 staan in [audit-test-results.json](audit-test-results.json). De [proef met de echte opstartcode](audit-smoke-results.json) controleert daarnaast zes verwachte HTTP-statussen en zes access-records: audit zonder sleutel 401, publieke v2-health en basisinformatie 200, onbekende routes 404 en een verkeerde methode op health 405. Deze proef gebruikt geen databaseverbinding. Opnieuw uitvoeren:

```bash
dotnet test tests/CargoHub.AccessLog.Tests/CargoHub.AccessLog.Tests.csproj --logger trx
```

De bijgewerkte Compose-configuratie is syntactisch gevalideerd. De toen nog openstaande Docker-controle is inmiddels uitgevoerd bij [NFR 3.5](NFR-3.5-audit-autorisatie-tests.md): beide peerbronnen zijn leesbaar en read-only, met correct eigenaarschap en behoud na containervervanging. Ook de aanvullende controles met de echte API en PostgreSQL staan daar beschreven. Er is niet naar de VPS gedeployd.
