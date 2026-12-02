using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using UnityEngine;

namespace BusDriver.Gameplay.Views {
    // The art passenger (§4.14): a skinned character on the shared skeleton, built by
    // CharacterArtBuilder for the human riders and for each monster's true form. The Animator plays
    // the delivered clips; LateUpdate adds the head tracking and the tells on top of them, so every
    // bone it touches has just been written by the Animator (which therefore always animates).
    // Root at the feet (standing) or on the seat cushion (seated), +Z forward. Parts are hidden by
    // switching their GameObjects; Renderer.enabled belongs to RendererFlicker.
    //
    // Tell → effect (intensity 0–1), the greybox's meanings on a skeleton:
    //   HeadTrack       neck and head turn toward the SetLookAt target (25°/s, yaw ±110°, pitch ±35°)
    //   Stillness       the idle clips slow to a stop
    //   EyesWide        two white eyes over the drawn ones, scale 0 → full
    //   WhisperLean     the spine rolls up to 12° toward the look target's side
    //   MouthWhisper, DecoyMutter  a small fast nod (the faces are drawn on, there is no jaw to move)
    //   JawStretch      the head stretches upward
    //   MimicFlicker    forwarded to RendererFlicker
    //   MimicReveal     tinted red, plus RendererFlicker's strobe
    //   TelegraphStand  standing with a 15° forward lean
    //   AngelWeep       head down, upper arms raised to the face
    //   AngelReach      upper arms straight forward
    //   DecoyNodOff     head pitched down 40°
    //   DecoyPhoneGlow  an emissive quad in front of the face, pulsing
    //   DecoyFacingBackwards  the view turned 180°
    //   DecoyHoodUp     a dark cone over the head
    public sealed class AnimatedPassengerView : PassengerViewBase {
        const float HeadTurnSpeed = 25f;
        const float YawLimit = 110f;
        const float PitchLimit = 35f;
        // How much of the turn the neck takes; the head takes the rest
        const float NeckShare = 0.35f;
        const float MaxLean = 12f;
        const float TelegraphLean = 15f;
        const float NodPitch = 40f;
        const float WeepPitch = 35f;
        const float MutterPitch = 2.5f;
        const float JawStretchScale = 0.25f;
        const float ReachPitch = -80f;
        const float WeepArmPitch = -120f;
        const float TurnHoldSeconds = 0.6f;
        const float FlinchSeconds = 0.18f;
        const float LookAroundSeconds = 1.2f;
        const float DeathSeconds = 0.5f;
        // Faster than any walk: only a monster's aisle sprint moves like this
        const float SprintThreshold = 3f;
        const float WalkThreshold = 0.1f;
        static readonly Color RevealRed = new Color(0.9f, 0.05f, 0.05f);
        static readonly Color PhoneGlow = new Color(0.55f, 0.75f, 1f);
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        // The controller's state names (CharacterArtBuilder)
        public const string StandState = "Stand";
        public const string WalkState = "Walk";
        public const string SprintState = "Sprint";
        public const string SitDownState = "SitDown";
        public const string SeatedState = "Seated";
        // Multiplies the walk clip's playback speed
        public const string WalkRate = "WalkRate";
        static readonly int StandHash = Animator.StringToHash(StandState);
        static readonly int WalkHash = Animator.StringToHash(WalkState);
        static readonly int SprintHash = Animator.StringToHash(SprintState);
        static readonly int SitDownHash = Animator.StringToHash(SitDownState);
        static readonly int SeatedHash = Animator.StringToHash(SeatedState);
        static readonly int WalkRateHash = Animator.StringToHash(WalkRate);

        [Header("Rig (CharacterArtBuilder)")]
        [SerializeField] Animator animator;
        [Tooltip("Turned around by DecoyFacingBackwards and scaled by the look's height")]
        [SerializeField] Transform rig;
        [Tooltip("Carries the seat offset, the flinch and the fall")]
        [SerializeField] Transform body;
        [SerializeField] Transform spine;
        [SerializeField] Transform neck;
        [SerializeField] Transform head;
        [SerializeField] Transform armLeft;
        [SerializeField] Transform armRight;
        [SerializeField] Transform face;
        [SerializeField] GameObject eyes;
        [SerializeField] GameObject hood;
        [SerializeField] Renderer phone;

        [Header("Placement")]
        [Tooltip("Where the body goes when seated, so the seated clip's pelvis rests on the root (the cushion)")]
        [SerializeField] Vector3 seatedOffset;
        [Tooltip("How long sitting down takes. Matches Passenger.sitTime, so the feet stay on the floor")]
        [SerializeField] float sitSeconds = 0.4f;
        [SerializeField] float standSeconds = 0.25f;
        [Tooltip("The ground speed the walk clip was animated at, metres per second")]
        [SerializeField] float walkClipSpeed = 1f;

        [Header("Outfit (humans only)")]
        [SerializeField] HumanOutfits outfits;
        [SerializeField] Renderer[] skinRenderers = new Renderer[0];
        [SerializeField] Renderer[] shirtRenderers = new Renderer[0];
        [SerializeField] Renderer[] pantsRenderers = new Renderer[0];
        [SerializeField] Renderer[] characterRenderers = new Renderer[0];

        readonly float[] tells = new float[64];
        PassengerPose pose = PassengerPose.Standing;
        bool posed;
        bool seatedShown;
        // 0 standing … 1 seated: how far the seat offset is in
        float seat01;
        int state;
        float fadeUntil;
        Transform lookTarget;
        float lookWeight;
        Quaternion headTrack = Quaternion.identity;
        float locomotion;
        MaterialPropertyBlock block;
        Vector3 headRestScale = Vector3.one;
        Vector3 eyesRestScale = Vector3.one;
        float turnHoldUntil = -1f;
        float flinchUntil = -1f;
        float lookAroundStart = -1f;
        float deathStart = -1f;
        float idlePhase;
        bool tinted;
        // The driver's seated body: hands reach a wheel in front of the chest
        bool driving;
        Transform forearmLeft;
        Transform forearmRight;
        Transform handLeft;
        Transform handRight;
        Quaternion handLeftRest;
        Quaternion handRightRest;
        Transform[] driveTwists = new Transform[0];
        Quaternion[] driveTwistRest = new Quaternion[0];
        Transform steeringGrip;
        RendererFlicker flicker;

        public override Transform Head { get { return head; } }
        public override Transform Face { get { return face; } }
        public PassengerPose Pose { get { return pose; } }
        public HumanOutfits Wardrobe { get { return outfits; } }
        public bool IsSprinting { get { return state == SprintHash; } }
        public Outfit Outfit { get; private set; }

        // Seated at the wheel. LateUpdate puts each hand out on a wheel in front of the chest.
        // The wrist keeps its rest pose so the seated clip does not leave the hands folded in.
        public void HoldWheel() {
            driving = true;
            if (forearmLeft == null) {
                forearmLeft = FindBone("forearm_L");
                forearmRight = FindBone("forearm_R");
                handLeft = FindBone("hand_L");
                handRight = FindBone("hand_R");
                if (handLeft != null) {
                    handLeftRest = handLeft.localRotation;
                }
                if (handRight != null) {
                    handRightRest = handRight.localRotation;
                }
                CacheTwists();
            }
        }

        // The seated clip bends the twist bones into the lap. Keep their rest so the arm mesh follows the wheel pose.
        void CacheTwists() {
            string[] names = { "upper_arm_L_001", "upper_arm_R_001", "forearm_L_001", "forearm_R_001" };
            var found = new System.Collections.Generic.List<Transform>();
            var rest = new System.Collections.Generic.List<Quaternion>();
            for (int i = 0; i < names.Length; i++) {
                Transform bone = FindBone(names[i]);
                if (bone == null) {
                    continue;
                }
                found.Add(bone);
                rest.Add(bone.localRotation);
            }
            driveTwists = found.ToArray();
            driveTwistRest = rest.ToArray();
        }

        Transform FindBone(string boneName) {
            Transform[] bones = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < bones.Length; i++) {
                if (bones[i].name == boneName) {
                    return bones[i];
                }
            }
            return null;
        }

        void Awake() {
            block = new MaterialPropertyBlock();
            if (head != null) {
                headRestScale = head.localScale;
            }
            if (eyes != null) {
                eyesRestScale = eyes.transform.localScale;
            }
        }

        // ViewFactory: tonight's outfit, the look's height, and an idle out of step with the others
        public void Configure(PassengerLookDefinition look, Outfit outfit) {
            Outfit = outfit;
            if (outfits != null) {
                Dress(skinRenderers, outfits.skins, outfit.Skin);
                Dress(shirtRenderers, outfits.shirts, outfit.Shirt);
                Dress(pantsRenderers, outfits.pants, outfit.Pants);
            }
            if (look == null) {
                return;
            }
            if (rig != null && look.greybox != null) {
                rig.localScale = Vector3.one * Mathf.Clamp(look.greybox.heightScale, 0.95f, 1.05f);
            }
            int sum = 17;
            for (int i = 0; i < look.id.Length; i++) {
                sum = sum * 31 + look.id[i];
            }
            idlePhase = (sum & 0x3ff) / 1024f;
            posed = false;
        }

        static void Dress(Renderer[] parts, Material[] choices, int index) {
            if (choices == null || index < 0 || index >= choices.Length || choices[index] == null) {
                return;
            }
            for (int i = 0; i < parts.Length; i++) {
                if (parts[i] != null) {
                    parts[i].sharedMaterial = choices[index];
                }
            }
        }

        // ------------------------------------------------------------ PassengerViewBase

        // Until its first frame the view snaps to whatever pose it is given (a rider is attached
        // standing, then placed straight into a seat); after that, poses are animated
        public override void SetPose(PassengerPose next) {
            pose = next;
            if (posed) {
                UpdateState();
            }else {
                Snap();
            }
        }

        void Snap() {
            seatedShown = WantsSeat;
            seat01 = seatedShown ? 1f : 0f;
            fadeUntil = 0f;
            Play(seatedShown ? SeatedHash : StandHash, 0f, idlePhase);
            if (animator != null && animator.isActiveAndEnabled) {
                // A still rider (speed 0) would otherwise never take the pose
                animator.Update(0f);
            }
            ApplyBody(Time.time);
        }

        bool WantsSeat {
            get { return pose == PassengerPose.Seated && Tell(TellId.TelegraphStand) <= 0f; }
        }

        public override void SetLocomotion(float metresPerSecond) {
            locomotion = Mathf.Max(0f, metresPerSecond);
        }

        public override void SetTell(TellId tell, float intensity01) {
            int slot = (int)tell;
            if (tell == TellId.None || slot < 0 || slot >= tells.Length) {
                return;
            }
            float value = Mathf.Clamp01(intensity01);
            tells[slot] = value;
            if (tell == TellId.MimicFlicker && Flicker != null) {
                Flicker.SetFlicker(value);
            }else if (tell == TellId.MimicReveal && Flicker != null) {
                Flicker.SetFastBlink(value > 0f);
            }
        }

        public float Tell(TellId tell) {
            int slot = (int)tell;
            return slot >= 0 && slot < tells.Length ? tells[slot] : 0f;
        }

        public override void SetLookAt(Transform target, float weight01) {
            lookTarget = target;
            lookWeight = Mathf.Clamp01(weight01);
        }

        public override void PlayReaction(ReactionId reaction) {
            float now = Time.time;
            switch (reaction) {
                case ReactionId.Flinch:
                    flinchUntil = now + FlinchSeconds;
                    break;
                case ReactionId.LookAround:
                    lookAroundStart = now;
                    break;
                case ReactionId.TurnToCamera:
                    // Snaps to the look target and holds
                    if (lookTarget != null) {
                        headTrack = DesiredTrack();
                    }
                    turnHoldUntil = now + TurnHoldSeconds;
                    break;
            }
        }

        public override void PlayDeath() {
            if (deathStart < 0f) {
                deathStart = Time.time;
            }
        }

        public override void SetShadowCasting(bool on) {
            UnityEngine.Rendering.ShadowCastingMode mode = on
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
            for (int i = 0; i < characterRenderers.Length; i++) {
                if (characterRenderers[i] != null) {
                    characterRenderers[i].shadowCastingMode = mode;
                }
            }
        }

        public override void SetRenderLayer(int layer) {
            SetLayer(transform, layer);
        }

        static void SetLayer(Transform node, int layer) {
            node.gameObject.layer = layer;
            for (int i = 0; i < node.childCount; i++) {
                SetLayer(node.GetChild(i), layer);
            }
        }

        public override void SetVisible(bool visible) {
            if (Flicker != null) {
                Flicker.SetVisible(visible);
                return;
            }
            foreach (Renderer part in GetComponentsInChildren<Renderer>(true)) {
                part.enabled = visible;
            }
        }

        // The factory adds the flicker after Awake
        RendererFlicker Flicker {
            get {
                if (flicker == null) {
                    flicker = GetComponent<RendererFlicker>();
                }
                return flicker;
            }
        }

        // ------------------------------------------------------------------ frame

        void Update() {
            if (!posed) {
                Snap();
                posed = true;
            }
            UpdateState();
            float goal = seatedShown ? 1f : 0f;
            seat01 = Mathf.MoveTowards(seat01, goal, Time.deltaTime / Mathf.Max(0.01f, seatedShown ? sitSeconds : standSeconds));
            if (animator != null) {
                // Not before a fade is over: stopping the Animator halfway would freeze the blend
                bool idle = (state == StandHash || state == SeatedHash) && Time.time >= fadeUntil && !animator.IsInTransition(0);
                animator.speed = idle ? 1f - Tell(TellId.Stillness) : 1f;
                animator.SetFloat(WalkRateHash, walkClipSpeed > 0.01f ? Mathf.Max(0.2f, locomotion / walkClipSpeed) : 1f);
                // The seated idle sways and looks around. A driver holds one still frame.
                if (driving && idle && state == SeatedHash && animator.isActiveAndEnabled) {
                    animator.speed = 0f;
                    animator.Play(SeatedHash, 0, 0f);
                    animator.Update(0f);
                }
            }
        }

        void UpdateState() {
            bool seated = WantsSeat;
            if (seated != seatedShown) {
                seatedShown = seated;
                if (seated) {
                    Play(SitDownHash, 0.1f, 0f);
                    return;
                }
            }
            if (seatedShown) {
                // The sit-down clip is played to its end, then the seated idle takes over
                if (state != SeatedHash && (state != SitDownHash || seat01 >= 1f)) {
                    Play(SeatedHash, 0.2f, idlePhase);
                }
                return;
            }
            int next = locomotion > SprintThreshold ? SprintHash : (locomotion > WalkThreshold ? WalkHash : StandHash);
            if (next != state) {
                Play(next, next == SprintHash ? 0.08f : 0.2f, next == StandHash ? idlePhase : 0f);
            }
        }

        void Play(int next, float fade, float normalizedTime) {
            state = next;
            if (animator == null || !animator.isActiveAndEnabled) {
                return;
            }
            if (fade <= 0f) {
                animator.Play(next, 0, normalizedTime);
                return;
            }
            animator.speed = 1f;
            fadeUntil = Time.time + fade;
            animator.CrossFadeInFixedTime(next, fade, 0, float.NegativeInfinity, 0f);
        }

        void LateUpdate() {
            float now = Time.time;
            ApplyBody(now);
            UpdateSpine();
            UpdateArms();
            UpdateDrive();
            UpdateHead(Time.deltaTime, now);
            UpdateProps(now);
            UpdateTint();
        }

        void ApplyBody(float now) {
            if (rig != null) {
                rig.localRotation = Tell(TellId.DecoyFacingBackwards) >= 0.5f ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            }
            if (body == null) {
                return;
            }
            float roll = deathStart >= 0f ? Mathf.Lerp(0f, 85f, Mathf.Clamp01((now - deathStart) / DeathSeconds)) : 0f;
            // Seated, a taller or shorter look keeps its soles on the floor rather than its hips in place
            float lift = rig != null && rig.localScale.y > 0.01f ? -seatedOffset.y * (1f - 1f / rig.localScale.y) : 0f;
            body.localPosition = (seatedOffset + new Vector3(0f, lift, 0f)) * seat01;
            body.localRotation = Quaternion.Euler(0f, 0f, roll);
            body.localScale = new Vector3(1f, now < flinchUntil ? 0.95f : 1f, 1f);
        }

        // Turns a bone by a rotation given in the view's space, whatever its own axes are
        void Turn(Transform bone, Quaternion inView) {
            Quaternion view = transform.rotation;
            bone.rotation = view * inView * Quaternion.Inverse(view) * bone.rotation;
        }

        void UpdateSpine() {
            if (spine == null) {
                return;
            }
            float pitch = TelegraphLean * Tell(TellId.TelegraphStand);
            float roll = -MaxLean * Tell(TellId.WhisperLean) * LeanSide();
            if (pitch != 0f || roll != 0f) {
                Turn(spine, Quaternion.Euler(pitch, 0f, roll));
            }
        }

        // +1 leans right, −1 left: toward the look target's side
        float LeanSide() {
            if (lookTarget == null) {
                return 1f;
            }
            return transform.InverseTransformPoint(lookTarget.position).x >= 0f ? 1f : -1f;
        }

        void UpdateArms() {
            float pitch = Mathf.Lerp(0f, WeepArmPitch, Tell(TellId.AngelWeep));
            if (Tell(TellId.AngelReach) > 0f) {
                pitch = ReachPitch * Tell(TellId.AngelReach);
            }
            if (pitch == 0f) {
                return;
            }
            if (armLeft != null) {
                Turn(armLeft, Quaternion.Euler(pitch, 0f, 0f));
            }
            if (armRight != null) {
                Turn(armRight, Quaternion.Euler(pitch, 0f, 0f));
            }
        }

        // Both hands on the bus's steering-wheel grip, left and right of the rim.
        void UpdateDrive() {
            if (!driving || armLeft == null || armRight == null || handLeft == null || handRight == null) {
                return;
            }
            Vector3 left;
            Vector3 right;
            if (!WheelGrips(out left, out right)) {
                return;
            }
            PutHand(armLeft, forearmLeft, handLeft, handLeftRest, left, -1f);
            PutHand(armRight, forearmRight, handRight, handRightRest, right, 1f);
            for (int i = 0; i < driveTwists.Length; i++) {
                Transform twist = driveTwists[i];
                if (twist == null || handLeft.IsChildOf(twist) || handRight.IsChildOf(twist)) {
                    continue;
                }
                twist.localRotation = driveTwistRest[i];
            }
        }

        // The art wheel (SM_SteeringWheel_Grip). False until the bus model is in the scene.
        bool WheelGrips(out Vector3 left, out Vector3 right) {
            left = right = Vector3.zero;
            if (steeringGrip == null) {
                steeringGrip = FindNamed(transform.root, "SM_SteeringWheel_Grip");
                if (steeringGrip == null) {
                    steeringGrip = FindNamed(transform.root, "Steeringwheel_GRP");
                }
            }
            if (steeringGrip == null) {
                return false;
            }
            Renderer rim = steeringGrip.GetComponent<Renderer>();
            if (rim == null) {
                rim = steeringGrip.GetComponentInChildren<Renderer>();
            }
            Vector3 center = rim != null ? rim.bounds.center : steeringGrip.position;
            float radius = 0.16f;
            if (rim != null) {
                Vector3 ext = rim.bounds.extents;
                radius = Mathf.Max(ext.x, Mathf.Max(ext.y, ext.z));
                if (radius < 0.04f || radius > 0.6f) {
                    radius = 0.16f;
                }
            }
            Vector3 toDriver = ((armLeft.position + armRight.position) * 0.5f) - center;
            toDriver.y = 0f;
            if (toDriver.sqrMagnitude < 0.0001f) {
                toDriver = -transform.forward;
            }
            toDriver.Normalize();
            // The driver's own right. A cross of up and the direction to the driver points the
            // other way, and that swap is what folded the arms across each other.
            Vector3 side = transform.right;
            left = center - side * radius * 0.7f + toDriver * 0.03f;
            right = center + side * radius * 0.7f + toDriver * 0.03f;
            return true;
        }

        static Transform FindNamed(Transform root, string boneName) {
            if (root == null) {
                return null;
            }
            Transform[] bones = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < bones.Length; i++) {
                if (bones[i].name == boneName) {
                    return bones[i];
                }
            }
            return null;
        }

        void PutHand(Transform upper, Transform mid, Transform hand, Quaternion wristRest, Vector3 grip, float side) {
            var joints = new System.Collections.Generic.List<Transform>();
            Transform node = hand.parent;
            while (node != null) {
                joints.Add(node);
                if (node == upper) {
                    break;
                }
                node = node.parent;
            }
            if (joints.Count == 0 || joints[joints.Count - 1] != upper) {
                return;
            }
            for (int iter = 0; iter < 8; iter++) {
                for (int i = 0; i < joints.Count; i++) {
                    Transform joint = joints[i];
                    Vector3 toHand = hand.position - joint.position;
                    Vector3 toGrip = grip - joint.position;
                    if (toHand.sqrMagnitude < 0.000001f || toGrip.sqrMagnitude < 0.000001f) {
                        continue;
                    }
                    joint.rotation = Quaternion.FromToRotation(toHand, toGrip) * joint.rotation;
                }
            }
            // Elbow out to the side, then put the hand back on the rim
            if (mid != null) {
                Vector3 axis = hand.position - upper.position;
                Vector3 elbow = Vector3.ProjectOnPlane(mid.position - upper.position, axis);
                Vector3 pole = Vector3.ProjectOnPlane(upper.position + transform.right * side - upper.position, axis);
                if (elbow.sqrMagnitude > 0.0001f && pole.sqrMagnitude > 0.0001f) {
                    upper.rotation = Quaternion.FromToRotation(elbow, pole) * upper.rotation;
                }
            }
            for (int iter = 0; iter < 4; iter++) {
                for (int i = 0; i < joints.Count; i++) {
                    Transform joint = joints[i];
                    Vector3 toHand = hand.position - joint.position;
                    Vector3 toGrip = grip - joint.position;
                    if (toHand.sqrMagnitude < 0.000001f || toGrip.sqrMagnitude < 0.000001f) {
                        continue;
                    }
                    joint.rotation = Quaternion.FromToRotation(toHand, toGrip) * joint.rotation;
                }
            }
            hand.localRotation = wristRest;
        }

        void UpdateHead(float dt, float now) {
            if (head == null) {
                return;
            }
            float weight = Mathf.Max(lookWeight, Tell(TellId.HeadTrack));
            bool holding = now < turnHoldUntil;
            Quaternion desired = lookTarget != null && (weight > 0f || holding) ? DesiredTrack() : Quaternion.identity;
            headTrack = holding && lookTarget != null ? desired : Quaternion.RotateTowards(headTrack, desired, HeadTurnSpeed * dt);

            float pitchDown = Mathf.Max(NodPitch * Tell(TellId.DecoyNodOff), WeepPitch * Tell(TellId.AngelWeep));
            float mutter = Mathf.Max(Tell(TellId.MouthWhisper), Tell(TellId.DecoyMutter));
            if (mutter > 0f) {
                pitchDown += MutterPitch * mutter * (Mathf.Sin(now * 31f) + 0.6f * Mathf.Sin(now * 47f));
            }
            float lookAroundYaw = 0f;
            if (lookAroundStart >= 0f) {
                float t = (now - lookAroundStart) / LookAroundSeconds;
                if (t >= 1f) {
                    lookAroundStart = -1f;
                }else {
                    lookAroundYaw = 45f * Mathf.Sin(t * Mathf.PI * 2f);
                }
            }
            if (deathStart >= 0f) {
                pitchDown = Mathf.Max(pitchDown, 50f);
            }
            if (neck != null) {
                Turn(neck, Quaternion.Slerp(Quaternion.identity, headTrack, NeckShare));
                Turn(head, Quaternion.Slerp(Quaternion.identity, headTrack, 1f - NeckShare));
            }else {
                Turn(head, headTrack);
            }
            Quaternion facing = transform.rotation * headTrack;
            head.rotation = facing * Quaternion.Euler(pitchDown, lookAroundYaw, 0f) * Quaternion.Inverse(facing) * head.rotation;
            head.localScale = Vector3.Scale(headRestScale, new Vector3(1f, 1f + JawStretchScale * Tell(TellId.JawStretch), 1f));
        }

        // The greybox's math, in the view's space around the head. While turned backwards, the
        // body's forward is the view's back.
        Quaternion DesiredTrack() {
            Vector3 to = transform.InverseTransformPoint(lookTarget.position) - transform.InverseTransformPoint(head.position);
            if (Tell(TellId.DecoyFacingBackwards) >= 0.5f) {
                to = new Vector3(-to.x, to.y, -to.z);
            }
            float yaw = Mathf.Clamp(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, -YawLimit, YawLimit);
            float flat = new Vector2(to.x, to.z).magnitude;
            float pitch = Mathf.Clamp(-Mathf.Atan2(to.y, flat) * Mathf.Rad2Deg, -PitchLimit, PitchLimit);
            return Quaternion.Euler(pitch, yaw, 0f);
        }

        static void Show(GameObject part, bool on) {
            if (part != null && part.activeSelf != on) {
                part.SetActive(on);
            }
        }

        void UpdateProps(float now) {
            Show(hood, Tell(TellId.DecoyHoodUp) > 0f);
            float wide = Tell(TellId.EyesWide);
            Show(eyes, wide > 0f);
            if (eyes != null && wide > 0f) {
                eyes.transform.localScale = eyesRestScale * wide;
            }
            if (phone == null) {
                return;
            }
            float glow = Tell(TellId.DecoyPhoneGlow);
            Show(phone.gameObject, glow > 0f);
            if (glow > 0f) {
                float pulse = 0.6f + 0.4f * Mathf.Sin(now * Mathf.PI * 2f * 0.5f);
                phone.GetPropertyBlock(block);
                block.SetColor(EmissionColorId, PhoneGlow * (1.5f * pulse * glow));
                phone.SetPropertyBlock(block);
            }
        }

        void UpdateTint() {
            float reveal = Tell(TellId.MimicReveal);
            if (reveal <= 0f && !tinted) {
                return;
            }
            tinted = reveal > 0f;
            for (int i = 0; i < characterRenderers.Length; i++) {
                if (characterRenderers[i] == null) {
                    continue;
                }
                if (!tinted) {
                    characterRenderers[i].SetPropertyBlock(null);
                    continue;
                }
                block.Clear();
                block.SetColor(BaseColorId, Color.Lerp(Color.white, RevealRed, reveal));
                characterRenderers[i].SetPropertyBlock(block);
            }
        }
    }
}
