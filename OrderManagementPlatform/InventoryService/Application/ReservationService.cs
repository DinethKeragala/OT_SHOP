using InventoryService.Domain;
using InventoryService.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InventoryService.Application;

/// <summary>
/// Use cases for stock reservations. Every operation is idempotent per order id, so the planned RabbitMQ
/// consumers (OrderCreated, release, confirm) can call these methods on redelivered messages.
/// </summary>
public sealed class ReservationService(InventoryDbContext db, TimeProvider clock, IOptions<ReservationOptions> options)
{
    private TimeSpan HoldFor => TimeSpan.FromMinutes(options.Value.HoldMinutes);

    /// <summary>
    /// Reserves every line for the order, or nothing. A repeat for the same order returns the existing reservation.
    /// Throws <see cref="InsufficientStockException"/> when the reservation is (or was) rejected.
    /// </summary>
    public async Task<ReserveResult> ReserveAsync(ReserveStockRequest request, CancellationToken ct)
    {
        var lines = Reservation.NormalizeLines(request.Lines.Select(l => (l.ProductId, l.Quantity)));

        return await db.RetryOnConflictAsync(async () =>
        {
            var existing = await db.Reservations.AsNoTracking().FirstOrDefaultAsync(r => r.OrderId == request.OrderId, ct);
            if (existing is not null)
                return Repeat(existing, lines);

            var productIds = lines.Select(l => l.ProductId).ToList();
            var stock = await db.StockItems
                .Where(s => productIds.Contains(s.ProductId))
                .ToDictionaryAsync(s => s.ProductId, ct);

            var outcome = Reservation.Place(request.OrderId, lines, stock, clock.UtcNowForDb(), HoldFor);

            // A rejected reservation is stored too, so a redelivered OrderCreated gets the same answer.
            db.Reservations.Add(outcome.Reservation);
            await db.SaveChangesAsync(ct);

            if (outcome.Reservation.Status == ReservationStatus.Rejected)
                throw new InsufficientStockException(
                    $"Not enough stock to reserve order {request.OrderId}. Nothing was reserved.", outcome.Shortfalls);

            return new ReserveResult(ReservationResponse.From(outcome.Reservation), Created: true);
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

    private Task<bool> ChangeAsync(
        Guid orderId, Action<Reservation, IReadOnlyDictionary<Guid, StockItem>, DateTime> change, CancellationToken ct) =>
        db.RetryOnConflictAsync(async () =>
        {
            var reservation = await db.Reservations.FirstOrDefaultAsync(r => r.OrderId == orderId, ct);
            if (reservation is null) return false;

            var productIds = reservation.Lines.Select(l => l.ProductId).ToList();
            var stock = await db.StockItems
                .Where(s => productIds.Contains(s.ProductId))
                .ToDictionaryAsync(s => s.ProductId, ct);

            change(reservation, stock, clock.UtcNowForDb());
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    private static ReserveResult Repeat(Reservation existing, IReadOnlyList<ReservationLine> requestedLines)
    {
        if (!existing.HasSameLines(requestedLines))
            throw new ConflictException(
                $"Order {existing.OrderId} already has a reservation with different lines.");

        if (existing.Status == ReservationStatus.Rejected)
            throw new InsufficientStockException(
                $"The reservation for order {existing.OrderId} was rejected earlier for insufficient stock.", []);

        return new ReserveResult(ReservationResponse.From(existing), Created: false);
    }
}
