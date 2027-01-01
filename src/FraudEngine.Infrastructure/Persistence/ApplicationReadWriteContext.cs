using Microsoft.EntityFrameworkCore;

namespace FraudEngine.Infrastructure.Persistence;

/// <summary>Backed by the write connection string / role. Used for ingesting evaluated transactions and fraud cases.</summary>
public sealed class ApplicationReadWriteContext(DbContextOptions<ApplicationReadWriteContext> options)
    : ApplicationDbContextBase(options);
