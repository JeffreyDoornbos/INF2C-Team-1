# NFR 3.1 Formaat en inhoud van access logs

Issue [#73](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/73), onderdeel van [NFR-3 #72](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/72). Versie 1.0.

## Doel en afbakening

Met een access-log moet een beheerder kunnen zien wanneer een API-aanvraag plaatsvond, welk endpoint is aangesproken, welk geverifieerd account en welke rollen bekend waren, en hoe de aanvraag eindigde. Het formaat gebruikt vaste velden en gebeurtenisnamen. Het bevat geen API-sleutels, tokens, bodies of onnodige persoonsgegevens.

Deze subtaak definieert het contract, het [JSON-schema](access-logs/access-log.schema.json) en de [voorbeeldrecords](access-logs/access-log.examples.jsonl). Het schrijven van dagelijkse bestanden hoort bij #74, de implementatie van geheimenwering bij #75, het audit-endpoint bij #76 en autorisatie/integratietests bij #77. De runtime-implementatie staat beschreven in [NFR 3.2](NFR-3.2-dagelijkse-access-logs.md).

De codebasis van #73 had geen authenticatie-/autorisatiemiddleware of gestructureerde access-logger. #74 voegt de logger toe; authenticatie blijft een afzonderlijke taak. De twee bestaande transferberichten zijn applicatielogs, geen access-records. Daarom verzinnen we geen account-ID of rol. Tot betrouwbare authenticatie beschikbaar is, worden die velden `account_id: -1` en `roles: ["undefined"]`.

## Verwerkte ophelderingen van de docent

Bron: `CargoHub-vragen-en-antwoorden (2).docx`, onderdelen NFR 2, NFR 3 en FR 2. De ingevulde antwoorden zijn als projectafspraken verwerkt.

- Zonder geldige API-key wordt de aanvraag wel gelogd, met numerieke `account_id: -1`.
- Voor een onbekende rol noemen de notities zowel “null response” als expliciet de string “undefined”. Dit contract kiest de expliciete string: `roles: ["undefined"]`. De lijstvorm blijft een ontwerpkeuze om meerdere geverifieerde rollen te ondersteunen.
- Alleen root mag de audits raadplegen. Dit verleent root geen extra rechten op gewone gebruikers; de afzonderlijke FR 2-afspraak dat admins users beheren blijft bestaan.
- De HTTP-methode hoort zowel bij NFR 2 als NFR 3. Methode en statuscode waren al opgenomen; het antwoord bevestigt expliciet de methode en spreekt de statuscode niet tegen.
- Logs worden dagelijks gebatcht. “Doen alsof het niet te verwijderen is” wordt binnen de opdracht uitgewerkt als geen wijzig-/verwijderfunctie voor logs aanbieden. Dat is een ontwerpinterpretatie, geen bewijs van technisch onveranderbare opslag; bescherming op opslag-/OS-niveau moet bij #74 worden uitgewerkt.

Er is geen aantal bewaardagen afgesproken. Ook de fysieke opslagbescherming en exacte rolclaim moeten nog worden uitgewerkt bij #74/#77 door de betreffende ontwikkelaar en bij review met het team worden bevestigd. NFR 2 noemt UTC en inclusieve from/to-grenzen; neem die over wanneer de auditfilters worden uitgewerkt en leg die endpointkeuze expliciet vast bij #76. De grens van langer dan 300 ms hoort bij performance-monitoring, niet bij het selecteren van access-records: ook snelle aanvragen worden gelogd.

## Opslagvorm

Eén volledig JSON-object per afgesloten aanvraag, op één fysieke regel, UTF-8 zonder BOM. Dit is JSON Lines / NDJSON, zonder arraywrapper, lege regels of meerregelige pretty-print. Iedere regel eindigt met een newline. De velden gebruiken snake_case. De volgorde in onderstaande voorbeelden wordt aanbevolen voor leesbaarheid; JSON-objectvolgorde is inhoudelijk niet van belang.

De docent noemt dagelijkse batching. Issue #74 schrijft als bestandsnaam voor `access-dd-mm-yyyy.log`. De datum komt uit de UTC-timestamp van het record. Een aanvraag die voor middernacht begint en erna eindigt, komt in het bestand van de einddatum. Map, Docker-volumes, gelijktijdige schrijftoegang en rotatie zijn uitgewerkt in [NFR 3.2](NFR-3.2-dagelijkse-access-logs.md). Bewaartermijn blijft open; dit document kiest geen onbevestigde productie-bewaartermijn.

## Velden

Alle onderstaande velden zijn verplicht, ook wanneer een veld de afgesproken sentinel of `null` bevat. Andere velden zijn in schema 1.0 niet toegestaan.

| JSON-veld | Type | Betekenis en bron |
|---|---|---|
| `schema_version` | string | Altijd `"1.0"`; hiermee kan een latere lezer het juiste contract kiezen. |
| `timestamp` | string | UTC-tijd waarop de aanvraag eindigt of wordt afgebroken. Formaat exact `yyyy-MM-ddTHH:mm:ss.fffZ`, bijvoorbeeld `2026-12-06T14:15:16.123Z`. Geen lokale servertijd. |
| `request_id` | string | Servergegenereerde correlatie-ID, bijvoorbeeld `HttpContext.TraceIdentifier`. Maximaal 128 tekens; alleen letters, cijfers, punt, underscore, dubbele punt en koppelteken. Genereer een nieuwe server-ID wanneer de interne waarde niet aan dit formaat voldoet. |
| `http_method` | string | Hoofdletters: GET, POST, PUT, DELETE, PATCH, HEAD, OPTIONS, CONNECT of TRACE. Een andere methode wordt `OTHER`, niet de ruwe clientwaarde. |
| `endpoint` | string of null | De geselecteerde server-routetemplate, maximaal 256 tekens, met één leidende slash. Voorbeeld `/api/v1/transfers/{id:int}/commit`. Onbekend/niet geselecteerd endpoint: `null`. Nooit de ruwe URL, querystring of ingevulde routewaarden. |
| `account_id` | string of integer -1 | Stabiele, interne account-ID uit geverifieerde authenticatie; maximaal 64 tekens. Toegestane tekens zijn letters, cijfers, punt, underscore, dubbele punt en koppelteken. Getal-ID's worden als string geschreven. Onbekend/niet geverifieerd: het getal `-1`, conform de docent. Bekende ID’s blijven strings; de negatieve numerieke sentinel is gereserveerd. Geen API-key, token, appnaam of e-mailadres gebruiken als vervanging. |
| `roles` | array van strings | De geverifieerde rol of rollen bij deze aanvraag. Unieke canonieke namen, maximaal 16 rollen van elk maximaal 64 tekens. Rollen beginnen met een letter en gebruiken verder letters, cijfers, punt, underscore, dubbele punt of koppelteken. Schrijver sorteert ordinal voor reproduceerbare regels. Onbekend: `["undefined"]`. Deze sentinel is geen autorisatierol en wordt nooit gecombineerd met echte rollen. |
| `status_code` | integer of null | Definitieve HTTP-status 200–599. Bij een afgebroken aanvraag zonder gestarte response: `null`. Bij afbreken nadat headers verstuurd zijn: de werkelijk verstuurde status. Geen verzonnen 499 en geen status 200 alleen omdat dat de initiële contextwaarde was. |
| `event` | string | Eén van de vijf gebeurtenissen in de volgende tabel. |
| `duration_ms` | number | Werkelijk verstreken verwerkingstijd met een monotone timer, afgerond op drie decimalen. Eindigt bij afronding of afbreken. Niet-negatief en eindig; geen tekst, NaN of Infinity. |

`roles` is bewust een lijst: daarmee vertegenwoordigt het minimale begrip **rol** zowel één als meerdere geverifieerde rollen, zonder willekeurig één primaire rol te kiezen. De namen in de voorbeelden zijn fictief; dit contract introduceert geen autorisatiemodel of nieuwe gebruikersrechten. Canonieke namen en de koppeling met claims worden samen met authenticatie aangesloten.

Bij `account_id: -1` is `roles` exact `["undefined"]`. Een bekend account zonder bekende rol krijgt eveneens `["undefined"]`. Een lege rollenlijst is niet geldig. Een account-ID en rol worden niet uit een vrij opgegeven header, routeparameter, requestbody of mislukte sleutel afgeleid. Alleen intern geverifieerde identiteit is een bron. Als daarvoor nog geen betrouwbare ID bestaat, wordt de account-ID -1.

## Gebeurtenissen en beslisvolgorde

Binnen het afgesproken bereik komt precies één eindrecord per externe aanvraag. De volgende volgorde voorkomt dat bijvoorbeeld een clientafbreking ook nog als gewone 200 wordt geschreven.

| Prioriteit | Gebeurtenis | Wanneer en status |
|---|---|---|
| 1 | `request_aborted` | Transport/cancellation breekt de aanvraag af voordat de response volledig is afgerond. Status is null vóór headers of de reeds verstuurde status erna. |
| 2 | `authentication_failed` | Afgesloten aanvraag met HTTP 401. Account onbekend, dus account_id -1 en roles ["undefined"]. Dit registreert de status, niet het gebruikte credential of de precieze afwijsreden. |
| 3 | `authorization_denied` | Afgesloten aanvraag met HTTP 403. Een geverifieerd account mag vermeld worden wanneer bekend; anders -1 en ["undefined"]. |
| 4 | `request_failed` | Afgesloten aanvraag met HTTP 500–599, inclusief bijvoorbeeld een 503. Het access-record bevat geen exceptionbericht of stacktrace. |
| 5 | `request_completed` | Overige afgesloten aanvragen met HTTP 200–499, behalve 401 en 403. Dus ook invoerfouten, ontbrekende resources, niet-ondersteunde methodes en voorraadconflicten. |

Voorbeelden: een geslaagde GET is `request_completed`/200, een aangemaakte transfer `request_completed`/201, een voorraadtekort `request_completed`/409, en een interne fout `request_failed`/500. `request_completed` betekent hier dat de aanvraag normaal is afgesloten; het is geen bewijs dat een mutatie inhoudelijk gelukt is. De status en de functionele tests bepalen dat onderscheid.

Een clientafbreking tijdens een al gestarte 200-response blijft `request_aborted`/200; daardoor wordt een deels verzonden body niet als een succesvol afgeronde aanvraag voorgesteld. Een serverfout nadat headers al verzonden zijn, wordt door #74 als afgebroken/onvolledig antwoord behandeld met de echte verzonden status. Wanneer de foutafhandeling vóór headers een volledige 500 kan sturen, wordt dat `request_failed`/500. De middlewarevolgorde moet dit uiteindelijke resultaat waarnemen.

Een exception-handler, autorisatiemiddleware en access-logger mogen niet elk een extra access-record voor dezelfde aanvraag schrijven. Interne foutafhandeling of routeheruitvoering is geen nieuwe externe aanvraag. Interne applicatieberichten blijven een andere logcategorie en mogen via de server-request_id correleren.

## Welke toegang valt binnen het bereik

Dit betreft aanvragen die de ASP.NET Core-pijplijn bereiken. Protocol- of transportfouten die de server daarvoor al afwijst, horen bij operationele serverlogging en kunnen geen applicatie-accessrecord krijgen.

Log alle aanvragen die gericht zijn op `/api/v{positief versienummer}` en de onderliggende paden, inclusief:

- Lees- en schrijfacties voor magazijnen, locaties, artikelen, voorraad, klanten, orders, zendingen en transfers.
- Transfercommit en een later audit-endpoint onder hetzelfde API-prefix; ook geweigerde toegang daartoe.
- De publieke API-informatie- en liveness-route, bijvoorbeeld `/api/v2` en `/api/v2/health`.
- Niet-bestaande API-routes en niet-ondersteunde methodes binnen dit prefix. Het endpoint wordt null als geen echte routetemplate is geselecteerd.
- Fouten, inclusief 400, 401, 403, 404, 405, 409, 429 en 5xx, en afgebroken requests binnen dit bereik.

Neem de geconfigureerde versie uit de geselecteerde route over. Hardcode niet uitsluitend v1: de huidige applicatie gebruikt `Api:Version` en een routingconventie. De slash wordt alleen voor de logtemplate genormaliseerd; het logcontract verandert de API-routing niet.

Swagger, statische bestanden en `/health/ready` vallen buiten het API-prefix en dus buiten deze NFR-3-accessstroom. Zij kunnen afzonderlijke operationele logging hebben. Prefixbepaling mag de binnenkomende path bekijken om de scope te kiezen, maar bewaart dat ruwe pad niet. Als routing geen endpoint selecteert, blijft `endpoint` null; het ongeldige pad wordt niet alsnog als fallback gelogd.

## Voorbeelden

Voorbeeld met geverifieerd account en één rol:

```json
{"schema_version":"1.0","timestamp":"2026-12-06T14:15:16.123Z","request_id":"access-example-02","http_method":"GET","endpoint":"/api/v1/warehouses","account_id":"acct-0001","roles":["warehouse_reader"],"status_code":200,"event":"request_completed","duration_ms":12.375}
```

Voorbeeld van een afgewezen identiteit:

```json
{"schema_version":"1.0","timestamp":"2026-12-06T14:15:16.123Z","request_id":"access-example-04","http_method":"GET","endpoint":"/api/v1/orders","account_id":-1,"roles":["undefined"],"status_code":401,"event":"authentication_failed","duration_ms":1.014}
```

De [JSON Lines-voorbeelden](access-logs/access-log.examples.jsonl) bevatten daarnaast meerdere rollen, 201, 400, 403, 404, 405, 500, 503, v2-health, een onbekend endpoint en afbreking vóór en na headers. Alle voorbeelden zijn fictief en beschrijven het contract; het zijn geen uit de huidige applicatie opgenomen access-logs.

## Wat niet wordt gelogd

API_KEY en Authorization-headers, cookies, tokens, wachtwoorden en verbindingsstrings zijn uitgesloten, ook gehasht of gedeeltelijk zichtbaar. Request- en responsebodies, querystrings, ruwe paths, ingevulde routewaarden, e-mailadressen, namen, IP-adressen, user agents, exceptionberichten en stacktraces worden niet toegevoegd aan dit formaat. De noodzakelijke interne account-ID is het enige accountkenmerk naast de geverifieerde rollen.

Gebruik een JSON-serializer, geen stringinterpolatie van requests. Onbekende clientwaarden worden niet stilzwijgend als extra velden toegevoegd. Het schema weigert extra properties, ongeoorloofde controletekens in de begrensde tekstvelden en ongeldige event/status-combinaties.

Een schema kan niet aantonen dat een tekst uit de juiste bron komt. Een API-key kan bijvoorbeeld qua tekens op een account-ID lijken. #74 en #75 moeten daarom ook de bron en selectie controleren, met tests waarin geheimen in headers, query, pad en body staan. Alleen een regex of schema-check is geen bewijs van geheimenwering.

## Consistentie en vervolgimplementatie

Het [JSON-schema](access-logs/access-log.schema.json) is Draft 2020-12. Voor een volledige validatie moet de validator ook `format: date-time` controleren. De parser moet strikte JSON gebruiken: geen dubbele propertynamen, NaN of Infinity. Ordinale sortering van de rollen, afronding van de duur, bestandsdatum en herkomst van de waarden zijn aanvullende schrijversregels; de schema-check toetst niet alle implementatieregels.

Wijzigingen aan veldnamen, typen of eventbetekenissen krijgen een nieuwe schema_version en een bijgewerkt schema. Voor schema 1.0 worden geen nieuwe properties stilzwijgend toegevoegd. Het audit-endpoint uit #76 moet dezelfde versie en betekenis lezen; uitsluitend het rootaccount mag `/access/audits` gebruiken, conform de docent. Klanten krijgen geen toegang. #76 en #77 moeten dit server-side afdwingen en testen; onbekende identiteit hoort 401 te krijgen en een geverifieerd account zonder rootrechten 403. De precieze claimnaam en authenticatiekoppeling blijven implementatiewerk.

Controlepunten voor #74 en #75:

1. Eén record per externe aanvraag, ook bij fouten en interne heruitvoering.
2. Logger observeert de uiteindelijke status na routing en authenticatie/autorisatie; hij meet de hele afgesproken verwerking en afbrekingen.
3. Account en rollen komen alleen uit geverifieerde identiteit; tot die beschikbaar is -1 en ["undefined"].
4. Geselecteerde routetemplate in plaats van Request.Path of query. Geen ongefilterde headers/bodies loggen.
5. Serializer schrijft één geldige UTF-8 JSON-regel zonder verlies of verweving bij gelijktijdige aanvragen; afhandeling daarvan hoort bij #74.
6. Dagbestand volgt UTC-einddatum, inclusief een request over middernacht. Geen bestandsnaam uit clientinvoer.
7. Geen duplicate access-records bij HTTP-retries als interne heruitvoering; echte nieuwe clientrequests krijgen wel hun eigen server-request_id en record.

## Controlebewijs en acceptatie

Het schema en de voorbeeldregels zijn afzonderlijk gevalideerd. Zie [formaatvalidatie](access-logs/formaatvalidatie.json) voor de validatorversie, hashes, gecontroleerde voorbeelden en afgewezen negatieve varianten. Dit is uitsluitend controle van het ontwerp en de voorbeelden; het is geen middleware-, HTTP-, authenticatie- of schrijversintegratietest.

Acceptatiecriterium #73: **het logformaat is gedocumenteerd en consistent**. De velddefinities, identiteits-/rollenregels, event/status-koppeling, versie en opslagvorm zijn vastgelegd, met machineleesbaar schema en voorbeelden. Het document is klaar voor teamreview; #72 en de implementatiesubtaken zijn daarmee nog niet afgerond.

Bronnen, geraadpleegd op 6 december 2026:

- Docentophelderingen: `CargoHub-vragen-en-antwoorden (2).docx ; NFR 2, NFR 3 en FR 2.
- [Issue #73](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/73) en [hoofdtaak #72](https://github.com/JeffreyDoornbos/INF2C-Team-1/issues/72).
- `api-csharp/Program.cs`, `Routing/ApiVersionRouteConvention.cs` en `Services/TransferService.cs`, bronbasis c7a7e76.
- [JSON Schema conditionele validatie](https://json-schema.org/understanding-json-schema/reference/conditionals).
