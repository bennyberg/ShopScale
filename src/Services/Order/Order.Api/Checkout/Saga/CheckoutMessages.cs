using ShopScale.Contracts;
using ShopScale.Contracts.Stock;

namespace ShopScale.OrderService.Checkout.Saga;

// Messages Order sends to its own checkout saga. Not in src/Contracts: no other service uses them.

/// <summary>Published by checkout in the same transaction as the new order: starts the saga.</summary>
public record OrderSubmitted(Guid OrderId, IReadOnlyList<StockItem> Items) : IOrderMessage;

/// <summary>The customer asked to cancel (POST /orders/{id}/cancel). The saga decides what that means (D48).</summary>
public record OrderCancellationRequested(Guid OrderId, string Reason) : IOrderMessage;

/// <summary>Scheduled when stock is reserved; arrives if the payment hasn't succeeded in time.</summary>
public record PaymentTimeoutExpired(Guid OrderId) : IOrderMessage;
