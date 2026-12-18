using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRLabs
{
    /// <summary>Desktop controls for exploring the same physical interactions used in XR.</summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class LabPlayer : MonoBehaviour
    {
        public Camera viewCamera;
        public float reach = 3f;
        public float moveSpeed = 3.4f;
        public float mouseSensitivity = 2f;
        public float throwSpeed = 5.5f;

        public LabPart HeldPart { get; private set; }
        public LabPart TargetPart { get; private set; }

        private CharacterController controller;
        private Transform holdPoint;
        private float pitch;
        private float verticalSpeed;
        private bool looking;
        private readonly RaycastHit[] rayHits = new RaycastHit[32];

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            if (viewCamera == null) viewCamera = GetComponentInChildren<Camera>();
            if (viewCamera == null) viewCamera = Camera.main;
            if (viewCamera == null)
            {
                Debug.LogError("LabPlayer needs a viewCamera.", this);
                enabled = false;
                return;
            }

            pitch = Mathf.DeltaAngle(0f, viewCamera.transform.localEulerAngles.x);
            holdPoint = new GameObject("Hold Point").transform;
            holdPoint.SetParent(viewCamera.transform, false);
            holdPoint.localPosition = new Vector3(0.28f, -0.22f, 1.55f);
        }

        private void Update()
        {
            if (!Application.isFocused) return;

            if (Input.GetKeyDown(KeyCode.R))
            {
                SetLooking(false);
                Scene current = SceneManager.GetActiveScene();
                SceneManager.LoadScene(current.name);
                return;
            }

            if (Input.GetMouseButtonDown(1)) SetLooking(true);
            if (Input.GetMouseButtonUp(1) || Input.GetKeyDown(KeyCode.Escape)) SetLooking(false);
            if (looking)
            {
                transform.Rotate(0f, Input.GetAxisRaw("Mouse X") * mouseSensitivity, 0f);
                pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * mouseSensitivity, -75f, 75f);
                viewCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            Vector2 input = Vector2.ClampMagnitude(new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")), 1f);
            Vector3 movement = (transform.right * input.x + transform.forward * input.y) * moveSpeed;
            if (controller.isGrounded && verticalSpeed < 0f) verticalSpeed = -2f;
            verticalSpeed += Physics.gravity.y * Time.deltaTime;
            controller.Move((movement + Vector3.up * verticalSpeed) * Time.deltaTime);

            if (HeldPart != null && (!HeldPart.IsHeld || HeldPart.IsInstalled)) HeldPart = null;
            TargetPart = HeldPart == null ? FindTargetPart() : null;

            if (Input.GetKeyDown(KeyCode.E))
            {
                if (HeldPart != null) DropHeld();
                else if (TargetPart != null) TryGrab(TargetPart);
            }
            if (Input.GetKeyDown(KeyCode.Q) && HeldPart != null) DropHeld(true);
        }

        private LabPart FindTargetPart()
        {
            Ray ray = new Ray(viewCamera.transform.position, viewCamera.transform.forward);
            int count = Physics.RaycastNonAlloc(ray, rayHits, reach, ~0, QueryTriggerInteraction.Ignore);
            float closest = float.PositiveInfinity;
            Collider target = null;
            for (int i = 0; i < count; i++)
            {
                Collider hitCollider = rayHits[i].collider;
                if (hitCollider.GetComponentInParent<LabPlayer>() == this) continue;
                if (rayHits[i].distance >= closest) continue;
                closest = rayHits[i].distance;
                target = hitCollider;
            }
            if (target == null) return null;
            LabPart part = target.GetComponentInParent<LabPart>();
            return part != null && !part.IsHeld && !part.IsInstalled ? part : null;
        }

        public bool TryGrab(LabPart part)
        {
            if (part == null || HeldPart != null || part.IsHeld || part.IsInstalled || holdPoint == null) return false;
            if (Vector3.Distance(viewCamera.transform.position, part.transform.position) > reach + 0.5f) return false;
            part.Grab(holdPoint);
            if (!part.IsHeld) return false;
            HeldPart = part;
            TargetPart = null;
            return true;
        }

        public void DropHeld(bool throwPart = false)
        {
            if (HeldPart == null) return;
            LabPart part = HeldPart;
            HeldPart = null;
            Vector3 velocity = throwPart ? viewCamera.transform.forward * throwSpeed : Vector3.zero;
            part.Release(velocity);
        }

        private void SetLooking(bool value)
        {
            looking = value;
            Cursor.lockState = value ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !value;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) SetLooking(false);
        }

        private void OnDisable()
        {
            SetLooking(false);
        }
    }
}
