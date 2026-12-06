# NFR-5 – GDPR en bescherming van persoonsgegevens

**Datum:** 6 december 2026  
**Branch:** nfr-5gdpr

## 1. Doelstelling

Het doel van NFR-5 is het beschermen van persoonsgegevens binnen CargoHub. Persoonsgegevens worden versleuteld opgeslagen in PostgreSQL. Daarnaast worden maatregelen toegepast om ongeautoriseerde toegang en onnodige blootstelling van gevoelige gegevens via API-responses en logging te beperken.

## 2. Uitgevoerde werkzaamheden

### NFR-5.1 – PII-inventarisatie (#60)

De database is onderzocht op velden die persoonsgegevens bevatten of kunnen bevatten. In totaal zijn 30 velden geselecteerd voor encryptie.

| Entiteit | Beschermde velden |
|---|---:|
| Client | 9 |
| Supplier | 8 |
| Warehouse | 9 |
| Order | 1 |
| Shipment | 1 |
| Account | 2 |
| **Totaal** | **30** |

### NFR-5.2 – Encryptie en sleutelbeheer (#61)

Voor de encryptie is AES-256-GCM toegepast. Deze methode biedt vertrouwelijkheid en controle op de integriteit van versleutelde gegevens.

De implementatie maakt gebruik van:

- 256-bit encryptiesleutels.
- Willekeurige nonces van 12 bytes.
- Authenticatietags van 16 bytes.
- Versie- en sleutelidentificatie in de ciphertext.
- Additional Authenticated Data om ciphertext aan een specifiek databaseveld te koppelen.
- HMAC-SHA256 voor het controleren van unieke e-mailadressen.

Encryptiesleutels worden tijdens lokale ontwikkeling opgeslagen via .NET User Secrets en niet opgenomen in de Git-repository. Voor productie is een beveiligde secrets manager vereist.

### NFR-5.3 – Encryptie implementeren (#62)

De encryptie is geïntegreerd in Entity Framework Core door middel van value converters. Persoonsgegevens worden automatisch versleuteld bij het opslaan en ontsleuteld bij het ophalen.

Voor accounts wordt daarnaast automatisch een HMAC-hash van het genormaliseerde e-mailadres berekend.

Er zijn 31 aanvullende PostgreSQL-constraints geïmplementeerd om het opslaan van waarden buiten het vereiste ciphertextformaat en accounts zonder geldige hashstructuur te voorkomen.

De bestaande authenticatie en role-based access control blijven functioneren met ingeschakelde encryptie.

### NFR-5.4 – Bestaande persoonsgegevens migreren (#63)

Een afzonderlijke migratieservice is ontwikkeld waarmee bestaande persoonsgegevens gecontroleerd kunnen worden versleuteld.

De migratieservice ondersteunt:

- Dry runs zonder permanente wijzigingen.
- Transactionele verwerking.
- Rollback bij fouten.
- Verificatie van versleutelde gegevens.
- Herhaalde uitvoering zonder dubbele encryptie.

Voorafgaand aan de migratie is een back-up gemaakt en is het herstel daarvan gecontroleerd.

#### Migratieresultaten

| Onderdeel | Resultaat |
|---|---:|
| Geïmporteerde databaserecords | 80.465 |
| Gecontroleerde PII-records | 11.317 |
| Gewijzigde records | 7.973 |
| Gecontroleerde veldposities | 13.944 |
| Versleutelde velden | 10.600 |
| Null-velden | 3.344 |
| Opnieuw versleutelde velden bij tweede migratie | 0 |
| Geactiveerde databaseconstraints | 31 |

De migratie is succesvol uitgevoerd op een afzonderlijke lokale PostgreSQL-testdatabase. De oorspronkelijke testdatabase is behouden.

### NFR-5.5 – PII-lekken voorkomen (#64)

De bestaande account- en API-sleutelcontrollers zijn gecontroleerd op blootstelling van gevoelige gegevens.

De volgende maatregelen zijn aanwezig:

- E-mailhashes en API-sleutelhashes worden niet opgenomen in reguliere accountresponses.
- Accountbeheer is beperkt tot bevoegde rootaccounts.
- Nieuwe API-sleutels worden uitsluitend bij aanmaak teruggegeven.
- Sensitive data logging binnen EF Core is expliciet uitgeschakeld.
- Uitgebreide databasefoutdetails en parameterlogging zijn uitgeschakeld.
- API-responses krijgen de Cache-Control-header no-store.
- Centrale exception handling beperkt blootstelling van interne foutdetails.
- Migratielogs bevatten uitsluitend statistieken.

Tijdens de eindtesten is vastgesteld dat databaseparameters worden gemaskeerd en gevoelige databasefoutdetails worden geredigeerd.

### NFR-5.6 – Testen en acceptatiecriteria (#65)

De implementatie is getest met xUnit, Entity Framework Core en PostgreSQL in Docker.

| Testcategorie | Uitgevoerd | Geslaagd | Mislukt |
|---|---:|---:|---:|
| GDPR unit- en databasetests | 18 | 18 | 0 |
| API-integratietests | 75 | 75 | 0 |
| **Totaal** | **93** | **93** | **0** |

Er zijn geen tests overgeslagen.

De API-integratietests omvatten 74 bestaande tests en één aanvullende integratietest voor RBAC met ingeschakelde encryptie.

#### Gecontroleerde scenario's

| Scenario | Resultaat |
|---|---|
| Encryptie en decryptie | Geslaagd |
| Willekeurige ciphertext bij dezelfde invoer | Geslaagd |
| Decryptie met een verkeerde sleutel | Geweigerd |
| Versleutelde opslag in PostgreSQL | Geslaagd |
| Unieke e-mailadressen met HMAC | Geslaagd |
| Migratie zonder gegevensverlies | Geslaagd binnen geteste scenario's |
| Rollback bij migratiefouten | Geslaagd |
| Herhaalde migratie zonder dubbele encryptie | Geslaagd |
| Onversleutelde gegevens invoeren na beveiligingsactivering | Geweigerd |
| RBAC met ingeschakelde encryptie | Geslaagd |
| API-start met verplichte maar uitgeschakelde encryptie | Geweigerd |
| API-start zonder vereiste databaseconstraints | Geweigerd |
| API-start met encryptie en databasebeveiliging | Geslaagd |
| Bestaande API-functionaliteit | 75 integratietests geslaagd |

## 3. Migratie- en deploymentprocedure

Voorafgaand aan deployment moeten de applicatie en andere databasewriters worden gestopt. Vervolgens moet een beveiligde back-up worden gemaakt en gecontroleerd.

De vereiste configuratie bestaat uit:

- ConnectionStrings:CargoHub
- Encryption:ActiveKeyId
- Encryption:Keys
- Encryption:EmailLookupKey
- Encryption:Enabled
- Encryption:Required

De beschikbare onderhoudscommando's zijn:

```bash
dotnet run --project api-csharp/CargoHub.Api.csproj -- --migrate-pii-dry-run

dotnet run --project api-csharp/CargoHub.Api.csproj -- --migrate-pii

dotnet run --project api-csharp/CargoHub.Api.csproj -- --protect-pii
```

De volgorde van uitvoering is:

1. De benodigde EF Core-schemamigraties uitvoeren.
2. De encryptiesleutels veilig configureren.
3. De dry run uitvoeren en resultaten controleren.
4. De daadwerkelijke PII-migratie uitvoeren.
5. De databasebeveiliging activeren.
6. Controleren of alle 31 constraints aanwezig zijn.
7. Encryption:Enabled en Encryption:Required op true instellen.
8. De API starten en de werking controleren.

Bij een migratiefout worden wijzigingen binnen de migratietransactie teruggedraaid. Indien herstel na een reeds gecommitteerde migratie noodzakelijk is, moet de gecontroleerde back-up worden gebruikt.

## 4. Beperkingen en aandachtspunten

- De daadwerkelijke migratie van de gedeelde database is nog niet uitgevoerd.
- De migratie- en beveiligingsservices zijn momenteel bewust beperkt tot specifieke lokale testdatabases. Voor deployment moet een goedgekeurde doelomgeving worden geconfigureerd en getest.
- De databaseconstraints controleren het ciphertextformaat. Cryptografische authenticatie wordt uitgevoerd door de encryptieservice.
- De API-startcontrole controleert de aanwezigheid en validatiestatus van de vereiste constraints.
- De algemene regressietests zijn grotendeels uitgevoerd met uitgeschakelde encryptie. Voor ingeschakelde encryptie zijn afzonderlijke tests uitgevoerd.
- De nieuwe algemene caching- en exception-handlingmaatregelen zijn geïmplementeerd, maar nog niet afzonderlijk met gerichte geautomatiseerde tests geverifieerd.
- Productiesleutelbeheer, beveiligde verbindingen, toegangsbeheer tot back-ups en logretentie moeten bij deployment worden geborgd.

## 5. Conclusie

De technische implementatie van encryptie, HMAC-hashing, datamigratie en databasebeveiliging is succesvol gerealiseerd en getest binnen de lokale CargoHub-testomgeving.

Tijdens de gezamenlijke eindtesten zijn alle 93 geautomatiseerde tests geslaagd. Daarnaast zijn de CLI-migratie, herhaalde migratie en veilige API-start handmatig geverifieerd.

Hiermee is aangetoond dat de geïmplementeerde beveiligingsmaatregelen binnen de geteste scenario's functioneren zonder de bestaande API-functionaliteit te verstoren.

De implementatie vormt een technische bijdrage aan GDPR-naleving. Definitieve acceptatie voor de gedeelde omgeving is afhankelijk van de resterende deployment- en verificatiepunten.