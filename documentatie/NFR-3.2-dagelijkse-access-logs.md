# NFR 3.2 Dagelijkse access logs

Issue [#74](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/74) voegt dagelijkse access-logbestanden toe aan de C#-API. Het formaat volgt [NFR 3.1](NFR-3.1-access-logformaat.md) en de docentophelderingen van 25 november 2026. De bestandsnaam is gecorrigeerd naar de expliciete issue-eis: `access-dd-mm-yyyy.log`. De inhoud blijft JSON Lines, één JSON-object per afgesloten API-aanvraag.

## Werking

`AccessLogMiddleware` staat na `UseRouting` en vóór de endpointafhandeling. De logger selecteert het API-bereik en leest de server-routetemplate. Hij registreert een `OnCompleted`-callback, zodat de uiteindelijke serverstatus wordt gezien, ook als Kestrel een niet-afgevangen fout in een 500 omzet. Hij verandert geen responses en vangt applicatiefouten niet af voor de client. Een marker per context voorkomt dubbele records bij interne heruitvoering.

De logger meet vanaf zijn eigen middleware-ingang met een monotone timer tot de voltooiingscallback, vóór de schrijfactie. Routing vóór de middleware en de latere schijfschrijftijd vallen buiten `duration_ms`. Dit is geen implementatie van de afzonderlijke NFR 2-performance-eis en geen bewijs dat een client de volledige response heeft ontvangen. Afbrekingen die de server kan waarnemen worden afzonderlijk geregistreerd.

Alle `/api/v{positief versienummer}`-aanvragen die deze pijplijn bereiken worden meegenomen: ook 400/401/403/404/405/409/429/5xx en afbrekingen. Onbekende routes krijgen `endpoint: null`; ingevulde routewaarden en querystrings worden nooit als fallback opgeslagen. De geconfigureerde Swagger-route en `/health/ready` vallen buiten deze stroom. De logger ondersteunt v1 en v2; de Python-server zelf is niet aangepast.

De huidige API heeft nog geen authenticatie. Daarom is de identiteit standaard `account_id: -1` met `roles: ["undefined"]`. Bij latere authenticatie gebruikt de logger uitsluitend een geauthenticeerde identity met een geldige interne `ClaimTypes.NameIdentifier` en de rollen van diezelfde identity. Claims op een niet-geauthenticeerde identity worden genegeerd; bij 401 blijft het account onbekend. Ontbrekende of ongeldige rollen worden `undefined`. Headers zoals API_KEY of Authorization zijn nooit een bron voor het accountveld.

Plaats toekomstige authenticatie en autorisatie binnen de gelogde pijplijn, dus na de access-middleware en vóór de endpoints. Sluit de interne accountclaim aan bij het RBAC-werk. De rootautorisatie voor `/access/audits` hoort bij #76/#77; deze taak voegt geen audit- of beheerendpoint toe.

## Dagrotatie en gelijktijdige aanvragen

`DailyAccessLogWriter` is één singleton per proces. Hij kiest het bestand op basis van de UTC-eindtijd in het record. Een request van 23:59:59 tot 00:00:01 hoort dus bij de nieuwe dag. Er is geen middernachttimer nodig: een volgend record met een andere datum opent automatisch het betreffende dagbestand. Bij een herstart wordt achteraan aangevuld; bestaande volledige regels blijven behouden.

Een semaphore serialiseert de schrijfacties in dit proces. Elke schrijfactie opent het bestand exclusief voor schrijven, voegt de UTF-8-regel en newline toe, flusht en sluit het bestand. Er is geen achtergrondbuffer die bij een gewone processtop nog moet worden geleegd. Het verzoekcancellation-token wordt niet aan de schrijfactie doorgegeven: een vertrokken client mag zijn access-record niet annuleren. Abrupt procesverlies, stroomuitval en falende opslag kunnen nog steeds gegevensverlies veroorzaken; flushen is geen garantie tegen hardwareverlies.

Onder Unix krijgen nieuw aangemaakte logmappen modus 700 en nieuwe bestanden 600. Bestaande rechten worden niet automatisch verruimd of gecorrigeerd. De applicatie biedt geen wijzig- of verwijderfunctie voor logs. Dit is geen technisch onveranderbare opslag: de eigenaar en systeembeheerder kunnen bestanden nog wijzigen. Bewaartermijn, schijfruimtemonitoring en aanvullende opslagbescherming moeten nog door het team worden afgesproken; oude bestanden worden nu niet automatisch verwijderd.

## Configuratie en Docker

Lokaal is `AccessLog:Directory` standaard `Logs/Access`, relatief aan de content root van de API. Bij starten vanuit `api-csharp` staat bijvoorbeeld `api-csharp/Logs/Access/access-06-12-2026.log`. De map is uitgesloten van Git. Een absolute andere map kan via `AccessLog__Directory` worden ingesteld.

Docker Compose gebruikt `/app/logs/access` als schrijfbare map, terwijl de rest van de container read-only blijft. Het image maakt deze map met de applicatiegebruiker als eigenaar. Iedere slot heeft een eigen named volume:

| Slot | Compose-volume | Map in de container |
|---|---|---|
| api-blue | access-logs-blue | /app/logs/access |
| api-green | access-logs-green | /app/logs/access |

Deze volumes blijven behouden bij het vervangen van een container. Gebruik geen `docker compose down -v`: dat verwijdert de volumes, inclusief de database. Meerdere processen mogen deze logmap niet delen. Bij uitbreiding krijgt iedere instantie een eigen volume of wordt een centrale logvoorziening gekozen. #76 moet bij het ontsluiten van audits rekening houden met beide slots: een dag kan twee afzonderlijke bestanden met dezelfde naam hebben.

Inspectie op de server, uitgevoerd door een bevoegde beheerder in de Compose-map:

```bash
sudo docker compose exec api-blue sh -c 'ls -l /app/logs/access; tail -n 5 /app/logs/access/access-06-12-2026.log'
sudo docker compose logs --tail 50 api-blue api-green
```

Pas de datum en actieve slot aan. Het eerste commando toont de access-records; het tweede toont operationele meldingen over onder meer schrijffouten. De Compose-configuratie is gecontroleerd met `docker compose config --quiet`. Daarna is een geïsoleerd Docker-project gestart met de echte deployment-Compose en Dockerfile, verse testvolumes, PostgreSQL 16 en twee API-slots op vrije lokale poorten. Voor deze opslagproef is de lokaal aanwezige `postgres:16`-variant gebruikt in plaats van `postgres:16-alpine`; de proxy is niet gestart. De applicatie draaide als UID 1654 met een read-only rootfilesystem en schrijfbare logvolumes. De logmap had modus 700 en het bestand 600. Na geforceerde vervanging van de blue-container bleven twee oude regels behouden en kwam er één nieuwe bij. Green behield zijn ene eigen record. De testcontainers en uitsluitend hun eigen testvolumes zijn na afloop opgeruimd. Dit is een lokale Docker-proef op arm64; er is niet naar de VPS gedeployd.

## Foutafhandeling en herstel

Bij een I/O- of rechtenfout blijft de oorspronkelijke API-response behouden. Dit is bewust fail-open: een mogelijk al uitgevoerde voorraadmutatie krijgt geen misleidende foutmelding omdat het auditbestand niet geschreven kon worden. De mislukte regel wordt niet stil opnieuw geprobeerd en niet als geslaagd geteld. `FailedWrites` telt de gemiste records sinds de start van het proces. Een operationele Critical-melding met EventId 7401 meldt het aantal, zonder exceptiontekst, bestandspad, sleutels of requestgegevens. Dit is zichtbaar via de bestaande applicatielogging; een externe alarmering is nog niet aangesloten.

Na herstel van map, rechten of schijfruimte probeert iedere volgende aanvraag weer normaal te schrijven. Gemiste records worden niet achteraf gereconstrueerd. Bij een gedeeltelijke schrijffout probeert de schrijver uitsluitend de eigen onvolledige toevoeging terug te draaien. Een al aanwezige onvolledige laatste regel wordt niet overschreven of aan een nieuwe regel vastgeplakt: het bestand blijft onaangeroerd en nieuwe pogingen melden een schrijffout.

Herstelprocedure voor een onvolledige staart: haal de betreffende slot uit de verkeersstroom, bewaar het oorspronkelijke bestand beveiligd als incidentbewijs en laat de beheerder een gecontroleerd nieuw dagbestand beschikbaar maken. Bewaar alle complete records en documenteer de ontbrekende of onvolledige regel. Controleer daarna een nieuwe aanvraag en EventId 7401 voordat de slot teruggaat in gebruik. Deze handeling is beheerwerk, geen aangeboden API-functie.

## Uitgevoerde controles op 6 december 2026

De aparte testprojectmap `tests/CargoHub.AccessLog.Tests` staat in `CargoHub.sln` en draait daardoor mee in de bestaande CI-teststap. De tests gebruiken een echte lokale Kestrel-server met alleen testendpoints en tijdelijke bestanden. Er zijn geen externe databaseverbindingen nodig en geen bestaande JSON-brondata gewijzigd.

| Controle | Resultaat |
|---|---|
| Access-logtests | 24 uitgevoerd, 24 geslaagd, 0 mislukt |
| Statussen en onbekende identiteit | 200, 201, 400, 401, 403, 409, 429 en 503 correct geclassificeerd |
| Bekende en onbekende identiteit | Geverifieerde ID met gesorteerde unieke rollen; ongeauthenticeerde claims genegeerd |
| Afbrekingen | Voor en na headers; zowel serverabort als echte clientdisconnect |
| Exceptionafhandeling | Definitieve 500; fout na headers als aborted met de al verstuurde 200 |
| Gelijktijdigheid | 100 aanvragen leveren 100 parseerbare regels met unieke request-ID's |
| UTC-rotatie en herstart | Nieuwe dag op basis van eindtijd; bestaande records blijven behouden |
| Opslagstoring en herstel | Critical-melding en teller; originele 201 behouden; volgende request schrijft na herstel |
| Onvolledige staart | Onvolledige regel blijft onaangeroerd; schrijffout zichtbaar |
| Gegevensselectie | Fictief geheim in header, query, body en onbekend pad niet aanwezig in het access-bestand |
| Werkelijke CargoHub-opstartcode | 5 HTTP-aanvragen leveren 5 juiste access-records; Swagger uitgesloten |
| Docker-configuratie en opslag | Compose-validatie, schrijven als UID 1654, 700/600-rechten en behoud na containervervanging geslaagd; blue/green gescheiden |

De vijf HTTP-controles op de echte API zijn v2-health, v2-basisinformatie, een niet-aangeboden v1-healthroute, een onbekende POST-route met een fictieve querysecret en een verkeerde methode op health. De verwachte statusreeks is 200, 200, 404, 404, 405. Deze proef verifieert de aansluiting in `Program.cs`; de functionele magazijn-, order- en transfercontrollertests zijn hiervoor niet opnieuw uitgevoerd. Er wordt geen brede functionele of productielasttest geclaimd.

Bijlagen:

- [Resultaten per test met duur in milliseconden](access-logs/nfr-3.2/test-results.json), afgeleid van de werkelijke TRX-run; machine- en gebruikersnamen weggelaten.
- [HTTP-resultaten van de echte API](access-logs/nfr-3.2/smoke-results.json).
- [Werkelijk geschreven regels uit die lokale proef](access-logs/nfr-3.2/runtime-sample.jsonl); uitsluitend testverkeer.
- [Docker-opslagproef en vier runtime-records](access-logs/nfr-3.2/docker-results.json).
- [Schema-validatie van de runtime-regels](access-logs/nfr-3.2/runtime-schema-validation.json).

Opnieuw uitvoeren:

```bash
dotnet test tests/CargoHub.AccessLog.Tests/CargoHub.AccessLog.Tests.csproj --logger trx
```

De schemacontrole en de beperkte tests voor gegevensselectie vervangen de bredere beveiligingscontroles uit #75 niet. De roottoegang tot het latere audit-endpoint moet bij #77 nog daadwerkelijk worden geïmplementeerd en getest.

## Bronnen

Geraadpleegd op 6 december 2026:

- [Issue #74](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/74), dagelijkse bestanden met naam `access-dd-mm-yyyy.log`.
- Docentophelderingen `CargoHub-vragen-en-antwoorden (2).docx`, NFR 3.
- [ASP.NET Core middleware](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/middleware/?view=aspnetcore-10.0), plaatsing en afhandeling in de pijplijn.
- [TimeProvider.GetElapsedTime](https://learn.microsoft.com/en-us/dotnet/api/system.timeprovider.getelapsedtime?view=net-10.0), monotone duurmeting.
- [Kestrel HttpProtocol, .NET 10](https://github.com/dotnet/aspnetcore/blob/v10.0.0/src/Servers/Kestrel/Core/src/Internal/Http/HttpProtocol.cs), `OnCompleted` na uiteindelijke serverafhandeling, inclusief afgebroken requests.
