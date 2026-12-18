# NFR 2.4 Performance monitoring testen

Voor [#105](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/105) is de afgesproken monitoring als één geheel getest: aanvraag meten, registreren, via de beveiligde route raadplegen en zo nodig eenmaal melden. De basis is de code uit #104, commit 27742e8. Er zijn geen productiecodewijzigingen nodig gebleken. De bestaande afspraken uit [NFR 2.1](NFR-2.1-meetdefinitie-en-meldingsbeleid.md), [registratie](NFR-2.2-responstijden-registratie.md) en [raadpleging/meldingen](NFR-2.3-metingen-raadplegen-en-melden.md) blijven gelden.

## Resultaat op 15 december 2026

De volledige suite telt 136 geslaagde xUnit-tests, zonder fouten of overgeslagen tests: 114 bestaande controles en 22 nieuwe scenariotests. De tijdelijke PostgreSQL-systeemtest heeft daadwerkelijk meegedraaid; het is geen run waarbij die test alleen is overgeslagen.

| Nieuwe controles | Aantal |
|---|---|
| Drie gecontroleerde duren gecombineerd met status 200, 401, 403 en 500 | 12 |
| Inclusieve van/tot-grenzen, exact tijdstip, equivalente offset en lege periode | 4 |
| Ongeldige filters en parameters met correcte registratie van 400 | 6 |
| Totaal nieuwe tests | 22 |

## Stabiele duurmetingen

De nieuwe tests gebruiken TimeProvider met een monotone tellerfrequentie van 1.000.000.000 tikken per seconde. Alleen de testmiddleware schuift die teller vooruit voor een speciaal testendpoint. Er wordt niet geslapen om een aanvraag traag te maken. De UTC-klok staat afzonderlijk vast voor voorspelbare periodefilters; de opgeslagen duur komt uit de monotone teller.

| Tellerwaarde | Gecontroleerde duur | is_slow | Aantal meldingen |
|---|---|---|---|
| 299.999.999 | 299,999999 ms | false | 0 |
| 300.000.000 | Precies 300 ms | false | 0 |
| 300.000.001 | 300,000001 ms | true | 1 |

Iedere rij is getest bij 200, 401, 403 en 500. De teller schuift voor deze testaanvraag vóór authenticatie vooruit, zodat ook een vertraagde weigering gecontroleerd kan worden. De speciale route en testmiddleware zitten alleen in de testhost; er is geen productie-delayendpoint toegevoegd.

## Registratie, raadpleging en melding samen

De testhost gebruikt de echte PerformanceMiddleware, AccessLogMiddleware, schrijfservices, ConsoleSlowRequestNotifier, PerformanceMetricsController, API-key-handler en centrale autorisatiepolicy. Fictieve keys worden uitsluitend gehasht in een tijdelijke EF InMemory-database opgeslagen. Requests gaan via een echte lokale Kestrel-server.

Na de gecontroleerde aanvraag leest een bevoegde root de meting terug via /api/v2/metrics/performance. Duur, tellerwaarde, status en classificatie moeten exact kloppen. Bij een overschrijding moet de consolemelding dezelfde request_id en duur bevatten. Account-ID en rollen mogen niet in de performance-response staan.

De eerste monitoringaanvraag toont alleen de al afgeronde testaanvraag. De tweede toont twee eerdere metingen. Na drie HTTP-aanvragen bestaan precies drie performance-records met verschillende request-ID's. Monitoring telt dus mee zonder zichzelf tijdens één raadpleging opnieuw te blijven registreren. Het teruglezen van een oude trage meting verstuurt evenmin opnieuw een melding voor die meting.

Een alleen in de testhost aanwezige voltooiingsbarrière wordt vóór de productionele logcallbacks geregistreerd en draait daardoor erna. Assertions wachten tot schrijven en melden voltooid zijn. De time-out is alleen een grens voor falende HTTP-/I/O-afhandeling; hij bepaalt geen gemeten responstijd. Dit voorkomt dat de test een melding mist doordat die toevallig iets later wordt weggeschreven.

## Periodegrenzen en ongeldige invoer

Drie historische testrecords liggen op 12:00:00.000, 12:00:00.001 en 12:00:00.002 UTC. De query met het eerste en laatste tijdstip geeft alle drie terug. Een query met van en tot exact op het middelste tijdstip geeft één record. Dezelfde periode met +01:00-offset levert hetzelfde resultaat. Een periode zonder match geeft nul resultaten en Cache-Control: no-store blijft ingesteld.

De zes nieuwe foutgevallen zijn een datum zonder tijdzone/tijd, een omgekeerde periode, een onmogelijke kalenderdatum, size=0, een negatief paginanummer en een dubbele from-parameter. Ze geven ieder 400, precies één eigen performance-record en geen overschrijdingsmelding bij de gecontroleerde nulduur van de query.

De bestaande #104-tests blijven ook root/scopes, ingetrokken en ontbrekende sleutels, eerste/laatste pagina, bewaartermijn, ontbrekende peer, corrupte gegevens en foutafhandeling van notificaties controleren.

## PostgreSQL en afbakening

De bestaande systeemtest start de echte Program.cs met een eigen tijdelijke PostgreSQL-database en fictieve accounts. Die test controleert 20 auditpogingen met corresponderende performance-records en vier metricsaanvragen: root 200, admin 403, ontbrekende key 401 en beperkte root 403. Hij draaide in dezelfde volledige run mee.

De PostgreSQL-fixture bouwt het huidige model op via EnsureCreated. Dit is geen bewijs voor EF-migratiegeschiedenis, encryptie of productiebelasting. De nieuwe vaste duren zijn expliciet gesimuleerd; testuitvoertijden in de TRX zijn geen productie-responstijden of p95-benchmark. De Docker-peermontages zijn al afzonderlijk bij #104 gecontroleerd en daarvoor wordt hier geen nieuwe proef geclaimd.

Er zijn geen bedrijfsgegevens of bron-JSON-bestanden gewijzigd. De tijdelijke database en testcontainer zijn na afloop verwijderd. Er is niet naar de VPS gedeployd.

## Bewijs en herhalen

- [Resultaat per test en hash van de oorspronkelijke TRX-run](performance/nfr-2.4/test-results.json).
- [Bestandsindex met hashes van de voorbeelden](performance/nfr-2.4/evidence-index.json).
- [Voorbeeld: precies 300 ms, status 200, geen melding](performance/nfr-2.4/boundary-300000000-200.json).
- [Voorbeeld: net boven 300 ms, status 401, één melding](performance/nfr-2.4/boundary-300000001-401.json).
- [Resultaten van de echte API/PostgreSQL-systeemtest](performance/nfr-2.4/postgres-system-results.json).

Volledige suite met Docker gestart, vanuit de repository-root:

```bash
bash tests/CargoHub.AccessLog.Tests/run-audit-system-tests.sh
```

Verwacht voor deze versie 136 geslaagd en nul overgeslagen. Resultaten staan onder TestResults/audit77; de zestien nieuwe grens- en periodevoorbeelden onder system/performance105. Deze gegenereerde map is uitgesloten van Git.

Alleen de nieuwe gecombineerde tests:

```bash
dotnet test tests/CargoHub.AccessLog.Tests/CargoHub.AccessLog.Tests.csproj --filter FullyQualifiedName~PerformanceMonitoringFlowTests
```

Verwacht 22 geslaagde tests; hiervoor is geen externe PostgreSQL-server nodig. Een gewone volledige dotnet test zonder CARGOHUB_TEST_ADMIN_CONNECTION slaat de ene PostgreSQL-systeemtest expliciet over: verwacht dan 135 geslaagd en 1 skipped. Dat is geen vervanging van de volledige databaseproef.
