# NFR 3.3 Geheimen en gevoelige gegevens uit logs weren

Issue #75 beperkt de gegevens die de C#-API naar access-bestanden en de via ILogger aangesloten console schrijft. API-keys, tokens, wachtwoorden, bodies, querystrings, ruwe paden en onnodige persoonsgegevens worden niet als vrije tekst doorgegeven.

## Maatregelen

De access-logger gebruikt de bestaande vaste velden uit #73/#74. Endpoints komen uit de geselecteerde server-routetemplate. Accounts en rollen komen uitsluitend uit geauthenticeerde interne claims; een onbekend account blijft -1 met undefined. Een request-ID wordt nu altijd zelfstandig op de server gegenereerd. Daardoor kan een latere middleware die TraceIdentifier vanuit een clientheader invult die waarde niet alsnog in het access-bestand krijgen.

De standaard loggingproviders worden bij het opstarten vervangen door PrivacyConsoleLoggerProvider. Deze schrijft alleen timestamp, level, numerieke event_id en een vaste code. Hij roept de formatter niet aan en schrijft geen berichttekst, exception, stacktrace, scope, categorie of vrije eventnaam. Ook EF Core- en ASP.NET Core-meldingen via ILogger komen daardoor uitsluitend als metadata naar de console. EventId 7401 blijft herkenbaar als access_log_write_failed. Het aantal gemiste records blijft via DailyAccessLogWriter.FailedWrites beschikbaar in het proces.

Dit vermindert bewust de diagnostische details: bestaande transferberichten en foutteksten verschijnen niet meer letterlijk in de console. Gebruik de access-status en event-ID om een probleem te lokaliseren en reproduceer het met fictieve gegevens. Voeg geen extra provider, WriteLine met requestgegevens of onbeveiligde exception-output toe om dit te omzeilen. Een eventuele toekomstige diagnostische sink vraagt een afzonderlijke beoordeling van toegestane velden en toegang.

## Controle en grenzen

De bestaande 24 access-logtests controleren onder meer dat een fictief geheim in headers, query, body en een onbekend pad niet naar het access-bestand gaat, en dat exceptions geen onderdeel van access-records worden. Zeven aanvullende tests controleren de consoleprovider met fictieve sleutels, tokens, wachtwoorden, e-mail, adresgegevens en regelinjectie. Een formatter die wordt aangeroepen laat de test falen. De opslagfoutcode blijft afzonderlijk getest.

Dit zijn gerichte regressietests; zij bewijzen geen algemene herkenning van alle persoonsgegevens. De noodzakelijke interne account-ID en rollen blijven aanwezig volgens het auditcontract. De toekomstige authenticatie moet garanderen dat die claims interne identificatoren zijn, geen credentials. Een syntactisch geldige sleutel is niet met een regex van een interne ID te onderscheiden.

Deze wijziging verwijdert geen oude bestanden. Reeds opgeslagen gegevens vragen zo nodig een afzonderlijke inventarisatie en beheeractie. Python, Nginx, Docker-daemonlogs en externe monitoring vallen buiten deze C#-loggingproviders. Hun eigen privacyconfiguratie moet afzonderlijk worden gecontroleerd. De rootautorisatie voor het audit-endpoint blijft onderdeel van #76/#77.

Tests uitvoeren vanuit de repository-root:

```bash
dotnet test tests/CargoHub.AccessLog.Tests/CargoHub.AccessLog.Tests.csproj --logger trx
```

Zie privacy-test-results.json voor de feitelijke resultaten van deze uitvoering op 7 december 2026.
