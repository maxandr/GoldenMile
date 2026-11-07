using UnityEngine;

namespace GoldenMile.Items
{
    /// <summary>
    /// Every <see cref="ItemData"/> of the game; an item's id is its index here, which is what the
    /// inventory sends over the network. Assets/Data/Items/ItemDatabase.asset, filled by
    /// ItemPrefabBuilder. Ids change when the list changes, so never store them across games.
    /// </summary>
    [CreateAssetMenu(menuName = "GoldenMile/Item Database", fileName = "ItemDatabase")]
    public class ItemDatabase : ScriptableObject
    {
        public const int None = -1;

        [SerializeField] ItemData[] items = new ItemData[0];

        public int Count => items.Length;

        /// <summary>The item with id <paramref name="id"/>, or null.</summary>
        public ItemData Get(int id) => id >= 0 && id < items.Length ? items[id] : null;

        /// <summary>The id of <paramref name="item"/>, or <see cref="None"/>.</summary>
        public int IdOf(ItemData item) => item == null ? None : System.Array.IndexOf(items, item);
    }
}
