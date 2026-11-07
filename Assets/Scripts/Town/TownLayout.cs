using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// The plan of the town in this scene, for systems that need the layout at runtime (the map).
    /// TownSceneBuilder stores the baked plan here; a runtime generator will call <see cref="Set"/>
    /// with the plan it built from the shared seed. Read it through <see cref="Current"/>.
    /// </summary>
    public class TownLayout : MonoBehaviour
    {
        [SerializeField] TownPlan plan;

        public static TownLayout Current { get; private set; }
        public TownPlan Plan => plan;

        /// <summary>Raised when the plan is replaced (a new town was built).</summary>
        public event System.Action Changed;

        public void Set(TownPlan newPlan)
        {
            plan = newPlan;
            Changed?.Invoke();
        }

        void OnEnable() => Current = this;

        void OnDisable()
        {
            if (Current == this) Current = null;
        }
    }
}
