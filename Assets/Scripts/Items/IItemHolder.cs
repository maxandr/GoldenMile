namespace GoldenMile.Items
{
    /// <summary>
    /// Whoever can carry items (the player's inventory, <c>PlayerInventory</c>). Lets
    /// <see cref="ItemPickup"/> hand itself over without depending on the Player module.
    /// </summary>
    public interface IItemHolder
    {
        /// <summary>Whether <paramref name="item"/> fits now (a stack of it with room, or an empty slot). Replicated state only: it runs on the owner (for the prompt) and on the server.</summary>
        bool HasRoomFor(ItemData item);

        /// <summary>Server: puts <paramref name="item"/> into the inventory; false if it does not fit.</summary>
        bool TryAdd(ItemData item);

        /// <summary>How many of <paramref name="item"/> are carried. Replicated state only (owner and server).</summary>
        int CountOf(ItemData item);

        /// <summary>Server: takes every <paramref name="item"/> out of the inventory; returns how many.</summary>
        int RemoveAll(ItemData item);
    }
}
