# NFR-5 – GDPR en bescherming van persoonsgegevens

**Datum:** 6 december 2026  
**Branch:** nfr-5gdpr

## 1. Doelstelling

Het doel van NFR-5 is het beschermen van persoonsgegevens binnen CargoHub. Persoonsgegevens worden versleuteld opgeslagen in PostgreSQL wanneer encryptie is geactiveerd. Daarnaast worden maatregelen toegepast om ongeautoriseerde toegang en onnodige blootstelling van gevoelige gegevens via API-responses en logging te beperken.

De implementatie ondersteunt zowel lokale ontwikkelomgevingen als de centrale deploymentomgeving van CargoHub.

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
- Een afzonderlijke sleutel voor het berekenen van e-mailhashes.

Encryptiesleutels worden tijdens lokale ontwikkeling opgeslagen via .NET User Secrets en niet opgenomen in de Git-repository. Voor productie moeten de sleutels via een beveiligde secrets manager of een passend beveiligde serverconfiguratie worden beheerd.

De Docker Compose-configuratie is uitgebreid om de benodigde encryptie-instellingen via omgevingsvariabelen beschikbaar te maken voor de C# API.

Encryptiesleutels en API-sleutels worden afzonderlijk beheerd. API-sleutels worden gebruikt voor authenticatie en autorisatie, terwijl encryptiesleutels worden gebruikt voor het beschermen van persoonsgegevens.

### NFR-5.3 – Encryptie implementeren (#62)

De encryptie is geïntegreerd in Entity Framework Core door middel van value converters. Persoonsgegevens worden bij ingeschakelde encryptie automatisch versleuteld bij het opslaan en ontsleuteld bij het ophalen.

Voor accounts wordt daarnaast automatisch een HMAC-hash van het genormaliseerde e-mailadres berekend. Hiermee kan de uniciteit van e-mailadressen worden gecontroleerd zonder deze onversleuteld op te slaan.

Er zijn 31 aanvullende PostgreSQL-constraints geïmplementeerd om het opslaan van waarden buiten het vereiste ciphertextformaat en accounts zonder geldige hashstructuur te voorkomen.

De bestaande authenticatie en role-based access control blijven functioneren met ingeschakelde encryptie.

Daarnaast is een startupvalidator toegevoegd die voorkomt dat de API wordt gestart wanneer encryptie verplicht is gesteld, maar niet is ingeschakeld, of wanneer de vereiste databasebeveiliging ontbreekt.

### NFR-5.4 – Bestaande persoonsgegevens migreren (#63)

Een afzonderlijke migratieservice is ontwikkeld waarmee bestaande persoonsgegevens gecontroleerd kunnen worden versleuteld.

De migratieservice ondersteunt:

- Dry runs zonder permanente wijzigingen.
- Transactionele verwerking.
- Rollback bij fouten.
- Verificatie van versleutelde gegevens.
- Herhaalde uitvoering zonder dubbele encryptie.
- Migratie van bestaande accounts en bijbehorende e-mailhashes.
- Migratie naar expliciet goedgekeurde databasedoelen.
- Controle van de databasehost, poort, databasenaam en databasegebruiker.

Voorafgaand aan de migratie is een beveiligde back-up gemaakt en is het herstel daarvan gecontroleerd.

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

De migratie is succesvol uitgevoerd op een afzonderlijke lokale PostgreSQL-testdatabase met gegevens uit de bestaande CargoHub-dataset. De oorspronkelijke testdatabase is behouden.

Bij een tweede uitvoering zijn de eerder versleutelde gegevens gecontroleerd en overgeslagen. Hiermee is aangetoond dat de migratieservice herhaaldelijk kan worden uitgevoerd zonder dubbele encryptie.

De migratie- en beveiligingsservices zijn vervolgens uitgebreid om ook andere expliciet goedgekeurde databases te ondersteunen. Hierdoor is de implementatie voorbereid op gebruik binnen de lokale ontwikkelomgevingen van teamleden en de centrale PostgreSQL-database op de VPS.

De daadwerkelijke migratie van de centrale database moet in overleg met het team worden uitgevoerd.

### NFR-5.5 – PII-lekken voorkomen (#64)

De bestaande account- en API-sleutelcontrollers zijn gecontroleerd op blootstelling van gevoelige gegevens.

De volgende maatregelen zijn aanwezig:

- E-mailhashes en API-sleutelhashes worden niet opgenomen in reguliere account- en API-sleutelresponses.
- Accountbeheer is beperkt tot bevoegde rootaccounts.
- Nieuwe API-sleutels worden uitsluitend bij aanmaak teruggegeven.
- Sensitive data logging binnen EF Core is expliciet uitgeschakeld.
- Uitgebreide databasefoutdetails en parameterlogging zijn uitgeschakeld.
- API-responses krijgen de Cache-Control-header no-store.
- Centrale exception handling beperkt blootstelling van interne foutdetails.
- Reguliere migratielogs bevatten uitsluitend statistieken en geen persoonsgegevens.

Tijdens de eindtesten is vastgesteld dat databaseparameters worden gemaskeerd en gevoelige databasefoutdetails worden geredigeerd.

Aanvullend zijn drie gerichte API-beveiligingstests toegevoegd in PiiApiProtectionTests.cs.

Deze tests controleren:

- Of accountresponses met persoonsgegevens de no-store-header bevatten.
- Of ongeautoriseerde API-responses de no-store-header bevatten.
- Of foutresponses bij dubbele e-mailadressen geen persoonsgegevens, e-mailhashes of interne databasefoutdetails blootstellen.

Alle drie de aanvullende beveiligingstests zijn geslaagd.

### NFR-5.6 – Testen en acceptatiecriteria (#65)

De implementatie is getest met xUnit, Entity Framework Core en PostgreSQL in Docker.

Na de uitbreiding van de migratieservices en deploymentconfiguratie zijn de relevante regressietests opnieuw uitgevoerd. Daarnaast zijn aanvullende tests voor databasedoelvalidatie en API-beveiliging toegevoegd.

| Testcategorie | Uitgevoerd | Geslaagd | Mislukt |
|---|-----------:|---------:|---:|
| GDPR unit- en databasetests, inclusief databasedoelvalidatie |            |       22 | 0 |
| API-regressietests |         75 |       75 | 0 |
| Aanvullende API-beveiligingstests |          3 |        3 | 0 |
| **Totaal** |    **100** |  **100** | **0** |

Er zijn geen tests overgeslagen.

De oorspronkelijke 75 API-integratietests omvatten 74 bestaande tests en één aanvullende integratietest voor RBAC met ingeschakelde encryptie.

De 22 GDPR-tests bevatten onder andere tests voor encryptie, decryptie, databaseopslag, migratie, rollback, accountbeveiliging, databaseconstraints en databasedoelvalidatie.

Ook de C#-build en de syntaxcontrole van het aangepaste Python-deploymentscript zijn succesvol uitgevoerd.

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
| Validatie van goedgekeurde databasedoelen | Geslaagd |
| Migratie naar niet-goedgekeurde databasedoelen | Geweigerd |
| No-store-header bij accountresponses | Geslaagd |
| No-store-header bij ongeautoriseerde responses | Geslaagd |
| Bescherming van gevoelige gegevens bij dubbele e-mailadressen | Geslaagd |
| Maskering van databaseparameters in de gecontroleerde logs | Geslaagd |
| Redigeren van gevoelige databasefoutdetails | Geslaagd |
| Bestaande API-functionaliteit | 75 API-regressietests geslaagd |
| C# build | Geslaagd |
| Python-deploymentsyntax | Geslaagd |

#### Algemene acceptatiecriteria

| Acceptatiecriterium | Resultaat                                            |
|---|------------------------------------------------------|
| Alle gekoppelde sub-issues geïmplementeerd | Afgerond binnen de lokale ontwikkel- en testomgeving |
| Functionaliteit geïntegreerd in de applicatie | Afgerond                                             |
| Relevante unit- en integratietests slagen | 100/100 geslaagd                                     |
| Beveiliging en autorisatie gecontroleerd | Afgerond binnen de geteste scenario's                |
| Foutafhandeling gecontroleerd | Afgerond voor de geteste foutscenario's              |
| Documentatie en configuratie-instructies bijgewerkt | Afgerond                                             |
| Centrale deployment en migratie | Gezamenlijke uitvoering en acceptatie vereist        |

## 3. Migratie- en deploymentprocedure

### 3.1 Voorbereiding

Voorafgaand aan de daadwerkelijke migratie moeten de applicatie en andere databasewriters worden gestopt. Vervolgens moet een beveiligde back-up worden gemaakt en gecontroleerd.

De vereiste encryptie- en databaseconfiguratie bestaat uit:

- ConnectionStrings:CargoHub
- Encryption:ActiveKeyId
- Encryption:Keys
- Encryption:EmailLookupKey
- Encryption:Enabled
- Encryption:Required

Voor databases buiten de oorspronkelijke GDPR-testomgeving moet daarnaast expliciete goedkeuring van het databasedoel worden geconfigureerd. Hierbij worden de databasehost, poort, databasenaam en databasegebruiker gevalideerd door PiiMigrationTarget.cs.

Encryptiesleutels, databasewachtwoorden en andere geheimen mogen niet worden opgenomen in de Git-repository, documentatie of applicatielogs.

### 3.2 Onderhoudscommando's

De beschikbare onderhoudscommando's zijn:

```bash
dotnet run --project api-csharp/CargoHub.Api.csproj -- --migrate-pii-dry-run

dotnet run --project api-csharp/CargoHub.Api.csproj -- --migrate-pii

dotnet run --project api-csharp/CargoHub.Api.csproj -- --protect-pii
```

De commando's gebruiken de geconfigureerde databaseverbinding en encryptiesleutels.

De dry run voert de migratie binnen een transactie uit, maar draait de wijzigingen terug voordat deze permanent worden opgeslagen.

Het migratiecommando versleutelt de bestaande persoonsgegevens en slaat de wijzigingen permanent op.

Het beveiligingscommando controleert de bestaande versleutelde gegevens en activeert de aanvullende databaseconstraints.

### 3.3 Volgorde van uitvoering

1. Stop de bestaande API en eventuele andere databasewriters.
2. Maak een beveiligde back-up en controleer de herstelmogelijkheid.
3. Voer de benodigde EF Core-schemamigraties uit.
4. Configureer de encryptiesleutels en het goedgekeurde databasedoel.
5. Voer de dry run uit en controleer de resultaten.
6. Voer de daadwerkelijke PII-migratie uit.
7. Activeer de databasebeveiliging.
8. Controleer of alle 31 constraints aanwezig en gevalideerd zijn.
9. Stel Encryption:Enabled en Encryption:Required in op true.
10. Start de API en controleer de werking.
11. Controleer de bestaande authenticatie, autorisatie en relevante API-endpoints.

Bij een migratiefout worden wijzigingen binnen de migratietransactie teruggedraaid. Indien herstel na een reeds gecommitteerde migratie noodzakelijk is, moet de gecontroleerde back-up worden gebruikt.

Na een gecommitteerde encryptiemigratie mag de oude API niet zonder passende herstelprocedure opnieuw op de versleutelde database worden aangesloten.

### 3.4 Lokale ontwikkelomgeving

Teamleden kunnen de encryptiefunctionaliteit gebruiken met hun eigen lokale PostgreSQL-database.

Voor bestaande lokale databases moet eerst de benodigde schemamigratie worden uitgevoerd, waarna de persoonlijke gegevens via de beschikbare onderhoudscommando's kunnen worden versleuteld.

Bij een nieuwe lokale database wordt eerst het databaseschema aangemaakt en kan de bestaande CargoHub-dataset worden geïmporteerd. Vervolgens worden de encryptiemigratie en databasebeveiliging uitgevoerd voordat de API met verplichte encryptie wordt gestart.

De bestaande procedure voor het aanmaken van rootaccounts en API-sleutels blijft behouden. Voor bestaande accounts is het niet noodzakelijk om vanwege de encryptiemigratie nieuwe API-sleutels aan te maken.

### 3.5 Centrale deploymentomgeving

De centrale CargoHub C# API maakt gebruik van PostgreSQL 16 op een VPS. De database heeft de naam cargohub_v2 en wordt binnen Docker benaderd via de databasehost db.

De bestaande deployment maakt gebruik van Docker Compose en een blue-green deploymentstrategie.

Voor de aansluiting van de GDPR-functionaliteit op deze omgeving zijn de volgende bestanden toegevoegd of aangepast:

| Bestand | Doel |
|---|---|
| PiiMigrationTarget.cs | Validatie van goedgekeurde databasedoelen |
| PiiMigrationService.cs | Ondersteuning van aanvullende databasedoelen |
| PiiDatabaseProtectionService.cs | Activering van databasebeveiliging op goedgekeurde databases |
| PiiMigrationCommands.cs | Gebruik van de uitgebreide migratieconfiguratie |
| PiiMigrationTargetTests.cs | Testen van databasedoelvalidatie |
| deployment/csharp/compose.yml | Beschikbaar stellen van encryptieconfiguratie aan de API |
| deployment/csharp/deploy.py | Voorbereiden van een gecontroleerde encryptiedeployment |

Voor de eerste deployment met encryptie is een expliciete onderhoudsprocedure toegevoegd. Het doel hiervan is te voorkomen dat bestaande API-containers tijdens de encryptiemigratie onversleutelde gegevens blijven opslaan.

De onderhoudsprocedure is bedoeld om de volgende werkzaamheden gecontroleerd uit te voeren:

- Stoppen van de bestaande API-containers.
- Maken van een databaseback-up.
- Uitvoeren van de benodigde schemamigraties.
- Uitvoeren en controleren van de PII-migratie.
- Activeren van de databasebeveiliging.
- Starten van de nieuwe API-versie met ingeschakelde encryptie.
- Controleren van de beschikbaarheid van de nieuwe API-versie.

De bestaande GitHub Actions-workflows, SSH-configuratie, Dockerfile, Nginx-configuratie en Python API zijn niet aangepast.

De reguliere blue-green deploymentstrategie blijft het uitgangspunt voor volgende releases, nadat de eenmalige overgang naar versleutelde opslag succesvol is afgerond.

De aangepaste deploymentbestanden moeten voorafgaand aan de centrale uitrol worden gereviewd door het team. Het deploymentscript op de VPS moet eveneens gecontroleerd worden bijgewerkt, omdat dit niet automatisch bij iedere reguliere release wordt vervangen.

## 4. Beperkingen en aandachtspunten

- De daadwerkelijke migratie van de centrale PostgreSQL-database op de VPS is nog niet uitgevoerd.
- De migratie- en beveiligingsservices ondersteunen expliciet goedgekeurde databasedoelen. Voor iedere nieuwe doelomgeving moet de configuratie worden gecontroleerd.
- De databaseconstraints controleren het ciphertextformaat en de structuur van e-mailhashes. Cryptografische authenticatie wordt uitgevoerd door de encryptieservice.
- De API-startcontrole controleert de aanwezigheid en validatiestatus van de vereiste constraints.
- De algemene regressietests zijn grotendeels uitgevoerd met uitgeschakelde encryptie. Voor ingeschakelde encryptie zijn afzonderlijke tests uitgevoerd.
- De cachingmaatregelen en foutresponses bij dubbele e-mailadressen zijn gericht getest. Onverwachte HTTP 500-responses zijn niet afzonderlijk gericht getest.
- De gecontroleerde databaselogs tonen gemaskeerde parameters en geredigeerde gevoelige foutdetails. Dit vormt geen garantie dat ieder mogelijk loggingpad binnen de volledige applicatie vrij is van persoonsgegevens.
- De deploymentaanpassingen zijn voorbereid en de Python-syntax is gecontroleerd. De volledige deploymentprocedure is nog niet op de VPS uitgevoerd en getest.
- Productiesleutelbeheer, beveiligde verbindingen, versleutelde back-upopslag, toegangsbeheer tot back-ups en logretentie moeten bij deployment worden geborgd.
- Bestaande onversleutelde back-ups, oorspronkelijke JSON-bestanden en de afzonderlijke Python API vallen niet automatisch onder de encryptiebescherming van de C# API.
- De encryptiesleutels moeten veilig worden bewaard. Het verlies van deze sleutels kan ertoe leiden dat versleutelde persoonsgegevens niet meer kunnen worden ontsleuteld.
- De branch mag pas naar main worden gemerged wanneer de noodzakelijke voorbereidingen voor de centrale deployment zijn afgerond en de wijzigingen door het team zijn goedgekeurd.

## 5. Conclusie

De technische implementatie van encryptie, HMAC-hashing, datamigratie, databasebeveiliging en maatregelen tegen PII-lekkage is succesvol gerealiseerd en getest binnen de lokale CargoHub-testomgeving.

In totaal zijn 30 databasevelden geselecteerd voor encryptie. Tijdens de lokale datamigratie zijn 11.317 relevante records gecontroleerd, 10.600 veldwaarden versleuteld en 31 aanvullende databaseconstraints geactiveerd.

Tijdens de definitieve eindtesten zijn alle 100 relevante geautomatiseerde tests geslaagd, bestaande uit:

- 22 GDPR unit- en databasetests.
- 75 API-regressietests.
- 3 aanvullende API-beveiligingstests.

Er zijn geen tests mislukt of overgeslagen.

Daarnaast zijn de CLI-migratie, herhaalde migratie, rollback, back-upherstel en veilige API-start handmatig of via afzonderlijke geautomatiseerde tests geverifieerd.

De implementatie is uitgebreid om expliciet goedgekeurde lokale en centrale databases te ondersteunen. Ook zijn de benodigde aanpassingen voor de bestaande Docker-deploymentomgeving voorbereid, waarbij rekening is gehouden met het veilig uitvoeren van de eerste encryptiemigratie.

Hiermee is aangetoond dat de geïmplementeerde beveiligingsmaatregelen binnen de geteste scenario's functioneren zonder de bestaande API-functionaliteit te verstoren.

Alle zes subtaken van NFR-5 zijn technisch geïmplementeerd en lokaal getest. De lokale ontwikkel- en testwerkzaamheden zijn hiermee afgerond.

De implementatie vormt een technische bijdrage aan GDPR-naleving. Definitieve acceptatie voor de centrale omgeving is afhankelijk van de gezamenlijke code-review, veilige configuratie van encryptiesleutels, daadwerkelijke VPS-migratie en verificatie van de deploymentprocedure.