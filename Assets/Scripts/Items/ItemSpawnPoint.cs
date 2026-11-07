using UnityEngine;

namespace GoldenMile.Items
{
    /// <summary>
    /// Where an item lies when the game starts (a pool ball on the table, a cue across it). A plain
    /// scene marker: TownSceneBuilder puts one in place of every pool ball and cue of the bar
    /// modules, and the server's <see cref="ItemSpawner"/> spawns the item's world prefab here.
    /// The pose is that of the world prefab's root.
    /// </summary>
    public class ItemSpawnPoint : MonoBehaviour
    {
        [SerializeField] ItemData item;

        public ItemData Item => item;

        public void Set(ItemData value) => item = value;

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.3f, 0.9f, 1f);
            Gizmos.DrawWireSphere(transform.position, 0.04f);
        }
    }
}
