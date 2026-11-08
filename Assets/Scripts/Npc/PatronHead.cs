using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// Turns a seated patron's head and shoulders towards what they attend to (the TV, whoever they talk
    /// to), on top of the sitting clip. Sits on the model, because the Animator calls OnAnimatorIK
    /// only there; runs on every client from what <see cref="BarPatron"/> replicates.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class PatronHead : MonoBehaviour
    {
        [SerializeField] float turnSeconds = 0.6f;

        Animator animator;
        Vector3 target;
        bool looking;
        float weight, velocity;

        void Awake() => animator = GetComponent<Animator>();

        public void LookAt(Vector3 point) { target = point; looking = true; }
        public void LookAway() => looking = false;

        void OnAnimatorIK(int layerIndex)
        {
            if (layerIndex != 0) return;
            weight = Mathf.SmoothDamp(weight, looking ? 1f : 0f, ref velocity, turnSeconds);
            animator.SetLookAtWeight(weight, 0.25f, 0.85f, 1f, 0.5f);
            if (weight > 0.001f) animator.SetLookAtPosition(target);
        }
    }
}
