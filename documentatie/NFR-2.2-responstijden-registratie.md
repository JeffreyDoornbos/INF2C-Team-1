# NFR 2.2 Responstijden registreren

Issue [#103](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/103) registreert verwerkingstijden volgens de [afgestemde meetdefinitie](NFR-2.1-meetdefinitie-en-meldingsbeleid.md). Bronbasis: 3a701dd. De registratie bevat UTC-tijden, HTTP-methode, geselecteerde routetemplate, oorspronkelijke tellerwaarden, duur en de classificatie strikt boven 300 ms. Requestinhoud en API-keys worden niet opgeslagen.

## Wat is geïmplementeerd

PerformanceMiddleware staat voor UseRouting. Daardoor telt routing mee, gevolgd door authenticatie, autorisatie, endpointverwerking en de uiteindelijke serverafhandeling. Ook 4xx, 5xx, API-health, audits, toekomstige metrics-routes, onbekende API-routes en /health/ready worden gemeten. De geconfigureerde Swagger-route en paden buiten deze scope niet.

Een interne RequestTiming-feature maakt een eigen server-ID en gebruikt TimeProvider.GetTimestamp. Het eerste einde dat een van beide loggers vastlegt wordt hergebruikt: performance en audit krijgen dezelfde request_id, UTC-eindtijd, status en uitkomst. Dat eindmoment wordt vastgezet voor de eigen sinks schrijven. De auditlogger behoudt zijn oorspronkelijke start na routing en zijn afronding op drie decimalen; de nieuwe performance-meting begint voor routing en behoudt de oorspronkelijke precisie. Access-logschema 1.0 wordt niet uitgebreid.

De eindmeting gebeurt na de serverafhandeling. Het is geen browserlaadtijd of gegarandeerde ontvangst door de client. Waarneembare afbrekingen krijgen request_aborted, met null als voor de headers is afgebroken of de al verstuurde status erna. Foutafhandeling blijft verantwoordelijk voor de API-response. Interne heruitvoering en een dubbele registratie van dezelfde middleware maken geen extra performance-record.

## Classificatie zonder afrondingsfout

De vergelijking is exact op de oorspronkelijke tellerwaarden:

```text
(decimal)elapsed_ticks * 1000 > 300m * timestamp_frequency
```

Precies 300 ms is niet traag. Eén meetbare tik erboven wel. Een decimal-tussenproduct voorkomt overflow bij grote Int64-tellerwaarden. duration_ms wordt als decimal afgeleid; is_slow wordt niet berekend uit de op drie decimalen afgeronde auditduur.

## Opslag en configuratie

Standaard schrijft de API in `Logs/Performance/performance-dd-MM-yyyy.log`, relatief aan de content root. Bij starten vanuit api-csharp staat de map dus onder api-csharp/Logs/Performance. De bestandsdatum volgt de UTC-eindtijd. Eén JSON-object per fysieke UTF-8-regel, zonder BOM. De map is uitgesloten van Git.

| Instelling | Standaard | Betekenis |
|---|---|---|
| Performance:Directory | Logs/Performance | Map voor deze instantie, relatief aan de content root of absoluut. |
| Performance:InstanceId | api-local | Intern label met maximaal 64 letters, cijfers, underscore of koppelteken; begint met letter of cijfer. |

Omgevingsvariabelen gebruiken Performance__Directory en Performance__InstanceId. Docker Compose gebruikt een apart blijvend volume per blue/green-slot op /app/logs/performance. Labels zijn api-blue en api-green. De rest van de rootfilesystem blijft read-only; de nieuwe map is van de applicatiegebruiker. Deel geen schrijfvolume tussen processen.

De 14 velden zijn schema_version, instance_id, request_id, started_at_utc, timestamp, http_method, endpoint, status_code, outcome, elapsed_ticks, timestamp_frequency, duration_ms, threshold_ms en is_slow. Het [JSON-schema](performance/nfr-2.2/performance-record.schema.json) beschrijft de vorm. De tellervergelijking en berekende duur zijn aanvullende semantische controles, geen JSON-schema-expressie.

Accountgegevens en rollen worden niet gekopieerd naar performance-records. Endpoint komt uitsluitend uit servermetadata; een onbekende route wordt null. Headers, querystrings, routewaarden, bodies, IP-adressen, namen, e-mail, credentials, scopes en exceptionteksten worden niet opgeslagen. Een vaste DTO en servergegenereerde request-ID voorkomen dat willekeurige requestvelden in het record terechtkomen.

## Schrijffouten en bewaartermijn

Een singleton-schrijfservice serialiseert append-operaties per proces en sluit/flusht na elke regel. Een bestaande onvolledige laatste regel wordt niet aan een nieuw record vastgeplakt. Een I/O- of rechtenfout verandert de oorspronkelijke API-response niet. FailedWrites telt gemiste records en de veilige consoleprovider herkent EventId 2301 als performance_log_write_failed. Er wordt geen fouttekst of bestandspad meegelogd. Dit is een operationele storingsmelding, niet de latere melding voor een trage request.

PerformanceRetentionWorker draait bij opstart en daarna ieder uur. Records met timestamp strikt ouder dan now_utc minus 30 dagen worden verwijderd. De exacte cutoff blijft behouden. Alleen performance-dagbestanden worden geselecteerd; auditbestanden blijven ongemoeid. Een grensbestand wordt onder dezelfde schrijfvergrendeling naar een tijdelijk bestand gefilterd en pas na volledige validatie vervangen. Oude bestanden zonder behouden records worden verwijderd.

Bij corrupte JSON, ongeldige UTF-8 of een onleesbaar bestand blijft het origineel bewaard. FailedCleanups en de vaste code performance_cleanup_failed (EventId 2302) maken het probleem zichtbaar. Een beheerder moet die storing herstellen; een mislukt onderhoud is geen garantie dat de fysieke bewaartermijn gehaald is. Een gestopt proces kan evenmin opruimen; de volgende start probeert opnieuw. De latere raadpleegfunctie moet verlopen records ook logisch uitsluiten, onafhankelijk van de fysieke schoonmaak.

## Testbewijs op 15 december 2026

De volledige suite telt 91 geslaagde tests, zonder fouten of overgeslagen tests: 60 bestaande controles en 31 nieuwe performancecontroles. De bestaande PostgreSQL-systeemtest is uitgebreid met controle van de performance-records uit de echte Program.cs.

| Controle | Resultaat |
|---|---|
| Onder, exact op en één tik boven 300 ms | Stabiel getest met gecontroleerde tellers; classificatie voor afronding. |
| Grote tellerwaarde | Geen overflow in de grensvergelijking. |
| Werk voor routing | Performance telt dit mee; audit behoudt zijn eigen start. |
| Audit-schrijffout | Extra tijd van die fout niet bij de performance-duur opgeteld. |
| 200, 401, 403, 404, 500 en serverfout | Uiteindelijke status en uitkomst geregistreerd. |
| Afbreking voor en na headers | Aborted met null respectievelijk de verstuurde 200. |
| Health, readiness, audits, toekomstige metrics-routes | Meegenomen; Swagger uitgesloten; geen dubbele middleware-records. |
| Fictieve keys, token, body, query en onbekend pad | Niet in performance-record; geen account_id of roles opgenomen. |
| 30-dagen-cutoff | Verlopen regels weg, exacte grens behouden, auditbestand behouden. |
| Corrupte JSON en UTF-8 tijdens onderhoud | Origineel ongewijzigd, foutteller verhoogd, tijdelijk bestand opgeruimd. |
| Echte API en PostgreSQL | Twintig auditpogingen hebben ieder een corresponderend performance-record met dezelfde ID, eindtijd, status en uitkomst. |

De PostgreSQL-proef gebruikt een eigen tijdelijke database en fictieve accounts. Het schema komt uit EnsureCreated; dit is geen migratie- of encryptietest. Testduren zijn geen p95-benchmark.

De afzonderlijke Docker-opslagproef gebruikt de echte Compose en Dockerfile met testvolumes, PostgreSQL 16 en twee API-slots op vrije lokale poorten. Beide instanties schrijven als niet-rootgebruiker met maprechten 700 en bestanden 600. De rootfilesystem blijft read-only. Na vervanging van blue bleven de twee oude performance-records behouden en kwam er één nieuwe bij. Green bleef ongewijzigd. De vier records hebben de juiste instance-labels en gedeelde audit-ID's/eindtijden. De lokaal beschikbare postgres:16-variant is gebruikt in plaats van postgres:16-alpine; de proxy en businessroutes zijn niet getest in deze opslagproef. De eigen testcontainers en testvolumes zijn opgeruimd.

Bijlagen:

- [Resultaat per test en hash van de TRX-run](performance/nfr-2.2/test-results.json).
- [Echte API-systeemresultaten](performance/nfr-2.2/system-results.json).
- [Twintig performance-records uit die proef](performance/nfr-2.2/runtime-examples.jsonl).
- [Docker-opslagresultaten en vier extra runtime-records](performance/nfr-2.2/docker-results.json).
- [Vorm- en semantische validatie](performance/nfr-2.2/schema-validation.json).

Volledige suite met Docker en een automatisch opgeruimde PostgreSQL-testcontainer:

```bash
bash tests/CargoHub.AccessLog.Tests/run-audit-system-tests.sh
```

Een gewone dotnet test zonder CARGOHUB_TEST_ADMIN_CONNECTION slaat de ene PostgreSQL-systeemtest expliciet over. Dat is geen bewijs van een geslaagde databasetest.

## Afbakening voor vervolgwerk

#104 voegt de root-only raadpleegfunctie met inclusieve periodefilters en het afgesproken meldingsbeleid toe. Deze taak registreert is_slow, maar stuurt nog geen slow_request-melding en biedt nog geen performance-raadpleegendpoint. De bestaande auditroute blijft de aparte auditgegevens tonen. Raadpleeg performancegegevens nu lokaal als bestand met bevoegde toegang tot de logmap.

#105 blijft de afzonderlijke taak voor de volledige monitoringtestset, inclusief de toekomstige periodefilters en overschrijdingsmeldingen. De hier toegevoegde tests dekken de registratie en de aanpassingen aan NFR-3.
