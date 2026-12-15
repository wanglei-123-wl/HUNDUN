using UnityEngine;

namespace Hundun.AssetDemos
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class DemoCharacterMovement : MonoBehaviour
    {
        [Min(0f)] public float MoveSpeed = 2f;
        [Min(0f)] public float SprintSpeed = 5.335f;
        [Min(0.01f)] public float RotationSmoothTime = 0.12f;
        [Min(0f)] public float JumpHeight = 1.2f;
        public float Gravity = -15f;
        [SerializeField] private bool firstPerson;

        private CharacterController controller;
        private Animator animator;
        private float verticalSpeed;
        private float turnSpeed;
        private bool animatesSpeed;
        private bool animatesMotionSpeed;
        private bool animatesGrounded;
        private bool animatesJump;
        private bool animatesFreeFall;
        private static readonly int Speed = Animator.StringToHash("Speed");
        private static readonly int MotionSpeed = Animator.StringToHash("MotionSpeed");
        private static readonly int Grounded = Animator.StringToHash("Grounded");
        private static readonly int Jump = Animator.StringToHash("Jump");
        private static readonly int FreeFall = Animator.StringToHash("FreeFall");

        public void ConfigureFirstPerson()
        {
            firstPerson = true;
            MoveSpeed = 6f;
            SprintSpeed = 6f;
        }

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            animator = GetComponentInChildren<Animator>();
            if (animator == null || animator.runtimeAnimatorController == null)
                return;
            foreach (var parameter in animator.parameters)
            {
                if (parameter.type == AnimatorControllerParameterType.Float)
                {
                    animatesSpeed |= parameter.nameHash == Speed;
                    animatesMotionSpeed |= parameter.nameHash == MotionSpeed;
                }
                else if (parameter.type == AnimatorControllerParameterType.Bool)
                {
                    animatesGrounded |= parameter.nameHash == Grounded;
                    animatesJump |= parameter.nameHash == Jump;
                    animatesFreeFall |= parameter.nameHash == FreeFall;
                }
            }
        }

        private void Update()
        {
            var input = Vector2.ClampMagnitude(
                new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")), 1f);
            Transform reference = transform;
            if (!firstPerson && Camera.main != null)
                reference = Camera.main.transform;
            Vector3 forward = Vector3.ProjectOnPlane(reference.forward, Vector3.up).normalized;
            Vector3 direction = forward * input.y + Vector3.Cross(Vector3.up, forward) * input.x;
            if (!firstPerson && direction.sqrMagnitude > 0.001f)
            {
                float targetAngle = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
                float yaw = Mathf.SmoothDampAngle(transform.eulerAngles.y, targetAngle, ref turnSpeed, RotationSmoothTime);
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            float gravity = Mathf.Min(-0.01f, Gravity);
            bool jumping = controller.isGrounded && Input.GetButtonDown("Jump");
            if (controller.isGrounded && verticalSpeed <= 0f)
                verticalSpeed = jumping ? Mathf.Sqrt(JumpHeight * -2f * gravity) : -2f;
            verticalSpeed += gravity * Time.deltaTime;
            float speed = Input.GetKey(KeyCode.LeftShift) ? SprintSpeed : MoveSpeed;
            controller.Move((direction * speed + Vector3.up * verticalSpeed) * Time.deltaTime);

            if (animator == null)
                return;
            if (animatesSpeed) animator.SetFloat(Speed, input.magnitude * speed, 0.1f, Time.deltaTime);
            if (animatesMotionSpeed) animator.SetFloat(MotionSpeed, input.magnitude);
            if (animatesGrounded) animator.SetBool(Grounded, controller.isGrounded);
            if (animatesJump) animator.SetBool(Jump, !controller.isGrounded && verticalSpeed > 0f);
            if (animatesFreeFall) animator.SetBool(FreeFall, !controller.isGrounded && verticalSpeed < 0f);
        }
    }
}
