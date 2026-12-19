using UnityEngine;

namespace VRLabs
{
    // Only the articulated index fingertip owns this marker; controllers do not.
    public sealed class Lab4Finger : MonoBehaviour
    {
        public Lab4HandDriver hand;
    }
}
