using System.Text.Json.Nodes;
using CargoHub.Api.Domain;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace CargoHub.Api.Documentation;

// Keep presentation examples separate from controllers and database behavior.
public sealed class DemoOperationFilter : IOperationFilter, IDocumentFilter
{
    private static readonly Dictionary<string, (string Label, Type Model)> Resources = new()
    {
        ["warehouses"] = ("Magazijnen", typeof(Warehouse)),
        ["locations"] = ("Locaties", typeof(Location)),
        ["items"] = ("Artikelen", typeof(Item)),
        ["inventories"] = ("Voorraad", typeof(Inventory)),
        ["item_groups"] = ("Artikelgroepen", typeof(ItemGroup)),
        ["item_lines"] = ("Artikellijnen", typeof(ItemLine)),
        ["item_types"] = ("Artikeltypen", typeof(ItemType)),
        ["suppliers"] = ("Leveranciers", typeof(Item)),
        ["clients"] = ("Klanten", typeof(Client)),
        ["orders"] = ("Orders", typeof(Order)),
        ["shipments"] = ("Zendingen", typeof(Shipment)),
        ["transfers"] = ("Transfers", typeof(Transfer))
    };

    public static string TagFor(string path)
    {
        var resource = path.Split('/').ElementAtOrDefault(2) ?? path;
        if (resource is "accounts" or "api_keys") return "Accounts en API-sleutels - Jeffrey";
        return Resources.TryGetValue(resource, out var entry)
            ? $"{entry.Label} - {GroupAuthorFor(resource)}" : resource;
    }

    private static bool IsClassification(string resource) =>
        resource is "item_groups" or "item_lines" or "item_types";

    private static string GroupAuthorFor(string resource) =>
        IsClassification(resource) ? "Jeffrey"
        : resource is "accounts" or "api_keys" ? "Jeffrey"
        : resource is "clients" or "suppliers" or "orders" ? "Ihssane"
        : resource is "shipments" or "transfers" ? "Anmol" : "Artur";

    private static string? AuthorFor(string? controller) => controller switch
    {
        "ItemGroupsController" or "ItemLinesController" or "ItemTypesController" => "Jeffrey Doornbos",
        "AccountsController" or "ApiKeysController" => "Jeffrey Doornbos",
        "ClientsController" or "SuppliersController" or "OrdersController" or "OrderItemsController" => "Ihssane",
        "ShipmentsController" or "TransfersController" => "Anmol Haribhajan",
        "WarehousesController" or "LocationsController" or "ItemsController" or "InventoriesController" => "Artur",
        _ => null
    };

    public void Apply(OpenApiDocument document, DocumentFilterContext context)
    {
        foreach (var resource in Resources.Keys)
        {
            var tag = document.Tags?.OfType<OpenApiTag>()
                .SingleOrDefault(tag => tag.Name == TagFor("api/v1/" + resource));

            if (tag is null) continue;

            tag.Description = IsClassification(resource)
                ? "CRUD omgezet door Jeffrey Doornbos. De gekoppelde GET /{id}/items-route is geïmplementeerd door Artur."
                : resource == "suppliers"
                    ? "CRUD geïmplementeerd door Ihssane. De gekoppelde GET /{id}/items-route is geïmplementeerd door Artur."
                    : $"Endpoints geïmplementeerd door {GroupAuthorFor(resource)}.";
        }
    }

    private static void ConfigureParameters(OpenApiOperation operation, string method)
    {
        var parameters = operation.Parameters?
            .OfType<OpenApiParameter>()
            .ToList() ?? [];

        var queryOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["page"] = 0,
            ["size"] = 1,
            ["from"] = 2,
            ["to"] = 3,
            ["sort"] = 4,
            ["sortBy"] = 5
        };

        foreach (var parameter in parameters)
        {
            if (parameter.In == ParameterLocation.Path)
            {
                parameter.Example = JsonValue.Create(
                    method is "PUT" or "DELETE" ? 900001 : 1);

                parameter.Description =
                    "ID van het record. Gebruik een bestaand ID uit de GET-lijst, of 900001 voor je eigen demorecord.";
            }
            else if (parameter.In == ParameterLocation.Query)
            {

                switch (parameter.Name)
                {
                    case "page":
                        parameter.Description =
                            "Paginanummer dat je wilt ophalen. Begint bij 1. Standaard: 1.";
                        break;

                    case "size":
                        parameter.Description =
                            "Aantal resultaten per pagina. Toegestaan: 1 t/m 100. Standaard: 20.";
                        break;

                    case "from":
                        parameter.Description =
                            "Begindatum van het datumfilter (YYYY-MM-DD). De begindatum telt mee.";
                        break;

                    case "to":
                        parameter.Description =
                            "Einddatum van het datumfilter (YYYY-MM-DD). De einddatum telt mee.";
                        break;

                    case "sort":
                        parameter.Description =
                            "Sorteerrichting: asc voor oplopend of desc voor aflopend. Standaard: asc.";
                        break;

                    case "sortBy":
                        parameter.Description =
                            "Naam van het veld waarop de resultaten worden gesorteerd. De toegestane velden verschillen per endpoint.";
                        break;

                    case "item_line":
                        parameter.Description =
                            "Filter de resultaten op het ID van de artikelregel.";
                        break;

                    case "item_group":
                        parameter.Description =
                            "Filter de resultaten op het ID van de artikelgroep.";
                        break;

                    case "item_type":
                        parameter.Description =
                            "Filter de resultaten op het ID van het artikeltype.";
                        break;

                    case "supplier":
                        parameter.Description =
                            "Filter de resultaten op het ID van de leverancier.";
                        break;

                    default:
                        parameter.Description =
                            "Optioneel filter. Meerdere filters worden gecombineerd (EN). Laat leeg om niet te filteren.";
                        break;
                }
            }

        }

        // Reorder query parameters while preserving the positions of path parameters.
        var orderedQueries = parameters
            .Where(p => p.In == ParameterLocation.Query)
            .OrderBy(p => queryOrder.TryGetValue(p.Name ?? "", out var order) ? order : 100)
            .ToList();

        var queryIndex = 0;

        for (var i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].In == ParameterLocation.Query)
                parameters[i] = orderedQueries[queryIndex++];
        }

        if (operation.Parameters is not null)
        {
            operation.Parameters.Clear();

            foreach (var parameter in parameters)
                operation.Parameters.Add(parameter);
        }
    }

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath!.Split('?')[0];
        var controller = context.MethodInfo.DeclaringType?.Name;
        var author = AuthorFor(controller);
        var attribution = author is null ? "" : $"**Gemaakt door: {author}.**\n\n";
        var method = context.ApiDescription.HttpMethod!;

        // Apply parameter descriptions and ordering to all operations,
        // including controllers with specialized documentation below.
        ConfigureParameters(operation, method);

        operation.Description = attribution + operation.Description;

        if (controller is "ShipmentsController" or "TransfersController")
        {
            MovementDocumentation.Apply(operation, context);
            return;
        }

        // These merged controllers retain their own generated request/response schemas.
        // In particular, supplier CRUD must not receive the Item examples of /suppliers/{id}/items.
        if (controller is "ClientsController" or "SuppliersController" or "OrdersController" or "OrderItemsController")
            return;

        var segments = path.Split('/');
        var resource = segments.ElementAtOrDefault(2);

        if (resource is null || !Resources.TryGetValue(resource, out var entry))
            return;

        var (label, model) = entry;

        // FR-7: Swagger-voorbeeld voor blokkade-instellingen.
        if (path.EndsWith("/blockage-settings", StringComparison.OrdinalIgnoreCase)
            && method == "PUT")
        {
            operation.OperationId = context.MethodInfo.Name;
            operation.Summary = "Magazijnen: FR-7 blokkade-instellingen wijzigen";
            operation.Description = attribution
                + "Stel per magazijn de maximale blokkadeduur in minuten in voor orders, zendingen en transfers. "
                + "Alleen de root-rol mag deze instellingen wijzigen. Alle waarden moeten minimaal 1 zijn.";

            var example = JsonNode.Parse("""
            {
                "order_blockage_threshold_minutes": 30,
                "shipment_blockage_threshold_minutes": 60,
                "transfer_blockage_threshold_minutes": 45
            }
            """)!;

            if (operation.RequestBody?.Content is not null)
            {
                foreach (var media in operation.RequestBody.Content.Values)
                    media.Example = example.DeepClone();
            }

            return;
        }

        var classification = IsClassification(resource);
        var nested = segments.Length > 4 && resource != "inventories";
        var collection = segments.Length == 3;
        var obsoleteInventory = resource == "inventories" && segments.Length == 4;

        operation.OperationId = context.MethodInfo.Name;
        operation.Summary = $"{label}: " + (method switch
        {
            "POST" when resource == "inventories" => "voorraad toevoegen of bijwerken",
            "POST" => "aanmaken",
            "PUT" => "wijzigen",
            "DELETE" => "verwijderen",
            _ when obsoleteInventory => "oude ID-route (altijd 404)",
            _ when nested && path.EndsWith("/totals") => "voorraadtotalen berekenen",
            _ when nested && path.EndsWith("/items") => classification ? "gekoppelde artikel-ID's ophalen" : "artikelen ophalen",
            _ when nested && path.EndsWith("/locations") => "gekoppelde locaties ophalen",
            _ when nested => "voorraadregels ophalen",
            _ when collection => "lijst ophalen",
            _ => "één record ophalen"
        });

        operation.Description = attribution + "Voorbeelden zijn fictief en gebruiken snake_case-veldnamen. ";
        operation.Responses = new OpenApiResponses();

        if (obsoleteInventory)
        {
            operation.Deprecated = true;
            operation.Description += "Voorraad heeft geen los ID. Gebruik /api/v1/inventories/{itemId}/{locationId}.";
            AddResponse("404", "Deze oude route retourneert altijd 404.");
            return;
        }

        if (method == "GET")
        {
            Type responseType = model;
            JsonNode example = Sample(resource, false);

            if (nested && path.EndsWith("/totals"))
            {
                responseType = typeof(InventoryTotalsExample);
                example = JsonNode.Parse("""{"total_expected":3,"total_ordered":2,"total_allocated":1,"total_available":9}""")!;
                operation.Description += "total_available is de som van quantity_on_hand min quantity_allocated. ";
            }
            else if (nested && path.EndsWith("/items") && classification)
            {
                responseType = typeof(int[]);
                example = JsonNode.Parse("[1,2,3]")!;
                operation.Description += "Dit antwoord bevat alleen artikel-ID's. Een onbekende classificatie geeft een lege lijst. ";
            }
            else if (collection || nested)
            {
                var child = nested
                    ? segments[^1] switch
                    {
                        "locations" => "locations",
                        "inventory" => "inventories",
                        _ => "items"
                    }
                    : resource;

                responseType = Resources[child].Model.MakeArrayType();
                example = new JsonArray(Sample(child, false));
                operation.Description += "Geen resultaten geeft een lege JSON-array. ";
            }

            AddResponse("200", classification && !collection && !nested
                ? "Record gevonden. Onbekend ID geeft ook 200 met JSON null."
                : "Gegevens opgehaald.", responseType, example);

            if (!collection && !classification && resource != "suppliers")
                AddResponse("404", "Het record bestaat niet.");

            if (operation.Parameters?.Any(parameter => parameter.In == ParameterLocation.Query) == true)
                AddResponse("400", "Een opgegeven filter moet een geheel getal zijn.",
                    typeof(Microsoft.AspNetCore.Mvc.ValidationProblemDetails));
        }
        else
        {
            operation.Description += "Deze aanvraag wijzigt de aangesloten database. ";

            if (method is "POST" or "PUT")
            {
                var body = Sample(resource, true);

                if (method == "PUT")
                {
                    if (body["name"] is not null) body["name"] = "Demo gewijzigd";
                    if (body["description"] is not null) body["description"] = "Gewijzigd tijdens de presentatie";
                }

                foreach (var media in operation.RequestBody!.Content!.Values)
                    media.Example = body.DeepClone();

                operation.Description += "created_at en updated_at hoef je niet mee te sturen. De server beheert deze tijdstippen; PUT behoudt created_at. ";

                if (method == "PUT")
                    operation.Description += "Het pad bepaalt het record. PUT vervangt de wijzigbare velden; stuur alle benodigde velden mee. ";

                if (resource == "items")
                    operation.Description += "commodity_code is momenteel tekst: gebruik aanhalingstekens. item_group_id, item_line_id, item_type_id en supplier_id moeten bestaan. ";

                if (resource == "locations")
                    operation.Description += "warehouse_id moet bestaan. ";

                if (resource == "inventories")
                    operation.Description += "item_id en location_id moeten bestaan. Hoeveelheden zijn niet negatief en quantity_allocated mag niet groter zijn dan quantity_on_hand. POST werkt een bestaande combinatie bij. ";

                AddResponse("400", "Ongeldige JSON, verkeerd datatype of ontbrekende verplichte body/tekstvelden.",
                    typeof(Microsoft.AspNetCore.Mvc.ValidationProblemDetails));
            }

            var status = method == "POST" ? "201" : "200";
            var returnsObject = !classification && method != "DELETE";

            AddResponse(status, returnsObject ? "Opgeslagen record." : "Geslaagd, lege responsebody.",
                returnsObject ? model : null, returnsObject ? Sample(resource, false) : null);

            if (classification)
            {
                if (method != "POST")
                    operation.Description += "Een onbekend ID geeft 200 zonder wijziging. ";

                if (method is "POST" or "DELETE")
                    AddResponse("409", method == "POST"
                        ? "Dit ID bestaat al."
                        : "De classificatie wordt nog gebruikt door artikelen.",
                        typeof(Microsoft.AspNetCore.Mvc.ProblemDetails));
            }
            else
            {
                if (method != "POST")
                    AddResponse("404", "Het record bestaat niet.");

                AddResponse("500",
                    "Huidige beperking: databaseconflicten of constraintfouten worden nog niet gecontroleerd afgehandeld.");
            }
        }

        void AddResponse(string code, string description, Type? type = null, JsonNode? example = null)
        {
            var response = new OpenApiResponse { Description = description };
            var problem = type is not null
                && typeof(Microsoft.AspNetCore.Mvc.ProblemDetails).IsAssignableFrom(type);

            if (problem)
            {
                example = new JsonObject
                {
                    ["status"] = int.Parse(code),
                    ["title"] = description
                };

                if (code == "400")
                    example["errors"] = new JsonObject
                    {
                        ["$"] = new JsonArray("De JSON-body kan niet worden verwerkt.")
                    };
            }

            if (type is not null)
            {
                response.Content = new Dictionary<string, OpenApiMediaType>
                {
                    [problem ? "application/problem+json" : "application/json"] = new()
                    {
                        Schema = context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository),
                        Example = example
                    }
                };
            }

            operation.Responses[code] = response;
        }
    }

    private static JsonObject Sample(string resource, bool request)
    {
        var json = resource switch
        {
            "warehouses" => """{"id":900001,"code":"DEMO-WH","name":"Demo magazijn","address":"Voorbeeldstraat 1","city":"Rotterdam","zip_code":"3000AA","province":"Zuid-Holland","country":"NL","contact_name":"Demo contact","contact_phone":"0100000000","contact_email":"demo@example.com"}""",
            "locations" => """{"id":900001,"warehouse_id":1,"code":"DEMO-A-01","name":"Demo opslaglocatie"}""",
            "items" or "suppliers" => """{"id":900001,"code":"DEMO-ITEM","description":"Demo artikel","barcode":"1234567890123","model_number":"DEMO-01","commodity_code":"123456","unit_weight":1.5,"item_line_id":1,"item_group_id":1,"item_type_id":1,"min_purchase_qty":1,"case_size":1,"packaging_type":"Box","order_multiple":1,"supplier_id":1,"supplier_sku":"DEMO-SKU"}""",
            "inventories" => """{"item_id":900001,"location_id":900001,"quantity_on_hand":10,"quantity_expected":3,"quantity_ordered":2,"quantity_allocated":1}""",
            _ => """{"id":900001,"name":"Demo classificatie","description":"Aangemaakt tijdens de presentatie"}"""
        };

        var sample = JsonNode.Parse(json)!.AsObject();

        if (!request)
        {
            if (sample.ContainsKey("id")) sample["id"] = 1;

            if (resource == "inventories")
            {
                sample["item_id"] = 1;
                sample["location_id"] = 1;
            }

            sample["created_at"] = "2026-11-02T10:00:00Z";
            sample["updated_at"] = "2026-11-02T10:00:00Z";
        }

        return sample;
    }

    // Documents the anonymous object returned by ItemsController without changing it.
    private sealed record InventoryTotalsExample(
        int TotalExpected,
        int TotalOrdered,
        int TotalAllocated,
        int TotalAvailable);
}
