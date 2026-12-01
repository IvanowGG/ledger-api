using Ledger.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Data;

public sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<Budget> Budgets => Set<Budget>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(account =>
        {
            account.Property(a => a.Name).HasMaxLength(100);
            account.Property(a => a.Currency).HasMaxLength(3).IsFixedLength();
            account.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
            account.HasIndex(a => a.Name).IsUnique();
        });

        modelBuilder.Entity<Category>(category =>
        {
            category.Property(c => c.Name).HasMaxLength(60);
            category.Property(c => c.Color).HasMaxLength(7);
            category.Property(c => c.Kind).HasConversion<string>().HasMaxLength(10);
            category.HasIndex(c => new { c.Name, c.Kind }).IsUnique();
        });

        modelBuilder.Entity<Transaction>(transaction =>
        {
            transaction.Property(t => t.Description).HasMaxLength(200);
            transaction.Property(t => t.Notes).HasMaxLength(2000);
            transaction.Property(t => t.Type).HasConversion<string>().HasMaxLength(10);
            transaction.HasOne(t => t.Account)
                .WithMany(a => a.Transactions)
                .HasForeignKey(t => t.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            transaction.HasOne(t => t.Category)
                .WithMany()
                .HasForeignKey(t => t.CategoryId)
                .OnDelete(DeleteBehavior.SetNull);
            transaction.HasIndex(t => t.Date);
            transaction.HasIndex(t => new { t.AccountId, t.Date });
            transaction.HasIndex(t => new { t.CategoryId, t.Date });
            transaction.HasIndex(t => t.TransferId);
        });

        modelBuilder.Entity<Budget>(budget =>
        {
            budget.HasOne(b => b.Category)
                .WithMany()
                .HasForeignKey(b => b.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);
            budget.HasIndex(b => new { b.CategoryId, b.Month }).IsUnique();
        });
    }
}
