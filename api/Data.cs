using Microsoft.EntityFrameworkCore;

namespace Aurora;

public record Merchant(int Id, string Name);
public record DemoUser(string Login, int MerchantId);
public record Terminal(int Id, int MerchantId, string Name);
public record Sale(string Id, int TerminalId, DateOnly Date, decimal Gross);
public record Receivable(string SaleId, int Installment, DateOnly Scheduled, DateOnly? Credited,
    decimal Net, bool Cancelled);

public sealed class AuroraDb(DbContextOptions<AuroraDb> options) : DbContext(options)
{
    public DbSet<Merchant> Merchants => Set<Merchant>();
    public DbSet<DemoUser> Users => Set<DemoUser>();
    public DbSet<Terminal> Terminals => Set<Terminal>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<Receivable> Receivables => Set<Receivable>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Merchant>().Property(x => x.Id).ValueGeneratedNever();
        model.Entity<Terminal>().Property(x => x.Id).ValueGeneratedNever();
        model.Entity<DemoUser>().HasKey(x => x.Login);
        model.Entity<DemoUser>().HasOne<Merchant>().WithMany().HasForeignKey(x => x.MerchantId);
        model.Entity<Terminal>().HasOne<Merchant>().WithMany().HasForeignKey(x => x.MerchantId);
        model.Entity<Sale>().HasOne<Terminal>().WithMany().HasForeignKey(x => x.TerminalId);
        model.Entity<Sale>().Property(x => x.Gross).HasPrecision(14, 2);
        model.Entity<Sale>().HasIndex(x => x.Date);
        model.Entity<Receivable>().HasKey(x => new { x.SaleId, x.Installment });
        model.Entity<Receivable>().HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId);
        model.Entity<Receivable>().Property(x => x.Net).HasPrecision(14, 2);
        model.Entity<Receivable>().HasIndex(x => x.Credited);
        model.Entity<Receivable>().HasIndex(x => x.Scheduled);

        model.Entity<Merchant>().HasData(new Merchant(1, "Café Horizonte"), new Merchant(2, "Papelaria Ipê"));
        model.Entity<DemoUser>().HasData(new DemoUser("cafe", 1), new DemoUser("papelaria", 2));
        model.Entity<Terminal>().HasData(new Terminal(11, 1, "Balcão"), new Terminal(12, 1, "Salão"),
            new Terminal(21, 2, "Caixa"), new Terminal(22, 2, "Vitrine"));
    }
}

public sealed class BusinessClock(TimeProvider time)
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);
}

public sealed class DemoData(AuroraDb db)
{
    public async Task EnsureDay(DateOnly day, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var (terminalId, gross) in new (int, decimal)[] { (11, 120), (12, 80), (21, 300), (22, 70) })
        {
            var id = $"demo-{day:yyyyMMdd}-{terminalId}";
            var credit = decimal.Round(gross * 0.48m, 2);
            var future = day.AddDays(2);
            var late = day.AddDays(-2);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Sales" ("Id", "TerminalId", "Date", "Gross")
                VALUES ({id}, {terminalId}, {day}, {gross}) ON CONFLICT DO NOTHING
                """, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Receivables" ("SaleId", "Installment", "Scheduled", "Credited", "Net", "Cancelled")
                VALUES ({id}, 1, {day}, {day}, {credit}, false),
                       ({id}, 2, {future}, NULL, {credit}, false)
                ON CONFLICT DO NOTHING
                """, ct);

            var olderId = id + "-anterior";
            var earlierSale = day.AddDays(-4);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Sales" ("Id", "TerminalId", "Date", "Gross")
                VALUES ({olderId}, {terminalId}, {earlierSale}, {gross}) ON CONFLICT DO NOTHING
                """, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Receivables" ("SaleId", "Installment", "Scheduled", "Credited", "Net", "Cancelled")
                VALUES ({olderId}, 1, {late}, NULL, {credit}, false),
                       ({olderId}, 2, {future}, NULL, {credit}, true)
                ON CONFLICT DO NOTHING
                """, ct);
        }
        await tx.CommitAsync(ct);
    }
}
