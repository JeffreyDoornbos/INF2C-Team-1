
# NFR-5.1 - Inventarisatie persoonsgegevens

## 1. Doel

Het doel van deze inventarisatie is vaststellen welke
persoonsgegevens binnen CargoHub worden verwerkt, waar
deze worden opgeslagen en welke beveiligingsmaatregelen
nodig zijn.

Deze inventarisatie vormt de basis voor NFR-5.2 tot
en met NFR-5.6.

## 2. Afspraken met de Product Owner

Tijdens het gesprek van 25 november 2026 is vastgesteld:

- Namen, e-mailadressen en adressen moeten versleuteld
  worden opgeslagen in de database.
- Bestaande persoonsgegevens moeten worden gemigreerd.
- Zoeken, filteren en sorteren op versleutelde velden
  is niet noodzakelijk.
- Het team bepaalt de verdere afbakening van
  persoonsgegevens, logging en back-ups.
- De definitieve encryptiemethode en eisen voor
  sleutelbeheer moeten nog worden vastgesteld.

## 3. Onderzochte onderdelen

De inventarisatie is gebaseerd op:

- C#-domeinmodellen in api-csharp/Domain.
- Controllers in api-csharp/Controllers.
- CargoHubDbContext in api-csharp/Data.
- Applicatieconfiguratie in api-csharp/Program.cs.
- Bestaande JSON-bronbestanden in data.
- Importmanifesten in database/postgresql.
- Vragen en antwoorden van de Product Owner.

## 4. Inventarisatie per entiteit

### 4.1 Client

Bronbestand: api-csharp/Domain/Client.cs

Database: client

| C#-property | Databasekolom | Type gegevens | Maatregel |
|---|---|---|---|
| Name | name | Naam klant | Versleutelen |
| Address | address | Straat en huisnummer | Versleutelen |
| City | city | Woon- of vestigingsplaats | Versleutelen |
| ZipCode | zip_code | Postcode | Versleutelen |
| Province | province | Provincie | Versleutelen |
| Country | country | Land | Versleutelen |
| ContactName | contact_name | Naam contactpersoon | Versleutelen |
| ContactPhone | contact_phone | Telefoonnummer | Versleutelen |
| ContactEmail | contact_email | E-mailadres | Versleutelen |

Namen en contactgegevens kunnen rechtstreeks verwijzen
naar natuurlijke personen. Adresgegevens kunnen in
combinatie met andere gegevens personen identificeren.

### 4.2 Supplier

Bronbestand: api-csharp/Domain/Supplier.cs

Database: supplier

| C#-property | Databasekolom | Type gegevens | Maatregel |
|---|---|---|---|
| Name | name | Naam leverancier | Versleutelen |
| Address | address | Straat en huisnummer | Versleutelen |
| City | city | Woon- of vestigingsplaats | Versleutelen |
| ZipCode | zip_code | Postcode | Versleutelen |
| Province | province | Provincie | Versleutelen |
| Country | country | Land | Versleutelen |
| ContactName | contact_name | Naam contactpersoon | Versleutelen |
| PhoneNumber | phone_number | Telefoonnummer | Versleutelen |

Het huidige Supplier-model bevat geen afzonderlijk
e-mailadres.

Code en Reference zijn zakelijke identificatievelden.
Deze worden voorlopig niet versleuteld, mits hierin
geen persoonsgegevens worden opgeslagen.

### 4.3 Warehouse

Bronbestand: api-csharp/Domain/Warehouse.cs

Database: warehouse

| C#-property | Databasekolom | Type gegevens | Maatregel |
|---|---|---|---|
| Name | name | Naam magazijn | Versleutelen |
| Address | address | Straat en huisnummer | Versleutelen |
| City | city | Vestigingsplaats | Versleutelen |
| ZipCode | zip_code | Postcode | Versleutelen |
| Province | province | Provincie | Versleutelen |
| Country | country | Land | Versleutelen |
| ContactName | contact_name | Naam contactpersoon | Versleutelen |
| ContactPhone | contact_phone | Telefoonnummer | Versleutelen |
| ContactEmail | contact_email | E-mailadres | Versleutelen |

De gegevens van contactpersonen moeten worden beschermd.
De overige naam- en adresgegevens worden uit voorzorg
meegenomen in de voorgestelde encryptiescope.

### 4.4 Order

Bronbestand: api-csharp/Domain/Order.cs

Database: order

| C#-property | Databasekolom | Type gegevens | Maatregel |
|---|---|---|---|
| ShippingNotes | shipping_notes | Vrije tekst | Versleutelen |
| ClientId | client_id | Klantverwijzing | Toegangscontrole |
| ShipToClientId | ship_to_client_id | Ontvangerverwijzing | Toegangscontrole |
| BillToClientId | bill_to_client_id | Factuurverwijzing | Toegangscontrole |

ShippingNotes kan bijvoorbeeld namen, telefoonnummers,
adressen en persoonlijke bezorginstructies bevatten.

De relationele identificatievelden blijven beschikbaar
voor databasekoppelingen. Deze gegevens zijn niet
automatisch anoniem en moeten worden beschermd door
toegangscontrole.

Reference en CustomerPoNumber mogen uitsluitend worden
gebruikt voor zakelijke referenties.

### 4.5 Shipment

Bronbestand: api-csharp/Domain/Shipment.cs

Database: shipment

| C#-property | Databasekolom | Type gegevens | Maatregel |
|---|---|---|---|
| CarrierName | carrier_name | Naam vervoerder | Versleutelen |

CarrierName kan verwijzen naar een bedrijf, maar mogelijk
ook naar een zelfstandig werkende natuurlijke persoon.
Dit veld wordt daarom uit voorzorg meegenomen.

### 4.6 Overige entiteiten

De volgende modellen bevatten geen expliciete
persoonlijke contact- of adresvelden:

- Inventory
- Item
- ItemGroup
- ItemLine
- ItemType
- Location
- OrderItem
- ShipmentItem
- Transfer
- TransferItem

Deze modellen vallen voorlopig buiten de directe
veldversleuteling.

Vrije tekstvelden zoals Name, Description en Reference
mogen geen onnodige persoonsgegevens bevatten.
Indirecte identificatie via relaties blijft mogelijk.

## 5. Bestaande gegevens en migratie

Volgens het PostgreSQL-importmanifest bevatten de
aangeleverde bronbestanden onder andere:

| Entiteit | Aantal bronrecords |
|---|---:|
| Client | 300 |
| Supplier | 21 |
| Warehouse | 10 |
| Order | 4854 |

Dit zijn aantallen uit de importbestanden en geen
metingen van de actuele database.

Bestaande persoonsgegevens moeten worden versleuteld
tijdens een gecontroleerde migratie.

De migratie moet rekening houden met:

- Behoud van bestaande gegevens.
- Behoud van databasekoppelingen.
- Voorkomen van dubbele encryptie.
- Foutafhandeling en herstelmogelijkheden.
- Bescherming van tijdelijke back-ups.
- Voorkomen van persoonsgegevens in migratielogs.

## 6. Opslaglocaties en gegevensstromen

Persoonsgegevens kunnen aanwezig zijn in:

- PostgreSQL-database.
- JSON-bronbestanden in de map data.
- SQL-importbestanden en importscripts.
- API-requests en API-responses.
- Applicatie- en foutlogs.
- Databaseback-ups en tijdelijke exportbestanden.
- Testbestanden en testresultaten.

De database is de primaire locatie voor veldversleuteling.

Voor de overige opslaglocaties moet worden vastgesteld
of echte persoonsgegevens aanwezig zijn en welke
aanvullende maatregelen nodig zijn.

Testgegevens mogen geen echte persoonsgegevens bevatten.

## 7. API-beveiliging en logging

Relevante controllers:

- ClientsController.cs
- SuppliersController.cs
- WarehousesController.cs
- OrdersController.cs
- ShipmentsController.cs

Encryptie in de database voorkomt niet automatisch dat
persoonsgegevens zichtbaar worden via API-responses.

Aanvullende maatregelen:

- Persoonsgegevens uitsluitend tonen aan bevoegde accounts.
- Geen persoonsgegevens opnemen in reguliere logs.
- Geen volledige request- of responsebody loggen wanneer
  deze persoonsgegevens bevat.
- Geen encryptiesleutels of API-keys loggen.
- Geen persoonsgegevens opnemen in foutmeldingen.
- HTTPS gebruiken voor gegevensoverdracht.

Deze maatregelen worden verder uitgewerkt in NFR-5.5.

## 8. Accounts en API-keys

In de onderzochte C#-backend is nog geen accountentiteit
aanwezig. Program.cs vermeldt dat authenticatie nog
niet is geïmplementeerd.

Het bestaande bestand data/user.json bevat:

- api_key
- app
- endpoint_access

API-keys zijn beveiligingsgevoelige gegevens en kunnen
gekoppeld zijn aan accounts.

De opslag van API-keys moet worden afgestemd met de
teamleden die verantwoordelijk zijn voor accounts,
RBAC en API-keybeheer.

Wanneer accounts worden toegevoegd, moet deze
inventarisatie worden uitgebreid met de nieuwe
persoonsgegevens.

## 9. Voorgestelde encryptiescope

| Entiteit | Aantal velden |
|---|---:|
| Client | 9 |
| Supplier | 8 |
| Warehouse | 9 |
| Order | 1 |
| Shipment | 1 |
| Totaal | 28 |

Dit is de voorgestelde scope voor veldversleuteling.

Zakelijke namen en vestigingsadressen zijn niet altijd
persoonsgegevens, maar worden uit voorzorg meegenomen.

De definitieve scope wordt vastgesteld in NFR-5.2,
na controle van functionele afhankelijkheden en
afstemming met het team.

## 10. Openstaande aandachtspunten

- Definitieve encryptiemethode en sleutelbeheer.
- Eisen rondom post-quantum readiness.
- Nieuwe accountmodellen en bijbehorende velden.
- Beveiliging van bestaande imports en back-ups.
- Eventuele persoonsgegevens in vrije tekstvelden.
- Afstemming met access audits en RBAC.
- Controle van de actuele PostgreSQL-database.

## 11. Conclusie

De belangrijkste persoonsgegevens binnen CargoHub
bevinden zich in de entiteiten Client, Supplier en
Warehouse.

Daarnaast kunnen Order en Shipment persoonsgegevens
bevatten.

Er zijn 28 velden voorgesteld voor versleuteling.
Deze inventarisatie vormt de basis voor het
encryptie- en sleutelbeheerontwerp van NFR-5.2.

Met deze inventarisatie is nog geen encryptie
geïmplementeerd en is GDPR-compliance nog niet
aangetoond.
