using CargoHub.Api.Services.Security;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CargoHub.Api.Data.Converters;

public sealed class PiiEncryptionConverter
    : ValueConverter<string, string>
{
    public PiiEncryptionConverter(
        IPiiEncryptionService encryptionService,
        string field)
        : base(
            value => encryptionService.Encrypt(value, field)!,
            value => encryptionService.Decrypt(value, field)!)
    {
    }
}
