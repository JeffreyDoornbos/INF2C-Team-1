
# FR-1 – Paginering, datumfilters en sortering

## 1. Doel

FR-1 breidt de collectie-endpoints van de CargoHub API uit met paginering, datumfilters en sortering. Hierdoor kunnen clients grote datasets efficiënt en op een voorspelbare manier opvragen.

De bestaande filters en autorisatieregels van de endpoints blijven behouden.

## 2. Queryparameters

De relevante collectie-endpoints ondersteunen, waar van toepassing, de volgende queryparameters:

| Parameter | Beschrijving | Standaardwaarde |
|---|---|---|
| `page` | Het paginanummer dat wordt opgevraagd. | `1` |
| `size` | Het maximale aantal resultaten per pagina. | `20` |
| `from` | Begindatum van het datumfilter. | Geen filter |
| `to` | Einddatum van het datumfilter. | Geen filter |
| `sort` | Sorteerrichting: `asc` of `desc`. | Endpointafhankelijk |
| `sortBy` | Het veld waarop gesorteerd wordt. | Endpointafhankelijk |

Niet iedere endpoint ondersteunt alle parameters. De beschikbare datumvelden en sorteerbare velden verschillen per endpoint.

## 3. Paginering

Paginering gebruikt de parameters `page` en `size`.

De gedeelde standaardwaarden en grenzen zijn:

- `page` begint bij 1.
- De standaardwaarde van `page` is 1.
- De standaardwaarde van `size` is 20.
- `page` moet tussen 1 en 1.000.000 liggen.
- `size` moet tussen 1 en 100 liggen.

Voorbeeld:

```http
GET /api/v1/items?page=2&size=10
```

Dit verzoek vraagt de tweede pagina op met maximaal 10 resultaten.

Wanneer een geldige pagina buiten het beschikbare aantal resultaten valt, wordt een lege resultatenlijst teruggegeven.

## 4. Datumfilters

Endpoints die datumfilters ondersteunen, accepteren `from` en `to` als datums in het formaat `YYYY-MM-DD`.

Voorbeeld:

```http
GET /api/v1/items?from=2026-01-01&to=2026-01-31
```

De datumgrenzen zijn inclusief. De volledige kalenderdagen vallen binnen het filterbereik.

De API gebruikt UTC-daggrenzen bij de datumvergelijking. De concrete datumkolom waarop gefilterd wordt, verschilt per endpoint.

Een verzoek waarbij `from` later is dan `to` wordt afgewezen.

## 5. Sortering

Sortering gebruikt de parameters `sort` en `sortBy`.

Toegestane waarden voor `sort`:

- `asc`: oplopend.
- `desc`: aflopend.

Voorbeeld:

```http
GET /api/v1/items?sort=desc&sortBy=updatedAt
```

De toegestane waarden voor `sortBy` worden per endpoint bepaald door een whitelist in de controller. Niet-toegestane velden worden afgewezen. Hierdoor wordt voorkomen dat clients willekeurige databasevelden als sorteerveld kunnen gebruiken.

Bij sorteringen waarbij meerdere records dezelfde waarde hebben, wordt waar geïmplementeerd een aanvullende ID-sortering gebruikt om de resultaten voorspelbaar te houden.

## 6. Combineren van parameters

Paginering, datumfilters en sortering kunnen binnen endpoints die deze parameters ondersteunen gecombineerd worden.

Voorbeeld:

```http
GET /api/v1/items?page=2&size=5&from=2026-01-01&to=2026-01-31&sort=desc&sortBy=updatedAt
```

De API past de filters en sortering toe voordat de gevraagde pagina wordt geselecteerd.

Bestaande endpointfilters, zoals filters op itemgroep, itemtype, leverancier of klant, blijven waar van toepassing beschikbaar.

## 7. Validatie en foutafhandeling

Ongeldige queryparameters leiden tot een HTTP 400 Bad Request wanneer de endpointvalidatie de invoer afwijst.

Voorbeelden:

- `page` kleiner dan 1 of groter dan 1.000.000.
- `size` kleiner dan 1 of groter dan 100.
- `from` later dan `to`.
- Een ongeldige sorteerrichting.
- Een niet-toegestaan sorteerveld.

De foutmelding geeft aan welke parameter ongeldig is.

## 8. Verschil met Access Audits

Het Access Audits-endpoint (`GET /api/v2/access/audits`) heeft afzonderlijke queryregels en limieten.

Daar gelden onder andere:

- `from` en `to` zijn verplichte ISO-8601-tijdstippen.
- Standaard `page` is 1.
- Standaard `size` is 50.
- Maximum `size` is 200.
- De opgevraagde periode mag maximaal 31 dagen bedragen.
- Alleen geautoriseerde root-accounts met de vereiste API-sleutel en scope mogen het endpoint gebruiken.

De specifieke documentatie staat in [NFR-3.4 – Audit endpoint](NFR-3.4-audit-endpoint.md).

## 9. Geautomatiseerde tests

De FR-1-functionaliteit wordt getest met geautomatiseerde API-tests.

De tests controleren onder andere:

- Paginering en paginagrenzen.
- Lege resultaten.
- Datumfilters en datumgrenzen.
- Ongeldige datumbereiken.
- Oplopende en aflopende sortering.
- Ongeldige sorteerrichtingen en sorteervelden.
- Combinaties van filters, sortering en paginering.
- Behoud van bestaande endpointfilters.

Aanvullende handmatige endpointcontroles worden uitgevoerd via Swagger.
