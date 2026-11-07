namespace GoldenMile.Items
{
    /// <summary>
    /// Whoever can carry items (the player's inventory, <c>PlayerInventory</c>). Lets
    /// <see cref="ItemPickup"/> hand itself over without depending on the Player module.
    /// </summary>
    public interface IItemHolder
    {
        /// <summary>Whether another item fits now. Replicated state only: it runs on the owner (for the prompt) and on the server.</summary>
        bool HasRoom { get; }

        /// <summary>Server: puts <paramref name="item"/> into the inventory; false if it does not fit.</summary>
        bool TryAdd(ItemData item);
    }
}
