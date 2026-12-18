
# NFR-4 – Resource Protection

**Datum:** 15-12-2026
**Hoofdissue:** #93
**Subissues:** #94, #95, #96
**Branch:** nfr-4-resource-protection

## 1. Doel

Het doel van NFR-4 is het beschermen van de CargoHub API
tegen overmatige aantallen requests en overbelasting
van de beschikbare serverresources.

Hiervoor is rate limiting geïmplementeerd binnen
de bestaande C# API.

## 2. Ontwerp (#94)

Voor de implementatie is gekozen voor het Fixed
Window-algoritme.

Dit algoritme beperkt het aantal requests binnen een
vast tijdvenster. Na afloop van het tijdvenster wordt
nieuwe requestcapaciteit beschikbaar gesteld.

Er wordt gebruikgemaakt van de ingebouwde rate-limiting-
functionaliteit van ASP.NET Core en .NET 10.

Het ontwerp is gedeeld met Jeffrey, verantwoordelijk
voor FR-5. Hij heeft aangegeven rekening te houden
met het voorgestelde ontwerp.

## 3. Implementatie (#95)

### 3.1 Gewijzigde bestanden

| Bestand | Wijziging |
|---|---|
| api-csharp/Configuration/ResourceProtectionExtensions.cs | Rate-limitingfunctionaliteit toegevoegd. |
| api-csharp/Program.cs | Rate limiting geïntegreerd in de requestverwerking. |
| api-csharp/appsettings.json | Centrale configuratie toegevoegd. |

Er zijn geen aanvullende NuGet-packages of
databasemigraties nodig voor deze implementatie.

### 3.2 Configuratie

De standaardinstellingen zijn centraal opgenomen
in appsettings.json.

```json
{
    "RateLimiting": {
        "PermitLimit": 100,
        "WindowSeconds": 60,
        "IngressPermitLimit": 3000,
        "IngressWindowSeconds": 60
    }
}
```

De instellingen worden bij het starten van de
applicatie ingelezen.

De standaardwaarden kunnen worden aangepast zonder
het rate-limitingalgoritme te wijzigen.

### 3.3 Rate limiting per API-key

Iedere geldig geauthenticeerde API-key beschikt
over een afzonderlijk requestbudget.

De standaardlimiet bedraagt 100 requests per
60 seconden.

De bestaande api_key_id claim vanuit FR-2 wordt
gebruikt voor het identificeren van de requestteller.

De originele API-key wordt niet gebruikt als
identiteit van de teller.

### 3.4 Globale ingress protection

Naast de individuele limiet is een aanvullende
globale beschermingslimiet geïmplementeerd.

Deze bedraagt standaard 3000 requests per
60 seconden per API-container.

Deze bescherming wordt vóór authenticatie toegepast,
zodat ook requests met ontbrekende of ongeldige
API-keys worden beperkt.

De waarde van 3000 is een voorlopige ontwerpkeuze
en is niet gebaseerd op een capaciteitsmeting
van de productieserver.

### 3.5 Overschrijding van de limiet

Wanneer onvoldoende requestcapaciteit beschikbaar is,
wordt HTTP 429 Too Many Requests teruggegeven.

Waar beschikbaar wordt de Retry-After header
toegevoegd om de wachttijd aan te geven.

Overtollige requests worden niet in een wachtrij
geplaatst.

### 3.6 Bestaande beveiliging

De bestaande authenticatie en RBAC-autorisatie
blijven onderdeel van de requestverwerking.

Rate limiting vervangt deze beveiligingsmechanismen niet.

De bestaande GDPR-implementatie is niet aangepast
voor NFR-4.

## 4. Testen (#96)

### 4.1 Testbestand

api-csharp/Tests/Integration/ResourceProtectionTests.cs

De tests maken gebruik van de bestaande
integratietestomgeving met PostgreSQL en xUnit.

Er worden kleinere configureerbare limieten gebruikt
om grensgevallen reproduceerbaar te kunnen testen.

### 4.2 Testscenario's

| Testscenario | Resultaat |
|---|---|
| Requests onder, op en boven de limiet | Geslaagd |
| Automatisch herstel van requestcapaciteit | Geslaagd |
| Gelijktijdige requests | Geslaagd |
| Afzonderlijke tellers per API-key | Geslaagd |
| Ongeldige en ontbrekende API-keys | Geslaagd |
| Gedeeld budget en uitzondering voor healthchecks | Geslaagd |

### 4.3 Resultaten specifieke NFR-4-tests

Testdatum: 15-12-2026

- Totaal: 6
- Geslaagd: 6
- Gefaald: 0
- Overgeslagen: 0
- Testduur: 31,3 seconden
- Succespercentage: 100%

De build van CargoHub.sln is eveneens geslaagd.

### 4.4 Volledige regressietests

Naast de specifieke NFR-4-tests is de volledige
CargoHub-testsuite uitgevoerd.

| Onderdeel | Aantal |
|---|---:|
| Totaal | 634 |
| Geslaagd | 631 |
| Gefaald | 3 |
| Overgeslagen | 0 |

De volgende bestaande tests zijn gefaald:

- AccountPiiCommitTests:
  verwacht aantal 1, daadwerkelijk aantal 2.

- PiiDatabaseProtectionTests:
  verwacht aantal constraints 31,
  daadwerkelijk aantal 32.

- AuditSystemTests:
  HTTP-client timeout van 10 seconden.

De oorzaak van deze regressiefouten is nog niet
definitief vastgesteld.

De fouten moeten worden beoordeeld voordat de
pull request definitief wordt gemerged.

De bestaande tests zijn niet aangepast om
deze fouten te verbergen.

## 5. Acceptatiecriteria

| Acceptatiecriterium | Status |
|---|---|
| Gedocumenteerd rate-limitingalgoritme | Behaald |
| Requests binnen de limiet toegestaan | Behaald |
| HTTP 429 bij overschrijding | Behaald |
| Configureerbare limiet en tijdvenster | Behaald |
| Automatisch herstel van capaciteit | Behaald |
| Correcte verwerking van gelijktijdige requests | Behaald in specifieke tests |
| Afzonderlijke tellers per API-key | Behaald |
| Gedrag reproduceerbaar getest | Behaald |
| Volledige regressietests zonder fouten | Nog niet behaald |

## 6. Afhankelijkheden en beperkingen

### 6.1 FR-2

De bestaande API-key-identiteit wordt hergebruikt
vanuit het authenticatiesysteem.

### 6.2 FR-5

Het ontwerp is afgestemd met de verantwoordelijke
voor FR-5.

De instellingen worden momenteel centraal beheerd
via applicatieconfiguratie.

Het aanpassen van deze instellingen via
beheerendpoints en het direct toepassen van gewijzigde
instellingen vallen onder de verdere integratie met FR-5.

### 6.3 Blue/Green-deployment

De requesttellers worden in het geheugen van de
API-container bijgehouden.

De tellers worden niet gedeeld tussen de Blue-
en Green-container en kunnen bij een herstart
of deployment opnieuw beginnen.

### 6.4 Fixed Window

Rond de overgang tussen twee tijdvensters kan
tijdelijk een hogere requestpiek ontstaan.

Dit is een bekende beperking van het algoritme.

### 6.5 Globale ingress protection

Wanneer het globale budget is uitgeput, kunnen
ook legitieme gebruikers tijdelijk HTTP 429 ontvangen.

De gekozen standaardlimieten moeten worden afgestemd
op het verwachte gebruik en de beschikbare
servercapaciteit.

### 6.6 Productieomgeving

De implementatie is lokaal getest.

De werking op de centrale VPS is nog niet
afzonderlijk gevalideerd.

## 7. Conclusie

De resource-protectionfunctionaliteit is
geïmplementeerd binnen de bestaande C# API.

Het Fixed Window-algoritme beperkt requests per
API-key en biedt aanvullende globale bescherming
tegen overmatige inkomende requests.

Alle zes specifieke NFR-4-integratietests zijn
succesvol uitgevoerd.

De implementatie is gereed voor code review.
De openstaande regressiefouten, definitieve
teamafstemming en aansluiting op FR-5 moeten
nog worden beoordeeld.
