using System.Net.Http.Headers;
using System.Text.Json;
using CartService.Application;

namespace CartService.Infrastructure;

/// <summary>
/// Places orders through OrderService's API (POST /api/orders) with the customer's own access token, so OrderService
/// sees the customer, not CartService, as the caller (ADR-0014).
/// </summary>
internal sealed class OrderPlacementClient(HttpClient http, ILogger<OrderPlacementClient> logger) : IOrderPlacement
{
    private sealed record PlaceOrderLine(Guid ProductId, int Quantity);
    private sealed record PlaceOrderRequest(IReadOnlyList<PlaceOrderLine> Lines);

    public async Task<PlacedOrder> PlaceAsync(
        IReadOnlyList<(Guid ProductId, int Quantity)> lines, string authorization, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/orders")
        {
            Content = JsonContent.Create(new PlaceOrderRequest(lines.Select(l => new PlaceOrderLine(l.ProductId, l.Quantity)).ToList())),
        };
        request.Headers.Authorization = AuthenticationHeaderValue.Parse(authorization);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("OrderService could not be reached: {Error}", ex.Message);
            throw new OrderServiceUnavailableException("OrderService is not available. Your cart was kept; try again later.", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            var status = (int)response.StatusCode;

            if (status is >= 400 and < 500)
                throw new OrderRejectedException(status, body, response.Content.Headers.ContentType?.ToString());
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("OrderService answered {Status} to a checkout.", status);
                throw new OrderServiceUnavailableException("OrderService could not place the order. Your cart was kept; try again later.");
            }

            var order = JsonSerializer.Deserialize<JsonElement>(body);
            return new PlacedOrder(order.GetProperty("id").GetGuid(), order);
        }
    }
}
