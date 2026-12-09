namespace CargoHub.Api.Services;

public interface IEmailService
{
    Task SendAsync(
        string recipient,
        string subject,
        string text,
        CancellationToken cancellationToken);
}