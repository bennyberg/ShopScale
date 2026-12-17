using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ShopScale.CartService.Cart;

public record CartLine(Guid ProductId, int Qty);

public enum AddOutcome { Added, CartFull, QuantityLimitExceeded }
public enum SetOutcome { Updated, NotInCart }

/// <summary>
/// Stores carts in Redis (DESIGN.md D5, §6.3). One hash per user:
///   key   cart:{userId}
///   field productId  ->  value quantity
/// Every access pushes the expiry forward (sliding TTL).
///
/// Changes that must check a limit and write in one step run as Lua scripts:
/// Redis executes a script atomically, so two parallel "add" requests can't both
/// pass the "cart has fewer than 50 lines" check and end up with 51.
/// </summary>
public class CartStore(IConnectionMultiplexer redis, IOptions<CartOptions> options)
{
    private readonly CartOptions _options = options.Value;
    private IDatabase Db => redis.GetDatabase();
    private long TtlSeconds => (long)TimeSpan.FromDays(_options.TtlDays).TotalSeconds;

    private static RedisKey Key(Guid userId) => $"cart:{userId}";
    private static RedisKey ClearedMarkerKey(Guid orderId) => $"cart-cleared:{orderId}";

    /// <summary>How long a "cart already cleared for this order" marker is kept (D55).</summary>
    public static readonly TimeSpan ClearedMarkerTtl = TimeSpan.FromDays(7);

    // KEYS[1]=cart key  ARGV: 1=productId 2=qty to add 3=max lines 4=max qty per line 5=ttl seconds
    // Returns the new quantity, -1 if the cart is full, -2 if the line would exceed the limit.
    private const string AddScript = """
        local current = tonumber(redis.call('HGET', KEYS[1], ARGV[1]) or '0')
        if current == 0 and redis.call('HLEN', KEYS[1]) >= tonumber(ARGV[3]) then
          return -1
        end
        local updated = current + tonumber(ARGV[2])
        if updated > tonumber(ARGV[4]) then
          return -2
        end
        redis.call('HSET', KEYS[1], ARGV[1], updated)
        redis.call('EXPIRE', KEYS[1], ARGV[5])
        return updated
        """;

    // KEYS[1]=cart key  ARGV: 1=productId 2=new qty 3=ttl seconds
    // Returns 1 if updated, 0 if the product is not in the cart.
    private const string SetScript = """
        if redis.call('HEXISTS', KEYS[1], ARGV[1]) == 0 then
          return 0
        end
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[2])
        redis.call('EXPIRE', KEYS[1], ARGV[3])
        return 1
        """;

    // KEYS[1]=cart key  KEYS[2]=marker key  ARGV: 1=marker ttl seconds, then productId, qty pairs.
    // Subtracts each quantity and drops lines that reach 0 (D8). The marker makes a repeat a no-op
    // (D55); it's written in the same script, so "subtract" and "remember" happen together.
    // Returns 1 if applied, 0 if this order was already applied.
    private const string ClearOrderedScript = """
        if redis.call('EXISTS', KEYS[2]) == 1 then
          return 0
        end
        for i = 2, #ARGV, 2 do
          local left = redis.call('HINCRBY', KEYS[1], ARGV[i], -tonumber(ARGV[i + 1]))
          if left <= 0 then
            redis.call('HDEL', KEYS[1], ARGV[i])
          end
        end
        redis.call('SET', KEYS[2], '1', 'EX', ARGV[1])
        return 1
        """;

    public async Task<IReadOnlyList<CartLine>> GetAsync(Guid userId)
    {
        var key = Key(userId);
        var entries = await Db.HashGetAllAsync(key);
        if (entries.Length > 0)
            await Db.KeyExpireAsync(key, TimeSpan.FromSeconds(TtlSeconds)); // reading also counts as activity

        return entries
            .Select(e => new CartLine(Guid.Parse(e.Name.ToString()), (int)e.Value))
            .OrderBy(line => line.ProductId)
            .ToList();
    }

    public async Task<(AddOutcome Outcome, int Qty)> AddAsync(Guid userId, Guid productId, int qty)
    {
        var result = (long)await Db.ScriptEvaluateAsync(AddScript,
            [Key(userId)],
            [productId.ToString(), qty, _options.MaxLines, _options.MaxQuantityPerLine, TtlSeconds]);

        return result switch
        {
            -1 => (AddOutcome.CartFull, 0),
            -2 => (AddOutcome.QuantityLimitExceeded, 0),
            _ => (AddOutcome.Added, (int)result),
        };
    }

    public async Task<SetOutcome> SetQuantityAsync(Guid userId, Guid productId, int qty)
    {
        var result = (long)await Db.ScriptEvaluateAsync(SetScript,
            [Key(userId)],
            [productId.ToString(), qty, TtlSeconds]);

        return result == 1 ? SetOutcome.Updated : SetOutcome.NotInCart;
    }

    public Task RemoveAsync(Guid userId, Guid productId) => Db.HashDeleteAsync(Key(userId), productId.ToString());

    public Task ClearAsync(Guid userId) => Db.KeyDeleteAsync(Key(userId));

    /// <summary>Takes an order's items out of the cart, once per order. False if already done.</summary>
    public async Task<bool> RemoveOrderedItemsAsync(Guid orderId, Guid userId, IEnumerable<CartLine> items)
    {
        var args = new List<RedisValue> { (long)ClearedMarkerTtl.TotalSeconds };
        foreach (var item in items)
        {
            args.Add(item.ProductId.ToString());
            args.Add(item.Qty);
        }
        var result = (long)await Db.ScriptEvaluateAsync(ClearOrderedScript, [Key(userId), ClearedMarkerKey(orderId)], [.. args]);
        return result == 1;
    }
}
