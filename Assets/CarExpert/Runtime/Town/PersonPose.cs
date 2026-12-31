using UnityEngine;

namespace CarExpert.Town
{
    /// <summary>
    /// Walks a humanoid character without animation files: swings the legs and arms from its T-pose and keeps the lower
    /// foot on the ground. The step length follows the distance walked, so the feet don't slide.
    /// </summary>
    public sealed class PersonPose
    {
        private struct Bone
        {
            public Transform T;
            public Quaternion Rest; // relative to the character
        }

        private readonly Transform _root, _hips;
        private readonly Vector3 _hipsRest;
        private readonly Bone _spine, _head;
        private readonly Bone[] _thigh = new Bone[2], _shin = new Bone[2], _foot = new Bone[2], _arm = new Bone[2], _forearm = new Bone[2], _hand = new Bone[2];
        private readonly float _footRest, _leg;
        private readonly float _armSwing, _bounce;
        private float _phase, _stride, _look, _reach, _carry;

        public bool IsValid { get; }
        /// <summary>1 = the right arm reaches out to the front.</summary>
        public float Reach { get; set; }
        /// <summary>1 = the right forearm is held up, with something in the hand.</summary>
        public float Carry { get; set; }
        /// <summary>The palm of the right hand.</summary>
        public Vector3 Palm => _hand[1].T == null ? _root.position + _root.up : _hand[1].T.position + (_hand[1].T.position - _forearm[1].T.position).normalized * 0.08f;

        public PersonPose(Animator animator)
        {
            if (animator == null || !animator.isHuman) return;
            _root = animator.transform;
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = Get(animator, HumanBodyBones.Spine);
            _head = Get(animator, HumanBodyBones.Head);
            for (int i = 0; i < 2; i++)
            {
                bool l = i == 0;
                _thigh[i] = Get(animator, l ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                _shin[i] = Get(animator, l ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                _foot[i] = Get(animator, l ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                _arm[i] = Get(animator, l ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                _forearm[i] = Get(animator, l ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                _hand[i] = Get(animator, l ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                if (_thigh[i].T == null || _shin[i].T == null || _foot[i].T == null) return;
            }
            if (_hips == null) return;
            _hipsRest = _root.InverseTransformPoint(_hips.position);
            _footRest = _root.InverseTransformPoint(_foot[0].T.position).y;
            _leg = Mathf.Max(0.2f, _root.InverseTransformPoint(_thigh[0].T.position).y - _footRest);
            _armSwing = Random.Range(18f, 32f);
            _bounce = Random.Range(0f, 10f);
            _phase = Random.value * Mathf.PI * 2f;
            animator.enabled = false; // the bones are ours now
            IsValid = true;
        }

        private Bone Get(Animator a, HumanBodyBones id)
        {
            var t = a.GetBoneTransform(id);
            return new Bone { T = t, Rest = t != null ? Quaternion.Inverse(_root.rotation) * t.rotation : Quaternion.identity };
        }

        private void Set(in Bone b, Quaternion turn)
        {
            if (b.T != null) b.T.rotation = _root.rotation * turn * b.Rest;
        }

        /// <summary>Back to the pose the model was made in.</summary>
        public void Reset()
        {
            Set(_spine, Quaternion.identity);
            Set(_head, Quaternion.identity);
            for (int i = 0; i < 2; i++)
            {
                Set(_thigh[i], Quaternion.identity); Set(_shin[i], Quaternion.identity); Set(_foot[i], Quaternion.identity);
                Set(_arm[i], Quaternion.identity); Set(_forearm[i], Quaternion.identity); Set(_hand[i], Quaternion.identity);
            }
            _hips.position = _root.TransformPoint(_hipsRest);
        }

        /// <param name="distance">Metres walked since the last call.</param>
        /// <param name="lookAt">Degrees the head is turned to the side.</param>
        public void Tick(float distance, float speed, float lookAt, float deltaTime)
        {
            const float swing = 26f;
            _stride = Mathf.MoveTowards(_stride, Mathf.Clamp01(speed / 0.8f), deltaTime * 4f);
            _look = Mathf.Lerp(_look, lookAt, 1f - Mathf.Exp(-5f * deltaTime));
            _reach = Mathf.MoveTowards(_reach, Reach, deltaTime * 2.5f);
            _carry = Mathf.MoveTowards(_carry, Carry, deltaTime * 3f);
            float scale = Mathf.Max(0.01f, _root.lossyScale.y);
            _phase = Mathf.Repeat(_phase + distance / (4f * _leg * scale * Mathf.Sin(swing * Mathf.Deg2Rad)) * Mathf.PI * 2f, Mathf.PI * 2f);

            float breath = Mathf.Sin(Time.time * 1.7f + _bounce);
            for (int i = 0; i < 2; i++)
            {
                float p = _phase + i * Mathf.PI, s = Mathf.Sin(p), c = Mathf.Cos(p);
                float thigh = -swing * s * _stride;                                 // minus = to the front
                float knee = (6f + 48f * Mathf.Max(0f, c) * (1f - 0.35f * s)) * _stride; // bends while the leg swings to the front
                Set(_thigh[i], Quaternion.Euler(thigh - 3f * _stride, 0f, 0f));
                Set(_shin[i], Quaternion.Euler(thigh + knee, 0f, 0f));
                Set(_foot[i], Quaternion.Euler(Mathf.Lerp(0f, thigh * 0.5f + knee * 0.55f, _stride), 0f, 0f));

                float side = i == 0 ? 1f : -1f, arm = _armSwing * s * _stride;      // against the leg on the same side
                var down = Quaternion.Euler(0f, 0f, side * (76f + breath));
                float upper = arm, lower = arm - 14f - 12f * _stride * Mathf.Max(0f, -s), hand = arm - 16f;
                if (i == 1)
                {
                    float carry = Mathf.SmoothStep(0f, 1f, _carry), reach = Mathf.SmoothStep(0f, 1f, _reach);
                    upper = Mathf.Lerp(Mathf.Lerp(upper, -8f, carry), -58f, reach);
                    lower = Mathf.Lerp(Mathf.Lerp(lower, -78f, carry), -76f, reach);
                    hand = Mathf.Lerp(Mathf.Lerp(hand, -80f, carry), -78f, reach);
                }
                Set(_arm[i], Quaternion.Euler(upper, 0f, 0f) * down);
                Set(_forearm[i], Quaternion.Euler(lower, 0f, 0f) * down);
                Set(_hand[i], Quaternion.Euler(hand, 0f, 0f) * down);
            }
            Set(_spine, Quaternion.Euler(2f * _stride + breath * 0.4f, 5f * Mathf.Sin(_phase) * _stride, 0f));
            Set(_head, Quaternion.Euler(0f, _look, 0f));

            // put the lower foot on the ground
            _hips.position = _root.TransformPoint(_hipsRest);
            float low = Mathf.Min(_root.InverseTransformPoint(_foot[0].T.position).y, _root.InverseTransformPoint(_foot[1].T.position).y);
            _hips.position = _root.TransformPoint(_hipsRest + Vector3.up * (_footRest - low));
        }
    }
}
