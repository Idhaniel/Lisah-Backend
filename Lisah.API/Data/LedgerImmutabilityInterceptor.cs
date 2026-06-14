using Lisah.API.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Lisah.API.Data
{

    /// <summary>
    /// Makes <see cref="LedgerEntryEntity"/> append-only from the application's side: rows can be
    /// inserted, never deleted, and only the lifecycle fields (Outcome, SettledAt) may be updated.
    /// Any attempt to change a financial field, or to delete a posting, throws before it reaches the DB.
    ///
    /// This stops application bugs from corrupting the ledger. It is NOT protection against someone
    /// with direct database write access — for that you also need DB-level controls (see the notes).
    /// </summary>
    public sealed class LedgerImmutabilityInterceptor : SaveChangesInterceptor
    {
        private static readonly HashSet<string> MutableProps = new(StringComparer.Ordinal) { nameof(LedgerEntryEntity.Outcome), nameof(LedgerEntryEntity.SettledAt) };

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Validate(eventData);
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            Validate(eventData);
            return base.SavingChangesAsync(eventData, result, ct);
        }

        private static void Validate(DbContextEventData eventData)
        {
            var ctx = eventData.Context;
            if (ctx is null) return;

            foreach (var entry in ctx.ChangeTracker.Entries<LedgerEntryEntity>())
            {
                switch (entry.State)
                {
                    case EntityState.Deleted:
                        throw new InvalidOperationException("Ledger entries are append-only and cannot be deleted.");

                    case EntityState.Modified:
                        foreach (PropertyEntry p in entry.Properties)
                        {
                            if (p.IsModified && !MutableProps.Contains(p.Metadata.Name))
                                throw new InvalidOperationException(
                                    $"Ledger entry field '{p.Metadata.Name}' is immutable. Post a new entry instead.");
                        }
                        break;
                }
            }
        }
    }
}


