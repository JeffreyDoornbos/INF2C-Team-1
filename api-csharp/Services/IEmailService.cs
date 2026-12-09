
namespace CargoHub.Api.Services;

public interface IEmailService
{
    Task SendAsync(
        string subject,
        string text,
        CancellationToken cancellationToken);
}
