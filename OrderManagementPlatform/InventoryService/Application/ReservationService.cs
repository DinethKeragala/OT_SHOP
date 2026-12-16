using Contracts.Inventory;
using InventoryService.Domain;
using InventoryService.Infrastructure;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using DomainShortfall = InventoryService.Domain.StockShortfall;

namespace InventoryService.Application;

/// <summary>
/// Use cases for stock reservations. Every operation is idempotent per order id, so the message handlers
/// (inventory.reserve / commit / release) can run them again for redelivered messages.
/// Replies to the saga (inventory.reserved, .reservation-failed, .reservation-expired) go into the outbox in the
/// same SaveChanges as the change they report.
/// </summary>
public sealed class ReservationService(InventoryDbContext db, TimeProvider clock, IOptions<ReservationOptions> options)
{
    private TimeSpan HoldFor => TimeSpan.FromMinutes(options.Value.HoldMinutes);

    /// <summary>
    /// Reserves every line for the order, or nothing (the reservation is then stored as Rejected).
    /// A repeat for the same order returns the stored reservation and sends its reply again.
    /// </summary>
    public async Task<ReserveResult> ReserveAsync(ReserveStockRequest request, CancellationToken ct)
    {
        var lines = Reservation.NormalizeLines(request.Lines.Select(l => (l.ProductId, l.Quantity)));

        return await db.RetryOnConflictAsync(async () =>
        {
            var now = clock.UtcNowForDb();
            var existing = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.OrderId == request.OrderId, ct);
            if (existing is not null)
            {
                if (!existing.HasSameLines(lines))
                    throw new ConflictException($"Order {existing.OrderId} already has a reservation with different lines.");

                // The orchestrator may have sent the command again because it never got the first reply.
                AddReply(existing, [], now);
                await db.SaveChangesAsync(ct);
                return new ReserveResult(ReservationResponse.From(existing), Created: false, []);
            }

            var productIds = lines.Select(l => l.ProductId).ToList();
            var stock = await db.StockItems
                .Where(s => productIds.Contains(s.ProductId))
                .ToDictionaryAsync(s => s.ProductId, ct);

            var outcome = Reservation.Place(request.OrderId, lines, stock, now, HoldFor);

            // A rejected reservation is stored too, so a redelivered command gets the same answer.
            db.Reservations.Add(outcome.Reservation);
            AddReply(outcome.Reservation, outcome.Shortfalls, now);
            await db.SaveChangesAsync(ct);

            return new ReserveResult(ReservationResponse.From(outcome.Reservation), Created: true, outcome.Shortfalls);
        }, ct);
    }

    public async Task<ReservationResponse?> GetAsync(Guid orderId, CancellationToken ct)
    {
        var reservation = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.OrderId == orderId, ct);
        return reservation is null ? null : ReservationResponse.From(reservation);
    }

    /// <summary>Order confirmed: the held units leave stock. Returns false if the order has no reservation.</summary>
    public Task<bool> CommitAsync(Guid orderId, CancellationToken ct) =>
        ChangeAsync(orderId, (r, stock, now) => r.Commit(stock, now), ct);

    /// <summary>Order cancelled: the held units become available again. Returns false if the order has no reservation.</summary>
    public Task<bool> ReleaseAsync(Guid orderId, CancellationToken ct) =>
        ChangeAsync(orderId, (r, stock, now) => r.Release(stock, now), ct);

    /// <summary>
    /// Releases pending reservations past their expiry time and tells the saga (inventory.reservation-expired).
    /// Returns how many expired. Each reservation is saved on its own, so one failure does not block the rest.
    /// </summary>
    public async Task<int> ExpireDueAsync(int maxCount, CancellationToken ct)
    {
        var now = clock.UtcNowForDb();
        var due = await db.Reservations.AsNoTracking()
            .Where(r => r.Status == ReservationStatus.Pending && r.ExpiresAt <= now)
            .OrderBy(r => r.ExpiresAt)
            .Select(r => r.OrderId)
            .Take(maxCount)
            .ToListAsync(ct);

        var expired = 0;
        foreach (var orderId in due)
        {
            var changed = await db.RetryOnConflictAsync(async () =>
            {
                var (reservation, stock) = await LoadAsync(orderId, ct);
                var time = clock.UtcNowForDb();
                if (reservation is null || !reservation.Expire(stock, time)) return false; // committed or released meanwhile

                db.AddToOutbox(new InventoryReservationExpired(orderId), time);
                await db.SaveChangesAsync(ct);
                return true;
            }, ct);
            db.ChangeTracker.Clear();
            if (changed) expired++;
        }
        return expired;
    }

    private Task<bool> ChangeAsync(
        Guid orderId, Action<Reservation, IReadOnlyDictionary<Guid, StockItem>, DateTime> change, CancellationToken ct) =>
        db.RetryOnConflictAsync(async () =>
        {
            var (reservation, stock) = await LoadAsync(orderId, ct);
            if (reservation is null) return false;

            change(reservation, stock, clock.UtcNowForDb());
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    private async Task<(Reservation? Reservation, Dictionary<Guid, StockItem> Stock)> LoadAsync(Guid orderId, CancellationToken ct)
    {
        var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == orderId, ct);
        if (reservation is null) return (null, []);

        var productIds = reservation.Lines.Select(l => l.ProductId).ToList();
        var stock = await db.StockItems
            .Where(s => productIds.Contains(s.ProductId))
            .ToDictionaryAsync(s => s.ProductId, ct);
        return (reservation, stock);
    }

    /// <summary>The saga's answer to inventory.reserve. Committed, released or expired reservations need no answer.</summary>
    private void AddReply(Reservation reservation, IReadOnlyList<DomainShortfall> shortfalls, DateTime now)
    {
        switch (reservation.Status)
        {
            case ReservationStatus.Pending:
                db.AddToOutbox(new InventoryReserved(reservation.OrderId,
                    new DateTimeOffset(reservation.ExpiresAt!.Value, TimeSpan.Zero)), now);
                break;
            case ReservationStatus.Rejected:
                db.AddToOutbox(new InventoryReservationFailed(reservation.OrderId,
                    shortfalls.Select(s => new Contracts.Inventory.StockShortfall(s.ProductId, s.Requested, s.Available)).ToList()),
                    now);
                break;
        }
    }
}
