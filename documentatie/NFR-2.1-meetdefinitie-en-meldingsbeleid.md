# NFR 2.1 Meetdefinitie en meldingsbeleid

Deze afspraak werkt [#102](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/102) uit voor hoofdkaart [#101](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/101).

## Afgestemde keuzes

| Onderwerp | Besluit |
|---|---|
| Fouten | Ook 4xx, 5xx en afgebroken API-aanvragen meten; onderscheiden van geslaagde aanvragen. |
| Monitoring | API-monitoringroutes, waaronder health, audits en latere performance-raadpleging, meenemen. Ook de aparte readiness-route /health/ready wordt meegenomen. |
| Toegang | Alleen geauthenticeerde rootaccounts met de benodigde API-key-scope mogen performancegegevens lezen. |
| Bewaartermijn | 30 dagen. |
| Meldingskanaal | Een veilige operationele consolemelding per gemeten overschrijding. |
| Bundeling | Geen bundeling, e-mail of herhaalde melding voor dezelfde aanvraag. Iedere nieuwe trage aanvraag krijgt een eigen melding. |
| Grens | Alleen strikt langer dan 300 ms is een overschrijding. Precies 300 ms niet. |

## Wat de meting betekent

We meten de serververwerking van een externe HTTP-aanvraag vanaf het binnenkomen in de eigen performance-middleware tot de voltooiingscallback van de server. Plaats de middleware expliciet vóór UseRouting, authenticatie, autorisatie en de endpointafhandeling. Daardoor tellen routing, databasewerk en geweigerde toegang mee. Registreer de callback direct bij binnenkomst, zodat ook kortgesloten en foutieve aanvragen kunnen worden afgehandeld.

Het eindpunt is Response.OnCompleted: de server heeft zijn responseafhandeling afgerond, of de aanvraag is waarneembaar afgebroken. Sla de eindtijd en duur op vóór de eigen performance-opslag en notificatie. Het is geen browserlaadtijd, netwerkretourtijd, TTFB of garantie dat een client alle bytes heeft gelezen. Een clientafbreking krijgt het resultaat request_aborted; behandel een eventueel al verstuurde 200 dan niet als een voltooide succesvolle response.

De volgorde van callbacks verdient een expliciete implementatiekeuze. Koppel NFR-2 en NFR-3 aan één server-owned requestcontext en één vastgelegd eindmoment voor beide sinks schrijven. Zo telt het schrijven van een auditregel niet onbedoeld mee in de performance-meting door de omgekeerde callbackvolgorde. Interne foutafhandeling of routeheruitvoering levert geen tweede meting op; een werkelijk nieuwe clientrequest wel.

De duur komt uit een monotone, hoge-resolutieteller, bijvoorbeeld TimeProvider.GetTimestamp met TimestampFrequency. Gebruik UTC-kloktijd uitsluitend voor start-/eindtijd en periodefilters. Trek geen UTC-kloktijden van elkaar af om de duur vast te stellen: een klokcorrectie mag geen negatieve of vertekende verwerkingstijd veroorzaken.

## Welke aanvragen meetellen

Meet alle methoden onder /api/v{positief versienummer}, voor de geconfigureerde versie en ook niet-bestaande versiepaden. De scope omvat businessroutes, authenticatiefouten, autorisatieweigeringen, ongeldige invoer, ontbrekende routes, verkeerde methoden, conflicten, rate limits, 5xx en waarneembare afbrekingen. Neem de publieke API-basisinformatie, API-health en huidige of toekomstige API-monitoringroutes mee, plus /health/ready buiten het API-prefix.

De geconfigureerde Swagger-route en statische documentatiebestanden vallen buiten deze meting. Protocolfouten die de webserver afwijst vóór de ASP.NET-pijplijn bereikt wordt, vallen onder serverdiagnostiek. Zij krijgen geen verzonnen applicatiemeting.

Een performance-raadpleegrequest krijgt zelf één meting na afloop. Het schrijven van die meting mag geen nieuw HTTP-request naar dezelfde route starten. Een consolemelding veroorzaakt evenmin een nieuwe meting. Hiermee blijven monitoringroutes zichtbaar zonder een meet- of meldlus.

## Eenheid en grens van 300 ms

De eenheid is milliseconden. Bewaar voldoende precisie om een grensbesluit te verklaren. Classificeer op de oorspronkelijke tellerwaarden, voor afronding voor presentatie:

```text
is_slow = elapsed_ticks * 1000 > 300 * timestamp_frequency
```

Gebruik voor deze vergelijking een voldoende ruim exact numeriek type, bijvoorbeeld decimal, zodat tussenproducten niet overlopen en de vergelijking niet afhankelijk wordt van floating-pointafronding. Bewaar elapsed_ticks en timestamp_frequency zodat het besluit later opnieuw te berekenen is. duration_ms is de afgeleide numerieke waarde; rond deze niet af voor classificatie. Presentatie mag drie decimalen tonen, maar toont daarnaast altijd is_slow.

| Werkelijke duur | is_slow | Consolemelding |
|---|---|---|
| 0 ms | false | Nee |
| 299,999 ms | false | Nee |
| 300,000 ms | false | Nee |
| 300,000001 ms, wanneer de teller dit onderscheid ondersteunt | true | Eén |
| 300,001 ms | true | Eén |
| 971,990 ms | true | Eén |

Een scherm kan 300,000 tonen terwijl de onderliggende waarde net hoger is. Het opgeslagen is_slow-veld en de oorspronkelijke tellerwaarden zijn dan bepalend; leid de classificatie niet opnieuw af uit de afgeronde schermwaarde. Alleen de resolutie van de gebruikte teller kan verschillen onderscheiden.

Ook een 401, 403, 404, 5xx of afbreking boven de grens geeft één melding. Een trage fout is zowel een fout als een performance-overschrijding. Houd in rapportages status, resultaat en duur afzonderlijk zichtbaar; meng afgebroken aanvragen niet ongemerkt met succesvol afgeronde aanvragen.

## Opgeslagen velden

Elke aanvraag krijgt één record. Dit is een afzonderlijk performancecontract, geen stilzwijgende uitbreiding van access-logschema 1.0.

| Veld | Type en betekenis |
|---|---|
| schema_version | String 1.0 voor het nieuwe performanceformaat. |
| instance_id | Veilige, intern geconfigureerde instantiecode, bijvoorbeeld api-blue of api-green; geen hostadres of clientwaarde. |
| request_id | Servergegenereerde ID, gedeeld met NFR-3 via vertrouwde interne context. Nooit een ongecontroleerde header. |
| started_at_utc | UTC-starttijd in ISO 8601 met Z. |
| timestamp | UTC-eindtijd in ISO 8601 met Z; bepalend voor periodefilter en bewaartermijn. |
| http_method | Veilige hoofdlettermethode; onbekende methode OTHER. |
| endpoint | Geselecteerde server-routetemplate zonder ingevulde waarden of querystring. Null als geen passende route is geselecteerd. |
| status_code | Werkelijk verstuurde eindstatus; null bij afbreking vóór responseheaders. Geen verzonnen 499. |
| outcome | request_completed, authentication_failed, authorization_denied, request_failed of request_aborted, met dezelfde betekenis als NFR-3. |
| elapsed_ticks | Niet-negatief aantal tikken tussen meetstart en het vastgelegde meeteinde. |
| timestamp_frequency | Positief aantal tikken per seconde van dezelfde teller. |
| duration_ms | Afgeleide, eindige en niet-negatieve numerieke duur. |
| threshold_ms | Getal 300; bewaart de gebruikte grens bij het record. |
| is_slow | Boolean, bepaald op basis van de oorspronkelijke tellerwaarden. |

Accountnamen, account-ID's en rollen zijn voor deze meting niet nodig en worden niet opgeslagen. Voor accountonderzoek kan een bevoegde root via request_id correleren met de aparte auditgegevens. Ontbrekende routes krijgen geen ruwe URL als vervanging.

Sluit API_KEY, Authorization, cookies, tokens, wachtwoorden, verbindingsstrings, request-/responsebodies, querystrings, ruwe paden, ingevulde routewaarden, e-mail, namen, adressen, IP-adressen, user agents, exceptionteksten en stacktraces uit. Gebruik een serializer en een vaste veldselectie. Een schema of regex kan de herkomst van een veld niet bewijzen; implementatietests moeten die bronselectie afzonderlijk controleren.

## Toegang en bewaartermijn

Alleen root mag performancegegevens raadplegen. De bestaande C#-authenticatie moet account en API-key als actief verifiëren. De sleutel moet de te implementeren metrics-resource met GET toestaan, of een geldige wildcard hebben. De huidige AccessRules kent deze performance-resource nog niet: de implementatietaak moet de afzonderlijke root-only regel én scopevalidatie toevoegen. Een admin of user krijgt geen toegang door alleen een wildcardscope. Geen geldige identiteit geeft 401, onvoldoende rol of scope 403. Responses krijgen Cache-Control: no-store. Geen publieke raadpleegroute of clientgestuurde bestandskeuze.

Bewaar gegevens 30 maal 24 uur vanaf timestamp. Bepaal bij het begin van een raadpleegrequest één UTC-cutoff: now_utc minus 30 dagen. Resultaten ouder dan die cutoff worden niet teruggegeven, ook als fysieke opschoning nog moet plaatsvinden. Voer fysieke opschoning bij opstart en ten minste ieder uur uit zolang het proces draait; verwijder daarbij verlopen records uit alle performancebronnen, inclusief een eventueel gedeeltelijk verlopen dagbestand. Gebruik daarvoor een veilige gecoördineerde opslagbewerking. Een gestopt proces kan niet opruimen; herstel opschoning bij de volgende start.

Deze bewaartermijn geldt voor performancegegevens, niet automatisch voor NFR-3-auditbestanden. Die hebben een afzonderlijke beheerafspraak. Iedere Docker-instantie moet eigen blijvende performance-opslag hebben; de raadpleegfunctie moet de relevante instanties samen kunnen lezen. Er wordt hier nog geen opslagimplementatie of beschikbaarheidsbewijs geclaimd.

Periodefilters from en to zijn inclusief en gebruiken expliciete ISO 8601-offsets, genormaliseerd naar UTC. Leg in de latere response zichtbaar vast wanneer een gevraagde periode door de bewaartermijn is begrensd; presenteer verwijderde historie niet als bewezen nul verkeer. Werk lege resultaten, foutieve parameters en paginering in de raadpleegtaak uit.

## Notificatiebeleid

Bij iedere gemeten is_slow=true wordt na voltooiing of afbreking één veilige operationele consolemelding uitgegeven. Er is geen afzonderlijke melding terwijl de aanvraag nog loopt zodra de teller 300 ms passeert. Ook herhaalde trage aanvragen naar hetzelfde endpoint zijn afzonderlijke gebeurtenissen. Geen bundeling, e-mail, periodieke samenvatting of herinnering voor dezelfde request. De classificatie is vast op 300 ms; een configureerbare grens is voor deze eerste versie niet afgesproken.

De melding bevat uitsluitend timestamp, vaste code slow_request, veilige instance_id, server-request_id, methode, routetemplate of null, status of null, outcome, duration_ms en threshold_ms. Zij bevat geen accountgegevens, credentials of vrije fouttekst. Zij is een lokale operationele melding, geen bewijs dat een beheerder actief is gewaarschuwd via een extern kanaal.

De huidige PrivacyConsoleLoggerProvider schrijft alleen timestamp, level, event_id en vaste code; een nieuw event wordt nu operational_event. Een willekeurige LogWarning met dynamische berichttekst levert dus nog niet de afgesproken veilige notificatie op. De vervolgstap moet een expliciete allowlist voor dit performance-event toevoegen of een afgeschermde notifier gebruiken. Vrije formatters, scopes en exceptions blijven verboden. Behoud herkenning van EventId 7401 voor access-logschrijffouten.

Meldingen en opslag mogen de oorspronkelijke API-response niet vervangen. Registreer een opslag- of notificatiefout als een veilige afzonderlijke operationele storing, zonder de aanvraag als succesvol opgeslagen of succesvol gemeld te tellen. Schrijf niet blind opnieuw wanneer een eerste schrijfpoging een onzekere uitkomst heeft. Dubbele callbacks of interne heruitvoering mogen geen dubbele performance-records of overschrijdingsmeldingen veroorzaken.

## Aansluiting op de huidige code en vervolgwerk

De huidige AccessLogMiddleware start na UseRouting en rondt duration_ms af op drie decimalen. De access-records zijn daarom geen volledige invulling van deze nieuwe meetdefinitie. Alleen bestaande auditduren opnieuw gebruiken kan routing missen en een grensbesluit onjuist afleiden uit afronding.

De performance-implementatie moet één server-owned context vóór routing introduceren en de access-logger dezelfde request_id laten gebruiken, met een veilige fallback wanneer alleen NFR-3 is ingeschakeld. Bewaar de definitie en betekenis van bestaande auditrecords; wijzig niet stil het schema of bestaande auditresponses. De refactor vraagt regressietests voor NFR-3, met name eenmaal loggen, uiteindelijke status, afbrekingen en geheimenwering.

Minimaal te controleren bij implementatie:

1. Tellerwaarden die onder, exact op en net boven 300 ms vallen; notificatiebesluit voor afronding.
2. Inclusieve from/to-grenzen, offsets en 30-dagen-cutoff met een beheersbare klok.
3. Geslaagde aanvraag, 401, 403, 404, 5xx en afbreking vóór en na headers.
4. API-health, readiness, audits en performance-raadpleging: elk één meting; Swagger uitgesloten; geen recursie.
5. Root met passende scope krijgt toegang; admin/user, ontbrekende sleutel en root zonder scope worden geweigerd.
6. Eén record en zo nodig één melding per externe aanvraag, ook bij routeheruitvoering en gelijktijdige requests.
7. Geen secrets of PII via record, console-event, foutpad of formatter.
8. Opslag-/meldingsfouten blijven zichtbaar en veranderen geen al uitgevoerde businessactie.
9. Verlopen performancegegevens worden niet teruggegeven en worden bij onderhoud verwijderd zonder NFR-3-auditbestanden te wijzigen.

Dit is een definitiecontrole, geen rapport van reeds uitgevoerde performance- of notificatietests. #102 bevat alleen documentatie; runtimewerk volgt onder de hoofdkaart. De eerder afgesproken pilotgrens van p95 maximaal 2 seconden is een aparte belastingsproef en vervangt deze individuele 300-ms-meldingsgrens niet.

## Bronnen

Geraadpleegd op 15 december 2026:

- GitHub [#101](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/101) en [#102](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/102).
- Lokale codebasis 37db480: Program.cs, AccessLogMiddleware.cs en PrivacyConsoleLoggerProvider.cs; [NFR 3.1](NFR-3.1-access-logformaat.md) en [NFR 3.2](NFR-3.2-dagelijkse-access-logs.md).
- [Microsoft TimeProvider.GetTimestamp](https://learn.microsoft.com/en-us/dotnet/api/system.timeprovider.gettimestamp?view=net-10.0), hoge-resolutieteller.
- [Microsoft ASP.NET Core middleware](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/middleware/?view=aspnetcore-10.0), volgorde en afhandeling van de pijplijn.
