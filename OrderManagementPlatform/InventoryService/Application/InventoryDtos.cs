using System.ComponentModel.DataAnnotations;
using InventoryService.Domain;

namespace InventoryService.Application;

public sealed record CreateStockItemRequest(
    Guid ProductId,
    [Range(0, int.MaxValue)] int Quantity);

/// <summary>Positive delta restocks, negative delta corrects (for example, damaged units).</summary>
public sealed record AdjustStockRequest(int Delta);

public sealed record StockItemResponse(
    Guid ProductId,
    int OnHand,
    int Reserved,
    int Available,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static StockItemResponse From(StockItem s) =>
        new(s.ProductId, s.OnHand, s.Reserved, s.Available, s.CreatedAt, s.UpdatedAt);
}

public sealed record ReservationLineRequest(
    Guid ProductId,
    [Range(1, int.MaxValue)] int Quantity);

public sealed record ReserveStockRequest(
    Guid OrderId,
    [Required, MinLength(1), MaxLength(Reservation.MaxLines)] IReadOnlyList<ReservationLineRequest> Lines);

public sealed record ReservationLineResponse(Guid ProductId, int Quantity);

public sealed record ReservationResponse(
    Guid Id,
    Guid OrderId,
    string Status,
    IReadOnlyList<ReservationLineResponse> Lines,
    DateTime? ExpiresAt,
    DateTime CreatedAt,
    DateTime UpdatedAt)
{
    public static ReservationResponse From(Reservation r) =>
        new(r.Id, r.OrderId, r.Status.ToString(),
            r.Lines.OrderBy(l => l.ProductId).Select(l => new ReservationLineResponse(l.ProductId, l.Quantity)).ToList(),
            r.ExpiresAt, r.CreatedAt, r.UpdatedAt);
}

/// <summary>
/// Created is false when the order already had a reservation (idempotent repeat).
/// Shortfalls lists the short lines of a reservation rejected just now; it is empty for a repeat.
/// </summary>
public sealed record ReserveResult(ReservationResponse Reservation, bool Created, IReadOnlyList<StockShortfall> Shortfalls)
{
    public bool IsRejected => Reservation.Status == nameof(ReservationStatus.Rejected);
}

public sealed class ReservationOptions
{
    public const string SectionName = "Reservations";

    /// <summary>How long a pending reservation holds stock before the expiry job releases it.</summary>
    public int HoldMinutes { get; set; } = 15;

    /// <summary>How often the expiry job looks for pending reservations past their expiry time.</summary>
    public TimeSpan ExpiryCheckInterval { get; set; } = TimeSpan.FromSeconds(30);
}
