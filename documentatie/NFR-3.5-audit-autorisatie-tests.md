# NFR 3.5 Autorisatie en tests voor audits

Voor [issue #77](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/77) is gecontroleerd dat alleen geautoriseerde rootaccounts auditgegevens kunnen opvragen. De controle gebruikt de bestaande API-key-handler, centrale rechtenmatrix en het audit-endpoint van #76. De lokale main bevatte #76 bij de start nog niet; de eerder geteste implementatie is daarom als afhankelijkheid meegenomen in deze branch. Er zijn voor #77 geen nieuwe rollen of toegangsrechten toegevoegd.

## Resultaat

Op 7 december 2026 zijn 60 tests uitgevoerd en geslaagd, zonder fouten of overgeslagen tests. Dit zijn de 59 bestaande access-, privacy- en audittests plus één nieuwe systeemtest. Die systeemtest controleert 20 afzonderlijke HTTP-scenario's; deze scenario's worden niet als 20 extra xUnit-tests opgeteld.

De systeemtest start de echte CargoHub Program.cs in een apart proces en maakt op een eigen PostgreSQL-server een tijdelijke database met fictieve accounts en uitsluitend sleutelhashes. De huidige EF-databasemodellen worden via EnsureCreated opgebouwd. Dit test PostgreSQL-query's en de echte authenticatiepijplijn, maar is geen test van de EF-migratiegeschiedenis of PII-encryptie. Encryptie staat uitsluitend in deze tijdelijke testhost expliciet uit. Productieconfiguratie en bestaande databases worden niet gewijzigd.

## Getoetste toegang

| Situatie | Verwacht en waargenomen |
|---|---|
| Geen of onbekende sleutel | 401, geen auditgegevens |
| Ingetrokken sleutel of inactief account | 401, geen auditgegevens |
| Admin of user, ook met wildcardscope en vervalste Role-header | 403, geen auditgegevens |
| Root zonder access/GET-scope | 403, geen auditgegevens |
| Root met access/GET-scope | 200, alleen records binnen de periode |
| Root met bestaande wildcardscope | 200 |
| Sleutel ingetrokken nadat deze eerst succesvol is gebruikt | Volgende aanvraag direct 401 |
| Ongeldige periode door root | 400 |
| Ongeldige periode zonder authenticatie | 401; authenticatie gaat vóór queryvalidatie |
| Corrupte historie zonder sleutel of met admin-key | Nog steeds 401 of 403; geen leesfout of gegevenslek |
| Corrupte historie door root | Generieke 503 zonder ruwe regel of bestandspad |

## Datumfilters en ontbrekende bestanden

De bestaande tests controleren expliciete tijdzones, inclusieve from/to-grenzen, omgekeerde en te lange periodes, dubbele of onbekende parameters, ongeldige paginanummers en sizes. De nieuwe PostgreSQL-systeemtest bevestigt via de echte API dat een exact tijdstip aan beide grenzen één record oplevert. De eerste en laatste pagina bevatten de juiste records uit zowel de lokale als de peerbron.

Een dag zonder bestand levert een geldige lege dataset op. Ontbreekt het lokale dagbestand, maar bevat de peerbron wel gegevens, dan blijven die peerrecords beschikbaar. Ontbreekt de geconfigureerde peerbron zelf, dan krijgt root 503; onvolledige historie wordt niet stil als volledig aangeboden.

## Audittrail en privacy

Voor alle 20 HTTP-pogingen is precies één access-record aangetroffen. Status, gebeurtenistype, account-ID en rol zijn gecontroleerd. Bij een niet-geïdentificeerd account zijn dat ID -1 en rol undefined; bij geauthenticeerde root-, admin- en useraccounts zijn de echte interne test-ID en geverifieerde rol gebruikt. Een geweigerde root met beperkte sleutelrechten blijft herkenbaar als root, met status 403.

De response en access-bestanden bevatten geen van de fictieve API-keywaarden. De bestaande privacytests blijven onderdeel van de suite. De systeemtest wijzigt bewust tijdelijke bestanden om ontbrekende en corrupte data na te bootsen; de productiereader krijgt geen wijzig- of verwijderfunctie.

## Docker-controle

De bij #76 nog openstaande peermontage is aanvullend getest met de echte deployment-Compose en Dockerfile in een afzonderlijk Docker-project. Blue en green konden elkaars historie lezen, terwijl een schrijfpoging op de peermontage werd geweigerd. De applicatie draaide als UID 1654 met een read-only rootfilesystem, maprechten 700 en bestandsrechten 600. Na vervanging van blue bleven twee oude regels behouden en kwam één nieuwe erbij. Green bleef ongewijzigd.

De Docker-opslagproef en de PostgreSQL-systeemtest zijn afzonderlijke controles. Er wordt geen volledige productie-uitrol of encryptiecontrole geclaimd. Voor de opslagproef is de lokaal beschikbare postgres:16-variant gebruikt in plaats van postgres:16-alpine en is de proxy niet gestart. De testcontainers en de eigen testdata worden na afloop opgeruimd. Er is niet naar de VPS gedeployd.

## Bewijs en opnieuw uitvoeren

Bijlagen:

- [Resultaat per xUnit-test](access-logs/nfr-3.5/test-results.json), inclusief duur en hash van de oorspronkelijke TRX-run.
- [Twintig systeemscenario's en twintig access-records](access-logs/nfr-3.5/system-results.json), uitsluitend fictief testverkeer.
- [Docker-resultaten en vier runtime-records](access-logs/nfr-3.5/docker-results.json).
- [Schema-validatie van alle 24 runtime-records](access-logs/nfr-3.5/schema-validation.json).

Volledige suite met eigen tijdelijke PostgreSQL-server, vanuit de repository-root en met Docker gestart:

```bash
bash tests/CargoHub.AccessLog.Tests/run-audit-system-tests.sh
```

Het script kiest een eigen Compose-projectnaam en een vrije lokale poort. De databasebestanden staan in tijdelijke containeropslag. Het gebruikt alleen een vaste, expliciet fictieve testcredential op localhost. Het script overschrijft voor deze testrun de adminconnection met de verbinding naar zijn eigen container, start de tests en ruimt de container automatisch op. Resultaten staan onder TestResults/audit77: de TRX in die map en het systeemverslag onder system/system-results.json. Deze gegenereerde map is uitgesloten van Git.

Alleen de snelle suite:

```bash
dotnet test tests/CargoHub.AccessLog.Tests/CargoHub.AccessLog.Tests.csproj
```

Zonder CARGOHUB_TEST_ADMIN_CONNECTION wordt de PostgreSQL-systeemtest expliciet overgeslagen: verwacht dan 59 geslaagd en 1 skipped. Dat is geen bewijs dat de databasetest slaagt. In de bestaande CI is al een aparte PostgreSQL-server met deze omgevingsvariabele ingericht; de nieuwe test draait daar mee via CargoHub.sln. De broncode start nooit een productieverbinding of leest een bestaande database zonder de expliciete testconfiguratie.

Het acceptatiecriterium is voor de gecontroleerde versie aangetoond: auditgegevens zijn uitsluitend toegankelijk voor geauthenticeerde rootaccounts waarvan de actieve sleutel de juiste scope heeft. Testduren zijn uitvoertijden van controles, geen p95-performancebenchmark.
