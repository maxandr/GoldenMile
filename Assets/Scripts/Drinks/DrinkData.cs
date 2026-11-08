using GoldenMile.Items;
using UnityEngine;

namespace GoldenMile.Drinks
{
    /// <summary>
    /// A kind of drink (beer, whiskey, ...): settings only, shared by everyone who references it.
    /// Create with Assets > Create > GoldenMile > Drink; the drinks live in Assets/Data/Drinks/.
    /// Never change it at runtime: in the editor such changes are saved into the asset.
    /// </summary>
    [CreateAssetMenu(menuName = "GoldenMile/Drink", fileName = "Drink")]
    public class DrinkData : ScriptableObject
    {
        [SerializeField] string displayName = "Drink";
        [Tooltip("Intoxication added by one drink (fraction of the bar).")]
        [Range(0f, 1f)] [SerializeField] float alcohol = 0.15f;
        [Tooltip("Bladder filled by one drink (fraction of the bar).")]
        [Range(0f, 1f)] [SerializeField] float volume = 0.12f;
        [Tooltip("What is left once it is drunk (e.g. an empty bottle), given to the drinker's inventory; none: nothing.")]
        [SerializeField] ItemData empty;

        public string DisplayName => displayName;
        public float Alcohol => alcohol;
        public float Volume => volume;
        public ItemData Empty => empty;
    }
}
