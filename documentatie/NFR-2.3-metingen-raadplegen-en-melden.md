# NFR 2.3 Metingen raadplegen en overschrijdingen melden

Issue [#104](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/104) voegt beveiligde raadpleging en afzonderlijke veilige consolemeldingen toe aan de registratie uit #103. De gemaakte keuzes volgen [NFR 2.1](NFR-2.1-meetdefinitie-en-meldingsbeleid.md): inclusieve UTC-filters, alleen root, 30 dagen bewaren en iedere aanvraag strikt boven 300 ms eenmaal melden. Geen e-mail of bundeling. De bronbasis is d699ce5, inclusief de inmiddels samengevoegde #103-implementatie.

## Gebruik in Bruno en Swagger

De route is `GET /api/v1/metrics/performance`. Met `Api__Version=v2` is dit `GET /api/v2/metrics/performance`. Het lokale http-launchprofiel gebruikt poort 5268. Een bestaande root-key met wildcardscope werkt; een beperkte root-key moet `metrics` met `GET` toestaan:

```json
{"metrics":{"GET":true}}
```

Bruno: kies GET, zet uitsluitend het volgende adres in het URL-veld en voeg je eigen lokale sleutel toe via de header API_KEY. Sla de sleutel op als geheime lokale variabele, niet in de repository.

```text
http://localhost:5268/api/v2/metrics/performance?from=2026-12-15T00:00:00Z&to=2026-12-15T23:59:59.999Z&page=1&size=50
```

Gebruik v1 wanneer je API nog onder v1 draait. Voor v2: stop de bestaande API, voer in dezelfde terminal `export Api__Version=v2` uit en start opnieuw met `dotnet run --project api-csharp --launch-profile http`. De databaseverbinding en bestaande lokale root-key blijven nodig; er zijn voor deze wijziging geen nieuwe databasemigraties of accounts nodig.

Swagger: open http://localhost:5268/swagger/index.html, kies Authorize en vul je lokale root-key in. Zoek GET /api/v2/metrics/performance, kies Try it out en vul from, to, page en size in. Klik Execute. Voer eerst een magazijnaanvraag uit wanneer je herkenbare gegevens wilt tonen. De respons van de metricsaanvraag zelf wordt pas na afloop geregistreerd en verschijnt daarom hoogstens in een volgende raadpleging.

## Toegang en queryvalidatie

De bestaande API-key-handler en centrale CargoHubAccess-policy controleren actief account, actieve sleutel, rol en endpoint_access. Alleen root met metrics/GET of een passende wildcard krijgt toegang. Admin en user worden ook bij een volledige wildcardscope geweigerd. De controller controleert aanvullend de rootclaim op dezelfde geauthenticeerde identity. Rolheaders geven geen bevoegdheden. Er is geen publieke route buiten het API-prefix.

from en to zijn verplicht, inclusief en in ISO 8601 met expliciete offset. Andere offsets worden naar UTC omgerekend. Encodeer een plus in de URL als %2B. from mag niet na to liggen; maximaal 31 dagen per aanvraag. page is standaard 1 en minimaal 1; size is standaard 50, minimaal 1 en maximaal 200. Dubbele en onbekende queryparameters worden geweigerd. Een pagina voorbij het einde geeft een lege data-array, met behoud van de totalen.

| Situatie | Status |
|---|---|
| Root met toegestane sleutel en geldige periode | 200 |
| Ontbrekende, onbekende of ingetrokken sleutel | 401 |
| Admin, user of root zonder metrics-scope | 403 |
| Ongeldige periode, dubbele parameters of ongeldige paginering | 400 |
| Onleesbare, corrupte, onvolledige of te grote historie; ontbrekende peer | 503 |

Alle succesvolle responses krijgen Cache-Control: no-store; de productie-opstartcode stelt deze header ook vóór authenticatie in voor weigeringen. Foutmeldingen bevatten geen ruwe regels, paden of requestwaarden.

## Response en bewaartermijn

De response bevat data, page, size, total_count en total_pages. Data bevat uitsluitend de 14 performancevelden van schema 1.0; account-ID's, rollen en requestinhoud worden niet toegevoegd. De reader valideert ook de oorspronkelijke tellerwaarden, de berekende duur, is_slow en de toegestane status/uitkomstcombinatie. Onbekende velden, dubbele JSON-properties, een andere schemaversie en inconsistente classificatie geven 503 in plaats van ongecontroleerde doorvoer.

Naast de pagina staan requested_from, requested_to, retention_cutoff_utc en period_truncated_by_retention. De cutoff wordt eenmaal per aanvraag vastgelegd als UTC-nu min 30 dagen. Records exact op de cutoff tellen mee; oudere records worden nooit teruggegeven, ook als fysieke opschoning nog moet plaatsvinden. Bij een gevraagde oudere periode wordt de effectieve start begrensd en de vlag true. Een volledig verlopen periode geeft data [] met de vlag true. Dat is geen bewijs dat er vroeger geen verkeer was.

De volgorde is timestamp, request_id en vervolgens een interne bron-/regelvolgorde bij gelijke waarden. Het is geen blijvende snapshot over meerdere pagina-aanvragen: nieuwe records of opschoning kunnen totalen veranderen. Per bestand wordt alleen de lengte bij openen gelezen. Zo blijft de leesactie begrensd en ontstaat geen recursie door de eigen monitoringrequest.

De eigen map komt uit Performance:Directory. Performance:AdditionalDirectories accepteert maximaal acht extra, vooraf geconfigureerde mappen. In Docker is het performancevolume van de andere slot op /app/logs/performance-peer:ro gemonteerd. Beide slotgeschiedenissen worden samengevoegd; identieke request-ID's worden niet stil verwijderd. Nieuwe instanties vragen een overeenkomstige bronconfiguratie of centrale opslag.

Een dag zonder bestand is een geldige lege bron. Een ontbrekende geconfigureerde peerbron is een storing. De scan is begrensd tot samen 32 MiB en 100.000 regels, met maximaal 16.384 tekens per regel. Symlinks worden niet gevolgd. Een tijdelijk onvolledige laatste regel tijdens gelijktijdige append kan 503 opleveren; probeer dan opnieuw. Bij de scanlimiet kies je een kleinere periode. De reader wijzigt geen historie.

## Consolemeldingen

Na de afgesloten meting schrijft PerformanceMiddleware eerst het record en vraagt daarna eenmaal een melding aan wanneer is_slow true is. De bestaande guard tegen dubbele callbacks blijft gelden. Precies 300 ms meldt niet; een meetbare waarde erboven wel. Een nieuwe trage aanvraag naar hetzelfde endpoint krijgt een eigen melding. Ook trage fouten, weigeringen en afbrekingen worden volgens dezelfde classificatie gemeld.

ConsoleSlowRequestNotifier heeft een eigen vaste JSON-selectie: timestamp, code slow_request, instance_id, request_id, http_method, endpoint, status_code, outcome, duration_ms en threshold_ms. De notifier valideert de interne DTO aanvullend voordat hij schrijft. De oorspronkelijke metadata komt uitsluitend uit servereigenschappen; een schema kan op zichzelf niet bewijzen dat een tekst geen geheim is.

De beperkte PrivacyConsoleLoggerProvider blijft vrije berichtformatters, scopes en exceptions weren. De nieuwe notifier gebruikt een aparte, strikt getypeerde output in plaats van die bescherming te versoepelen. Het is een consolemelding, geen garantie dat een beheerder actief een bericht ontvangt. Er is geen pollinginterval, e-mail, bundeling, herinnering of nieuw HTTP-request door de melding. Daardoor ontstaat geen monitoringlus.

Een opslagfout verhindert de melding niet zolang de meting beschikbaar is. Bij een notificatiefout blijft de oorspronkelijke API-response behouden. FailedNotifications telt de fout en een vaste operationele melding met EventId 2303 verschijnt als performance_notification_failed. Een onzekere schrijfpoging wordt niet stil opnieuw geprobeerd. Bestaande codes 2301, 2302 en 7401 blijven herkenbaar.

## Uitgevoerde controles op 15 december 2026

De volledige suite bevat 114 geslaagde tests, zonder fouten of overgeslagen tests: 91 bestaande controles en 23 nieuwe controles voor raadpleging en notificatie. De bestaande PostgreSQL-systeemtest is uitgebreid met vier metricsaanvragen via de echte Program.cs: actieve root 200, admin 403, ontbrekende sleutel 401 en beperkte root 403. De fixture gebruikt fictieve accounts en een tijdelijke database via EnsureCreated; dit is geen migratie- of encryptietest.

De nieuwe HTTP-tests gebruiken de echte API-key-handler en centrale policy met een tijdelijke InMemory-database. Ze controleren root/scopes, ongeldige parameters, inclusieve grenzen en offsets, eerste/laatste/lege pagina, bewaartermijn, ontbrekende peer en veilige afhandeling van corrupte of ongoedgekeurde velden. Meldingen zijn getest met gecontroleerde tellers onder, exact op en boven 300 ms. Vier aanvragen, waaronder twee trage, leveren precies twee meldingen op, ook bij dubbel geregistreerde performance-middleware. Ongeldige metadata en falende output blijven veilige fouten.

De afzonderlijke Docker-opslagproef is ook geslaagd: beide slots konden de performancehistorie van de andere slot lezen en een schrijfpoging op die peermontage werd geweigerd. De instanties draaien als niet-rootgebruiker met 700/600-rechten en een read-only rootfilesystem. De historie blijft behouden bij containervervanging. Hiervoor zijn de echte Dockerfile en Compose gebruikt met eigen testvolumes en vrije lokale poorten; de lokaal aanwezige postgres:16-variant vervangt postgres:16-alpine en de proxy is niet gestart. De eigen testcontainers en testvolumes zijn na afloop verwijderd.

Bijlagen:

- [Resultaat per test en hash van de TRX-run](performance/nfr-2.3/test-results.json).
- [Echte API- en PostgreSQL-resultaten](performance/nfr-2.3/system-results.json).
- [Docker-peermontage en behoud van historie](performance/nfr-2.3/docker-results.json).

Volledige suite met Docker en eigen tijdelijke PostgreSQL-server:

```bash
bash tests/CargoHub.AccessLog.Tests/run-audit-system-tests.sh
```