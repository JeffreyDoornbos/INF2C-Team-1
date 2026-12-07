using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CargoHub.Api.Data;

public sealed class PiiModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime)
    {
        if (context is CargoHubDbContext cargoHubContext)
        {
            return (
                context.GetType(),
                cargoHubContext.EncryptionService,
                designTime
            );
        }

        return (context.GetType(), designTime);
    }

    public object Create(DbContext context)
    {
        return Create(context, false);
    }
}
