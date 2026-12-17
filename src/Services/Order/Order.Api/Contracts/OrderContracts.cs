using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using ShopScale.OrderService.Domain;

namespace ShopScale.OrderService.Contracts;

public record CheckoutResponse(Guid OrderId, string Status);

public record OrderLineResponse(Guid ProductId, string Name, int Qty, long UnitPriceCents, long LineTotalCents);

public record OrderResponse(
    Guid Id,
    string Status,
    string? CancelReason,
    long TotalCents,
    string Currency,
    IReadOnlyList<OrderLineResponse> Lines,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static OrderResponse From(Order o) => new(
        o.Id, o.Status.ToString(), o.CancelReason, o.TotalCents, o.Currency,
        o.Lines.Select(l => new OrderLineResponse(l.ProductId, l.Name, l.Qty, l.UnitPriceCents, l.LineTotalCents)).ToList(),
        o.CreatedAt, o.UpdatedAt);
}

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public class OrderListQuery
{
    [Range(1, 10_000)] public int Page { get; set; } = 1;
    [Range(1, 50)] public int PageSize { get; set; } = 10;
}

/// <summary>Admin status change. Only "Shipped" and "Delivered" are accepted.</summary>
public record UpdateStatusRequest([Required] AdminTargetStatus? Status);

[JsonConverter(typeof(JsonStringEnumConverter<AdminTargetStatus>))]
public enum AdminTargetStatus { Shipped = OrderStatus.Shipped, Delivered = OrderStatus.Delivered }
