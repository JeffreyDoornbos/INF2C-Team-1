
# NFR-5.2 - Encryptie- en sleutelbeheerontwerp

## 1. Doel

Het doel van dit ontwerp is het vaststellen van een veilige
en onderhoudbare manier om persoonsgegevens binnen CargoHub
versleuteld op te slaan.

Dit ontwerp is gebaseerd op de PII-inventarisatie uit
NFR-5.1, de bestaande C#-backend en de afspraken met de
Product Owner van 25 november 2026.

## 2. Requirements

De oplossing moet voldoen aan de volgende requirements:

- Persoonsgegevens worden versleuteld opgeslagen.
- Bestaande persoonsgegevens worden gemigreerd.
- Encryptiesleutels worden afzonderlijk opgeslagen.
- Sleutels worden niet opgenomen in de GitHub-repository.
- Geautoriseerde gebruikers behouden toegang tot gegevens.
- Persoonsgegevens en sleutels verschijnen niet in logs.
- Bestaande databasekoppelingen blijven behouden.
- De encryptieoplossing ondersteunt toekomstige wijzigingen
  in algoritmen en sleutels.

Zoeken, filteren en sorteren op versleutelde velden
is volgens de Product Owner niet noodzakelijk.

## 3. Vergelijking encryptiemethoden

| Methode | Voordelen | Nadelen |
|---|---|---|
| AES-256-GCM | Sterke encryptie en integriteitscontrole | Zorgvuldig nonce- en sleutelbeheer nodig |
| AES-256-CBC | Breed ondersteund | Aanvullende integriteitscontrole nodig |
| RSA | Geschikt voor asymmetrische cryptografie | Minder geschikt voor directe veldversleuteling |
| Hashing | Geschikt voor verificatie van geheimen | Oorspronkelijke waarde kan niet worden hersteld |

## 4. Gekozen encryptiemethode

Voor CargoHub wordt AES-256-GCM voorgesteld.

AES-256-GCM biedt authenticated encryption. Dit betekent
dat gegevens worden beschermd tegen ongeautoriseerd lezen
en dat wijzigingen aan versleutelde gegevens kunnen
worden gedetecteerd.

De implementatie maakt gebruik van de ingebouwde
System.Security.Cryptography-bibliotheek van .NET.

Technische specificaties:

| Onderdeel | Specificatie |
|---|---|
| Algoritme | AES-256-GCM |
| Sleutel | 32 bytes |
| Nonce | 12 bytes |
| Authentication tag | 16 bytes |
| Tekstencoding | UTF-8 |
| Opslagencoding | Base64 |
| Versiebeheer | Algoritmeversie en sleutel-ID |

Voor iedere encryptiebewerking wordt een nieuwe nonce
gegenereerd met een cryptografisch veilige randomgenerator.

Een nonce mag nooit opnieuw worden gebruikt met dezelfde
sleutel. Het aantal encryptiebewerkingen per sleutel
wordt begrensd en sleutels worden tijdig vervangen.

## 5. Encryptiescope

De voorlopige encryptiescope is gebaseerd op NFR-5.1.

| Entiteit | Aantal geselecteerde velden |
|---|---:|
| Client | 9 |
| Supplier | 8 |
| Warehouse | 9 |
| Order | 1 |
| Shipment | 1 |
| Totaal | 28 |

De exacte properties zijn opgenomen in
PII-inventarisatie.md.

Primaire sleutels en foreign keys worden niet
versleuteld, zodat databasekoppelingen behouden blijven.

De scope wordt uitgebreid wanneer nieuwe accountmodellen
persoonsgegevens introduceren.

Voor implementatie wordt gecontroleerd of geselecteerde
velden worden gebruikt in databaseconstraints, zoekopdrachten,
sortering of andere functionele bedrijfsregels.

## 6. Architectuur

De encryptie wordt centraal geïmplementeerd binnen
de C#-backend.

Voorgestelde nieuwe bestanden:

api-csharp/
  Services/
    Security/
      IPiiEncryptionService.cs
      PiiEncryptionService.cs
  Configuration/
    PiiEncryptionOptions.cs
  Data/
    Converters/
      PiiEncryptionConverter.cs

Bestaande bestanden die aangepast moeten worden:

- api-csharp/Program.cs
- api-csharp/Data/CargoHubDbContext.cs
- api-csharp/Data/CargoHubDbContextFactory.cs
- api-csharp/appsettings.json

De encryptieservice is verantwoordelijk voor:

- Encryptie van persoonsgegevens.
- Decryptie van persoonsgegevens.
- Genereren van unieke nonces.
- Controleren van authentication tags.
- Selecteren en valideren van encryptiesleutels.
- Veilige verwerking van encryptiefouten.

Entity Framework Core Value Converters worden gebruikt
om geselecteerde properties automatisch te versleutelen
bij opslag en te ontsleutelen bij het ophalen.

De encryptieservice gebruikt een thread-safe sleutelprovider
met een geschikte levensduur voor het gecachte EF Core-model.
Er worden geen request-specifieke services vastgelegd
in de Value Converters.

De design-time DbContextFactory moet migratiegeneratie
ondersteunen zonder productiesleutels te vereisen.

## 7. Opslagformaat

Versleutelde waarden worden opgeslagen volgens een
versioned ciphertext-formaat:

v1:<key-id>:<base64-payload>

De payload bevat:

- Nonce
- Authentication tag
- Ciphertext

De sleutel-ID identificeert de sleutel waarmee de
waarde is versleuteld.

De sleutel zelf wordt niet opgeslagen bij de ciphertext.

De versie, sleutel-ID en veldidentificatie worden
meegenomen als authenticated associated data (AAD).

Dit beschermt ook tegen ongewenste wijzigingen in
de bijbehorende encryptiemetadata en het verplaatsen
van ciphertext tussen verschillende velden.

Base64 is uitsluitend een opslagencoding en biedt
zelf geen encryptie.

Databasekolommen moeten voldoende ruimte bieden
voor de grotere versleutelde waarden.

## 8. Sleutelbeheer

### 8.1 Sleutelgeneratie

Encryptiesleutels worden gegenereerd met een
cryptografisch veilige randomgenerator.

Elke sleutel bevat 32 willekeurige bytes.

### 8.2 Lokale ontwikkeling

Voor lokale ontwikkeling wordt gebruikgemaakt van
.NET User Secrets.

Voorgestelde configuratienamen:

- Encryption:ActiveKeyId
- Encryption:Keys:key01

User Secrets voorkomt dat ontwikkelsleutels in de
GitHub-repository terechtkomen.

User Secrets is uitsluitend geschikt voor lokale
ontwikkeling en vormt geen versleutelde sleutelkluis.

### 8.3 Deployment

Bij deployment worden sleutels aangeleverd via een
beveiligde secrets-manager of beveiligde runtime-configuratie.

Mogelijke omgevingsvariabelen:

- Encryption__ActiveKeyId
- Encryption__Keys__key01

Productiesleutels worden niet opgeslagen in:

- Broncode.
- appsettings.json.
- GitHub-commits.
- Docker-images.
- Database.
- Applicatielogs.

Ontwikkel-, test- en productieomgevingen gebruiken
verschillende sleutels.

### 8.4 Sleutelrotatie

Het ontwerp ondersteunt meerdere sleutel-ID's.

Bij sleutelrotatie wordt:

1. Een nieuwe sleutel gegenereerd.
2. De nieuwe sleutel ingesteld als actieve sleutel.
3. Nieuwe data met de nieuwe sleutel versleuteld.
4. Bestaande data gecontroleerd opnieuw versleuteld.
5. Gecontroleerd of alle gegevens leesbaar blijven.
6. De oude sleutel veilig uitgefaseerd zodra deze niet
   meer nodig is voor bestaande data of back-ups.

Oude sleutels worden niet verwijderd zolang deze
noodzakelijk zijn voor herstel van gegevens.

### 8.5 Sleutelverlies

Bij verlies van een encryptiesleutel kunnen de
bijbehorende gegevens onleesbaar worden.

Encryptiesleutels moeten daarom veilig en afzonderlijk
worden geback-upt.

Toegang tot sleutels wordt beperkt tot bevoegde beheerders.

## 9. Foutafhandeling

De applicatie moet veilig stoppen wanneer:

- De actieve encryptiesleutel ontbreekt.
- De sleutel een ongeldige lengte heeft.
- Een onbekende sleutel-ID wordt aangetroffen.
- Een encryptieversie niet wordt ondersteund.
- Ciphertext of authentication tags ongeldig zijn.

Bij decryptiefouten wordt geen plaintext als fallback
teruggegeven.

Foutmeldingen bevatten geen persoonsgegevens,
encryptiesleutels of volledige ciphertext.

Null-waarden blijven null. Lege strings worden
onderscheiden van null en correct verwerkt.

## 10. Migratieontwerp

Bestaande gegevens worden gemigreerd tijdens NFR-5.4.

Voorgestelde aanpak:

1. Een beveiligde databaseback-up maken.
2. De bestaande kolommen en datatypes controleren.
3. Een afzonderlijke migratietool voorbereiden.
4. Schrijfacties tijdens de migratie blokkeren.
5. Bestaande plaintext-records in batches verwerken.
6. De geselecteerde velden versleutelen.
7. Recordaantallen en gegevensintegriteit controleren.
8. Controleren of alle vereiste waarden versleuteld zijn.
9. De applicatie met encryptieconverters activeren.
10. De API en database opnieuw testen.

De migratie gebruikt expliciete voortgangsregistratie
om dubbele encryptie te voorkomen.

Een reguliere decryptiefunctie accepteert na de migratie
geen onversleutelde gegevens.

Bij fouten wordt de migratie gestopt en wordt gebruikgemaakt
van het vooraf vastgestelde herstelproces.

## 11. API-beveiliging en logging

Encryptie beschermt persoonsgegevens in de database,
maar vervangt geen authenticatie en autorisatie.

Aanvullende maatregelen:

- Persoonsgegevens uitsluitend tonen aan bevoegde accounts.
- API-responses beperken tot noodzakelijke velden.
- Geen persoonsgegevens opnemen in reguliere logs.
- Geen volledige request- of responsebody loggen.
- EF Core Sensitive Data Logging uitgeschakeld houden.
- Geen encryptiesleutels of API-keys loggen.
- HTTPS gebruiken voor gegevensoverdracht.
- Databaseback-ups en exports beveiligen.

Deze maatregelen worden verder uitgewerkt in NFR-5.5.

Rechtstreekse SQL-bewerkingen en imports omzeilen
EF Core Value Converters. Hiervoor moet een afzonderlijk
veilig import- en migratieproces worden toegepast.

## 12. Post-quantum readiness

AES-256 is een symmetrisch encryptiealgoritme met een
grote sleutellengte.

Het ontwerp maakt gebruik van een afzonderlijke
encryptieservice, algoritmeversies en sleutel-ID's.

Hierdoor kan in de toekomst worden overgestapt naar
een andere encryptiemethode zonder alle controllers
te herschrijven.

Dit wordt crypto-agility genoemd.

AES-256-GCM alleen bewijst echter niet dat de volledige
applicatie post-quantum ready is.

De specifieke acceptatiecriteria voor post-quantum
readiness moeten nog worden afgestemd met de
Product Owner.

## 13. Teststrategie

Tijdens NFR-5.6 worden minimaal de volgende
scenario's getest:

| Test | Verwachte uitkomst |
|---|---|
| Encryptie van plaintext | Ciphertext verschilt van plaintext |
| Decryptie | Oorspronkelijke waarde wordt hersteld |
| Dezelfde tekst tweemaal encrypten | Verschillende ciphertext |
| Verkeerde sleutel | Decryptie wordt geweigerd |
| Gewijzigde ciphertext | Decryptie wordt geweigerd |
| Gewijzigde metadata | Decryptie wordt geweigerd |
| Onbekende sleutel-ID | Veilige foutmelding |
| Ontbrekende sleutel | Applicatie stopt veilig |
| Null-waarden | Blijven null |
| Lege strings | Correcte encryptie en decryptie |
| Unicode-tekens | Correcte encryptie en decryptie |
| Databaseopslag | Geen plaintext in geselecteerde kolommen |
| API-response | Correcte data voor bevoegde gebruikers |
| Onbevoegde toegang | Geen toegang tot persoonsgegevens |
| Migratie | Bestaande gegevens blijven behouden |
| Herhaalde migratie | Geen dubbele encryptie |
| Sleutelrotatie | Oude en nieuwe data blijven leesbaar |
| Logging | Geen persoonsgegevens of sleutels zichtbaar |

## 14. Bronnen

Microsoft - AesGcm:
https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.aesgcm?view=net-10.0

Microsoft - EF Core Value Conversions:
https://learn.microsoft.com/en-us/ef/core/modeling/value-conversions

Microsoft - Safe storage of app secrets:
https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets

OWASP - Cryptographic Storage Cheat Sheet:
https://cheatsheetseries.owasp.org/cheatsheets/Cryptographic_Storage_Cheat_Sheet.html

Interne bronnen:

- PII-inventarisatie.md
- CargoHub-vragen-en-antwoorden.docx
- CargoHub C#-backend

## 15. Conclusie

Voor CargoHub wordt AES-256-GCM met centraal sleutelbeheer
en Entity Framework Core Value Converters voorgesteld.

Het ontwerp ondersteunt veilige databaseopslag,
sleutelrotatie, migratie en toekomstige wijzigingen
aan de encryptiemethode.

De daadwerkelijke implementatie wordt uitgevoerd
tijdens NFR-5.3.

Dit document beschrijft het technische ontwerp.
De werking en beveiliging moeten nog worden
aangetoond door implementatie en tests.
