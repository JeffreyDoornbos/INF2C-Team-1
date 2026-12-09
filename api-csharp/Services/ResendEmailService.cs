
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace CargoHub.Api.Services;

public sealed class ResendEmailService(
    HttpClient httpClient,
    IConfiguration configuration) : IEmailService
{
    public async Task SendAsync(
        string recipient,
        string subject,
        string text,
        CancellationToken cancellationToken)
    {
        var apiKey = configuration["Resend:ApiKey"];
        var fromEmail = configuration["Resend:FromEmail"];

        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException(
                "Resend API key is not configured.");

        if (string.IsNullOrWhiteSpace(fromEmail))
            throw new InvalidOperationException(
                "Resend sender address is not configured.");

        if (string.IsNullOrWhiteSpace(recipient))
            throw new ArgumentException(
                "Recipient is required.",
                nameof(recipient));

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://api.resend.com/emails");

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey);

        request.Headers.UserAgent.ParseAdd("CargoHub/1.0");

        request.Content = JsonContent.Create(new
        {
            from = fromEmail,
            to = new[] { recipient },
            subject,
            text
        });

        using var response = await httpClient.SendAsync(
            request,
            cancellationToken);

        response.EnsureSuccessStatusCode();
    }
}
