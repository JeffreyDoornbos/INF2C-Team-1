
namespace CargoHub.Api.Services;

public interface IEmailService
{
    Task SendAsync(
        string recipient,
        string subject,
        string text,
        string idempotencyKey,
        CancellationToken cancellationToken);
}
