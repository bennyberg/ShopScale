using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopScale.OrderService.Checkout.Saga;

/// <summary>
/// One row per checkout in table "CheckoutSaga" (D47). It only tracks where the saga is;
/// the status customers see is Order.Status, which the saga changes through the Order's rules.
/// </summary>
public class CheckoutState : SagaStateMachineInstance
{
    /// <summary>The OrderId. MassTransit finds the right saga for a message by this id.</summary>
    public Guid CorrelationId { get; set; }

    public string CurrentState { get; set; } = "";

    /// <summary>Identifies the scheduled payment timeout, so it can be cancelled (and a stale one ignored).</summary>
    public Guid? PaymentTimeoutTokenId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class CheckoutStateMap : SagaClassMap<CheckoutState>
{
    protected override void Configure(EntityTypeBuilder<CheckoutState> entity, ModelBuilder model)
    {
        entity.ToTable("CheckoutSaga");
        entity.Property(x => x.CurrentState).HasMaxLength(64);
        entity.HasIndex(x => x.CurrentState); // counted every 15 s for the dashboard (D62)
    }
}
