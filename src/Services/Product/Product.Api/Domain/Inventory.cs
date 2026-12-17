namespace ShopScale.ProductService.Domain;

/// <summary>
/// Stock for one product, in its own table (D27) so stock changes and catalog edits
/// don't collide. Phase 2 moves units from Available to Reserved during checkout.
/// </summary>
public class Inventory
{
    public Guid ProductId { get; set; }
    public int Available { get; set; }
    public int Reserved { get; set; }

    /// <summary>Concurrency token (Postgres xmin): two parallel stock updates can't silently overwrite each other.</summary>
    public uint RowVersion { get; set; }
}
