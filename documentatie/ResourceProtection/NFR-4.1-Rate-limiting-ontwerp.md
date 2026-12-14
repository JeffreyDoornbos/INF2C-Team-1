
# NFR-4.1 – Algoritme en limietgedrag kiezen

**Datum:** 14-12-2026

## 1. Doel

Het doel van NFR-4 is om de CargoHub API te beschermen
tegen een te groot aantal requests binnen een bepaalde
periode.

Een groot aantal requests kan leiden tot overbelasting
van de server, een verhoogde databasebelasting en langere
responstijden voor andere gebruikers.

Door rate limiting toe te passen wordt het aantal requests
dat een gebruiker met een API-key kan uitvoeren beperkt.

## 2. Bestaande situatie

De CargoHub API is ontwikkeld met ASP.NET Core en maakt
gebruik van PostgreSQL.

De API beschikt al over Role-Based Access Control (RBAC)
en authenticatie met API-keys vanuit FR-2.

In ApiKeyAuthenticationHandler.cs wordt na succesvolle
authenticatie de identiteit van de API-key beschikbaar
gemaakt via de claim api_key_id.

Deze bestaande claim kan worden hergebruikt voor het
identificeren van afzonderlijke requesttellers.

Hierdoor hoeven geen nieuwe API-keys, accounts of
authenticatiemechanismen te worden ontwikkeld.

## 3. Onderzochte algoritmes

| Algoritme | Werking | Voordeel | Nadeel |
|---|---|---|---|
| Fixed Window | Beperkt requests binnen een vast tijdvenster. | Eenvoudig en voorspelbaar. | Pieken rond de grens van twee tijdvensters. |
| Sliding Window | Verdeelt een voortschrijdend tijdvenster in segmenten. | Gelijkmatigere verdeling van requests. | Meer configuratie nodig. |
| Token Bucket | Requests gebruiken tokens die periodiek worden aangevuld. | Ondersteunt gecontroleerde piekbelasting. | Meer instellingen nodig. |
| Concurrency Limiter | Beperkt het aantal gelijktijdig actieve requests. | Beschermt tegen gelijktijdige belasting. | Beperkt niet rechtstreeks het totale aantal requests per minuut. |

## 4. Voorgesteld algoritme

Voor CargoHub wordt het Fixed Window-algoritme voorgesteld.

Binnen een vast tijdvenster mag een API-key een maximaal
aantal requests uitvoeren.

Wanneer de limiet bereikt is, worden aanvullende requests
geweigerd totdat een nieuw tijdvenster begint.

ASP.NET Core bevat ingebouwde ondersteuning voor dit
algoritme via System.Threading.RateLimiting en
Microsoft.AspNetCore.RateLimiting.

Hierdoor hoeft het algoritme niet handmatig te worden
geprogrammeerd en kan gebruikgemaakt worden van bestaande
thread-safe functionaliteit.

Fixed Window is gekozen vanwege de eenvoudige configuratie,
voorspelbare werking en reproduceerbaarheid van tests.

## 5. Voorgestelde standaardinstellingen

| Instelling | Waarde |
|---|---|
| Algoritme | Fixed Window |
| Standaardlimiet | 100 requests |
| Tijdvenster | 60 seconden |
| Configuratiescope | Globaal |
| Requestteller | Per geldige API-key |
| Wachtrij | 0 requests |
| Overschrijding | HTTP 429 |
| Herstel capaciteit | Automatisch |
| Root, admin en user | Dezelfde standaardlimiet |


## 6. Globale configuratie en afzonderlijke tellers

De standaardlimiet en het tijdvenster worden centraal
beheerd en gelden voor alle geldige API-keys.

Iedere geldige API-key krijgt echter een afzonderlijke
requestteller.

Wanneer API-key A de limiet bereikt, kan API-key B
requests blijven uitvoeren binnen de eigen limiet.

Een afzonderlijke teller voorkomt dat één API-key direct
het volledige requestbudget van andere gebruikers verbruikt.

De limiter gebruikt uitsluitend het geauthenticeerde
api_key_id als identiteit.

De originele API-key wordt niet opgeslagen in de
requestteller en wordt niet opgenomen in logs.

Een account met meerdere geldige API-keys heeft meerdere
afzonderlijke requestbudgetten. Dit is een gevolg van
de gekozen tellerscope.

## 7. Requestgedrag

Alle requests naar beveiligde C# API-endpoints tellen mee
binnen hetzelfde budget van de betreffende API-key.

Dit geldt voor lees- en schrijfacties, ongeacht de
resource of HTTP-methode.

Ook requests die na succesvolle authenticatie worden
geweigerd wegens onvoldoende rechten, tellen mee.

Bij een limiet van 100 requests per 60 seconden geldt:

- Request 1 tot en met 99: toegestaan door de limiter.
- Request 100: toegestaan door de limiter.
- Request 101: HTTP 429 Too Many Requests.
- Na het tijdvenster: nieuwe requestcapaciteit beschikbaar.

Een toegestane request moet daarnaast nog voldoen aan
de bestaande autorisatie- en validatieregels.

Overtollige requests worden niet in een wachtrij geplaatst.

Waar mogelijk bevat een HTTP 429-response een Retry-After
header met de resterende wachttijd in seconden.

## 8. Ongeldige en ontbrekende API-keys

Requests zonder geldige API-key krijgen normaal gesproken
HTTP 401 Unauthorized vanuit de bestaande authenticatie.

Ongeldige API-keys mogen niet leiden tot het aanmaken
van onbeperkte afzonderlijke requesttellers.

Daarom wordt aanvullende bescherming vóór authenticatie
voorgesteld, bijvoorbeeld een afzonderlijke globale
toegangslimiet voor inkomende beveiligde API-requests.

Hiermee kan ook de belasting van de database tijdens
API-key-authenticatie worden beperkt.

Bij overschrijding van deze aanvullende limiet kan HTTP
429 worden teruggegeven voordat authenticatie plaatsvindt.

De waarde en scope van deze aanvullende limiet moeten
met het team worden afgestemd.

## 9. Uitzonderingen

De volgende publieke endpoints worden voorgesteld als
uitzondering op de API-key-limiter:

- Publieke health-endpoints.
- Database readiness-endpoint.
- Publieke API-versie-informatie.
- Swagger-documentatie en interfacebestanden.

Deze uitzonderingen voorkomen dat monitoring en
deploymentcontroles afhankelijk worden van een API-key.

Requests die vanuit Swagger naar beveiligde
bedrijfsendpoints worden uitgevoerd, tellen wel mee.

De uitzonderingen betekenen dat deze publieke endpoints
niet door de voorgestelde API-key-limiter worden beschermd.

De bestaande Python API valt buiten de voorgestelde scope
van deze C#-implementatie.

## 10. Gelijktijdige requests en piekbelasting

De rate limiter moet gelijktijdige requests op een
thread-safe manier verwerken.

Bij meerdere gelijktijdige requests mag het aantal
toegestane requests de beschikbare capaciteit niet
overschrijden binnen hetzelfde tijdvenster.

Fixed Window kan wel leiden tot een tijdelijke piek
rond de overgang tussen twee tijdvensters.

Bij een limiet van 100 requests kunnen vlak voor het
einde van het eerste tijdvenster 100 requests worden
toegestaan en direct daarna opnieuw 100 requests.

Dit is een bekende beperking van het gekozen algoritme.

De acceptatie van dit piekgedrag wordt afgestemd met
het team.

## 11. Blue/Green-deployment

De CargoHub C# API wordt uitgerold met een
Blue/Green-deploymentstrategie.

De bestaande Nginx-configuratie stuurt requests door naar
één actieve API-container.

De standaard rate limiter bewaart tellers in het
werkgeheugen van de applicatie.

Bij het opnieuw starten van de applicatie of het wisselen
van de actieve container kunnen de tellers opnieuw beginnen.

De tellers worden niet automatisch gedeeld tussen
de Blue- en Green-container.

Voor de eerste implementatie wordt voorgesteld deze
beperking te accepteren en te documenteren.

Wanneer gedeelde en persistente tellers vereist zijn,
moet een aanvullende centrale oplossing worden onderzocht.

## 12. Afhankelijkheden

### FR-2 – Role-Based Access Control

De bestaande api_key_id claim wordt hergebruikt om een
geldige API-key te identificeren.

De huidige authenticatie- en autorisatieregels blijven
behouden.

### FR-5.1 – Configuratiemodel en beheerrechten

De configuratie van de rate limiter wordt afgestemd met
de verantwoordelijke voor FR-5.

Hierbij worden afspraken gemaakt over:

- Het centrale configuratiemodel.
- De standaardlimiet en het tijdvenster.
- Welke rollen configuratie mogen aanpassen.
- Validatie van configuratiewaarden.
- Wanneer gewijzigde instellingen actief worden.
- Gedrag van bestaande tellers na een configuratiewijziging.

NFR-4 is verantwoordelijk voor het toepassen van de limiet.
FR-5 is verantwoordelijk voor het beheer van de configuratie.

## 13. Voorgestelde tests

| Test | Verwacht resultaat |
|---|---|
| Onder de limiet | Request wordt doorgelaten. |
| Exact op de limiet | Laatste beschikbare request wordt doorgelaten. |
| Boven de limiet | HTTP 429 wordt teruggegeven. |
| Nieuw tijdvenster | Requests worden opnieuw toegestaan. |
| Verschillende API-keys | Afzonderlijke requesttellers. |
| Gelijktijdige requests | Beschikbare capaciteit wordt niet overschreden. |
| Ongeldige API-key | HTTP 401 onder de aanvullende beschermingslimiet. |
| Overschrijding aanvullende limiet | HTTP 429. |
| Gewijzigde configuratie | Limiet volgt de afgesproken configuratieregels. |
| Health-endpoint | Blijft onafhankelijk van het API-key-budget. |
| Onvoldoende rechten | Bestaande HTTP 403-afhandeling blijft behouden zolang er capaciteit is. |
| Privacy | Originele API-keys worden niet opgeslagen in tellers of logs. |

De tests gebruiken korte tijdvensters of gecontroleerde
tijd waar dit door de implementatie wordt ondersteund.

## 14. Conclusie

Fixed Window wordt voorgesteld als eerste oplossing
voor resource protection binnen de CargoHub API.

Het algoritme biedt een eenvoudige en reproduceerbare
manier om het aantal requests te beperken.

Door gebruik te maken van de bestaande API-key-identiteit
en ingebouwde ASP.NET Core-functionaliteit kan de oplossing
worden geïntegreerd zonder het bestaande authenticatie-
of GDPR-systeem opnieuw te ontwikkelen.

Na teamafstemming wordt het ontwerp definitief gemaakt
en kan de implementatie van NFR-4.2 starten.
