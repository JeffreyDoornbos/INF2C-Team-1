
using CargoHub.Api.Security;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Text.Json.Nodes;

namespace CargoHub.Api.Documentation;

/// <summary>
/// Voegt na de bestaande voorbeeldfilters authenticatie, rechten en 401/403 aan Swagger toe.
/// </summary>
public sealed class RbacOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath ?? "";
        var resource = path.Split('/').ElementAtOrDefault(2) ?? "";
        var management = AccessRules.ManagementResources.Contains(resource);

        // FR-7: alleen root mag blokkade-instellingen beheren.
        var blockageSettings =
            path.Contains("/blockage-settings", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/blockage-email-settings", StringComparison.OrdinalIgnoreCase);

        var accessDescription = blockageSettings
            ? "uitsluitend root"
            : resource == "access"
                ? "uitsluitend root (GET audits of performance)"
                : management
                    ? resource == "accounts"
                        ? "root beheert uitsluitend admins; admins beheren uitsluitend users. Rollen wijzigen is verboden. DELETE deactiveert account en alle sleutels; herhalen geeft 204"
                        : "root beheert sleutels van admins en eigen sleutels; admins beheren sleutels van users. Een user heeft hoogstens één actieve sleutel. POST geeft 409 als die al bestaat; PUT /{accountId}/replace vervangt atomair alle actieve sleutels. De nieuwe sleutel wordt slechts eenmaal getoond; GET toont alleen metadata"
                    : context.ApiDescription.HttpMethod is "GET" or "HEAD"
                        ? "root, admin en user"
                        : "root en admin";

        operation.Description += "\n\n**Toegang:** " + accessDescription
            + ", mits endpoint_access van de API-sleutel de actie toestaat.";

        operation.Responses ??= new OpenApiResponses();
        operation.Responses["401"] = new OpenApiResponse
        {
            Description = "API_KEY ontbreekt, is ongeldig of is ingetrokken; account is mogelijk inactief."
        };
        operation.Responses["403"] = new OpenApiResponse
        {
            Description = "De accountrol of sleutelrechten staan deze actie niet toe."
        };

        operation.Security = [new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(ApiKeyAuthenticationHandler.SchemeName, context.Document)] = []
        }];

        if (management && operation.RequestBody?.Content is { } content)
        {
            var sample = resource == "api_keys"
                ? """{"app":"CargoHub dashboard","endpoint_access":{"items":{"GET":true},"warehouses":{"GET":true}}}"""
                : context.ApiDescription.HttpMethod == "PUT"
                    ? """{"name":"Demo gebruiker","email":"demo@example.invalid","role":"admin","is_active":true}"""
                    : """{"name":"Demo gebruiker","email":"demo@example.invalid","role":"admin"}""";

            foreach (var media in content.Values)
                media.Example = JsonNode.Parse(sample);
        }
    }
}