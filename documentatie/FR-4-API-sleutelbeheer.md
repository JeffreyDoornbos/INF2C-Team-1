# FR-4 - API-sleutelbeheer

Jeffrey Doornbos - 7 december 2026. Kaarten #89, #90, #91 en #92.

## Gedrag en beheerscope

Root beheert sleutels van admins en eigen sleutels. Admins beheren sleutels van users. Users mogen geen sleutels beheren. Zowel de accountrol, het doelaccount als `endpoint_access` van de aanroepende sleutel worden gecontroleerd. De FR-3-accountrollen zijn niet via de API te wijzigen.

Een **user heeft maximaal één actieve sleutel**. Een tweede POST geeft 409 zonder de bestaande toegang te wijzigen. Vervangen is een expliciete PUT: alle actieve sleutels van het doelaccount worden ingetrokken en één nieuwe wordt uitgegeven binnen dezelfde transactie. Admin- en root-accounts behouden ondersteuning voor meerdere sleutels, bijvoorbeeld voor verschillende apps en veilige root-rotatie.

De bestaande beveiligingskeuzes blijven gelden: cryptografisch willekeurige sleutels, uitsluitend SHA-256-hashes in PostgreSQL, de nieuwe sleutel alleen in de uitgifte- of vervangingsresponse en `Cache-Control: no-store`. Metadata bevat geen sleutel of hash. Dit zijn technische keuzes, geen aanvullende PO-besluiten. Er is geen vervaldatum ingevoerd.

`app` is een verplicht label van 1-120 tekens. `endpoint_access` bevat bekende resources of `*`, met bekende hoofdlettergevoelige HTTP-methoden of `*` en booleanrechten. Specifieke resource-/methoderegels gaan voor de wildcard. De scope kan nooit de accountrol verruimen: een user met `POST:true` mag nog steeds niet schrijven. Beheerders stellen de scope van hun toegestane doelaccounts in.

## Endpoints

Onder V2 zijn dit de routes; lokaal blijft de standaardversie v1 configureerbaar.

| Methode en route | Betekenis | Statuscodes |
|---|---|---|
| `GET /api/v2/api_keys/{accountId}` | Alle sleutelmetadata van het account, inclusief ingetrokken sleutels | 200, 401, 403, 404 |
| `POST /api/v2/api_keys/{accountId}` | Nieuwe sleutel; weigert een tweede actieve user-key | 201, 400, 401, 403, 404, 409 |
| `PUT /api/v2/api_keys/{accountId}/replace` | Alle actieve sleutels atomair vervangen door één nieuwe | 201, 400, 401, 403, 404, 409 |
| `DELETE /api/v2/api_keys/{id}` | Sleutel intrekken; opnieuw intrekken geeft ook 204 | 204, 401, 403, 404, 409 |

400: ongeldige JSON/app/scope. 401: sleutel ontbreekt, is ongeldig/ingetrokken of account is inactief. 403: rol, doelaccounttype of sleutelrechten staan de actie niet toe. 404: onbekend account of sleutel-ID. 409: user heeft al een actieve sleutel bij POST, doelaccount is inactief bij uitgifte/vervanging, of de actie zou de gebruikte root-sleutel zelf intrekken.

Voorbeeld voor POST en PUT:

```json
{
  "app": "CargoHub scanner",
  "endpoint_access": { "items": { "GET": true }, "warehouses": { "GET": true } }
}
```

201 bevat `id`, `account_id`, `app`, `api_key`, `endpoint_access` en `created_at`. Bewaar `api_key` direct veilig; de server kan hem later niet teruggeven. Een mislukte of verloren vervangingsresponse kun je als bevoegde admin opnieuw vervangen. Gelijktijdige vervangingen slagen na elkaar; uitsluitend de laatst gecommitte sleutel blijft geldig.

Root-rotatie: maak met POST eerst een extra eigen root-sleutel, controleer die en trek met die nieuwe sleutel de oude in. Eigen vervanging/intrekking met de gebruikte root-sleutel geeft bewust 409 om onbedoelde uitsluiting te voorkomen.

## PostgreSQL en soft delete

Migratie `20261207120000_EnforceSingleUserApiKey` behoudt bij bestaande users met meerdere actieve sleutels de nieuwste op `created_at DESC, id DESC`. Oudere sleutels worden ingetrokken; rijen, hashes en relaties blijven bewaard. **Bij uitrollen moeten apps die zo'n oudere sleutel gebruiken een nieuwe sleutel krijgen.** De migratie is getest op wegwerpdatabases; de VPS wordt hiermee niet automatisch gewijzigd.

Een PostgreSQL-trigger bewaakt actieve user-keys bij inserts en wijzigingen aan `account_id`/`is_active`. Accountwrites en sleutelbeheer nemen hetzelfde account-rijslot. Vervanging slaat intrekking vóór nieuwe uitgifte op, binnen één transactie; bij een fout worden beide teruggedraaid. De sleutelregel wordt hierdoor ook voor directe key-writes afgedwongen. Rollen blijven uitsluitend via het bestaande model en de vaste beheerworkflow gebruikt; directe handmatige rolwijzigingen vallen buiten deze API-workflow.

FR-3-soft-delete trekt alle sleutels in. Vervanging van een inactief account geeft 409. Heractiveren herstelt geen oude sleutels. Een rollback van de migratie verwijdert de trigger, maar activeert nooit ingetrokken sleutels opnieuw.

Authenticatie leest status bij ieder nieuw request. Een request dat al geautoriseerd was vóór een intrekking kan nog afronden; vanaf de volgende authenticatie wordt de oude sleutel geweigerd.

## Logging en tests

Geen request-/responsebodies of API_KEY-headers worden gelogd. EF/Npgsql parameterlogging en sensitive-data logging blijven uit. Standaard hosting-requestdiagnostiek wordt tot Warning beperkt omdat deze anders ruwe querystrings met verkeerd aangeleverde sleutels kan loggen. Sleutels horen uitsluitend in de header en niet in URLs. Deze wijziging introduceert geen apart auditlogformaat; koppeling met de afzonderlijke auditfeature moet hetzelfde beleid behouden.

38 nieuwe integratiecases testen de 27 actor/doel/actie-combinaties, volledige lifecycle, scopes, 401/403/409, gelijktijdige uitgifte/vervanging, combinatie met soft delete, rollback na geforceerde insertfout, databasebewaking, migratie van bestaande dubbele sleutels, root-rotatie en loglekken. Bestaande FR-2/FR-3- en encryptietests blijven behouden.

De volledige suite geeft 518 geslaagde tests: 351 unit en 167 integratie. Negen aanvullende GDPR-databasecases worden overgeslagen wegens hun afzonderlijke configuratie; de encrypted-RBAC-integratietest draait wel. Testresultaten en coverage worden door GitHub Actions opgeslagen. Zie de [Swagger-demo](SprintReview/2026-12-07/Jeffrey/LEESMIJ.md) voor de presentatie en het lokale HTTP-script.
