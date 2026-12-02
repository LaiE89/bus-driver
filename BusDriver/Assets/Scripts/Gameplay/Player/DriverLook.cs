using UnityEngine;
using BusDriver.Gameplay.Bus;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Input;
using BusDriver.Gameplay.Scares;
using BusDriver.Gameplay.Shift;

namespace BusDriver.Gameplay.Player {
    // Seated head look, sits on the pivot that parents the driver camera
    public class DriverLook : MonoBehaviour {
        [SerializeField] CCTVSystem cctv;
        [SerializeField] float yawLimit = 100f;
        [SerializeField] float pitchMin = -50f;
        [SerializeField] float pitchMax = 35f;
        // Degrees per legacy mouse-axis unit at sensitivity 1; the Look action gives pixels, which
        // InputService.MouseAxisScale converts (§4.10)
        [SerializeField] float sensScale = 0.02f;
        // Used until a scene root binds the settings
        [SerializeField] float fallbackSens = 60f;

        // Turning round to watch something behind: past the seat's yaw limit, over the aisle shoulder
        const float WatchSmoothSeconds = 0.12f;
        // Half the widest view and a little more: closer than this and it is nearly in the picture
        const float AboutToSeeDegrees = 65f;
        // Beyond this to the left is nearer the long way round, over the right shoulder
        const float WrapDegrees = -100f;

        float yaw;
        float pitch;
        Transform watched;
        float watchYaw;
        float watchPitch;
        // The backrest fills the view behind, so the driver leans out past it into the aisle
        static readonly Vector3 WatchLean = new Vector3(0.5f, 0.06f, 0.05f);
        Vector3 seatedAt;
        bool leaning;
        Vector3 leanSpeed;
        float yawSpeed;
        float pitchSpeed;
        SettingsService settings;
        PauseService pause;
        InputService input;
        ShiftDirector director;
        ScarePlayer scares;

        // ShiftContext, with the input adapters (§4.5 step 3)
        public void Init(ShiftServices shift) {
            settings = shift.Game.Settings;
            pause = shift.Game.Pause;
            input = shift.Game.Input;
            director = shift.Director;
            scares = shift.ScarePlayer;
        }

        internal float Sensitivity {
            get { return settings != null ? settings.Current.mouseSensitivity : fallbackSens; }
        }

        // Invert Y flips the vertical axis (§4.10)
        internal float PitchSign {
            get { return settings != null && settings.Current.invertY ? -1f : 1f; }
        }

        internal float Yaw { get { return yaw; } }
        internal float Pitch { get { return pitch; } }

        internal bool IsWatching { get { return watched != null; } }
        // The dash notebook is open, so the mouse does not turn the head
        public bool Held { get; set; }
        // The head has come round far enough that it is about to come into view
        internal bool AboutToSeeWatched { get; private set; }

        // Turns the head to this, keeps it there and ignores the mouse until StopWatching
        internal void Watch(Transform target) {
            watched = target;
            watchYaw = yaw;
            watchPitch = pitch;
            if (!leaning) {
                seatedAt = transform.localPosition;
                leaning = true;
            }
            leanSpeed = Vector3.zero;
            yawSpeed = 0f;
            pitchSpeed = 0f;
            AboutToSeeWatched = false;
        }

        // Back to where the player was looking
        internal void StopWatching() {
            watched = null;
            AboutToSeeWatched = false;
            if (leaning) {
                transform.localPosition = seatedAt;
                leaning = false;
            }
            transform.localRotation = Quaternion.Euler(-pitch, yaw, 0f);
        }

        // After everything has moved this frame
        void LateUpdate() {
            if (watched == null || transform.parent == null || (pause != null && pause.IsPaused)) {
                return;
            }
            transform.localPosition = Vector3.SmoothDamp(transform.localPosition, seatedAt + WatchLean, ref leanSpeed, WatchSmoothSeconds);
            Vector3 to = transform.parent.InverseTransformDirection(watched.position - transform.position);
            float targetYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            if (targetYaw < WrapDegrees) {
                targetYaw += 360f;
            }
            float targetPitch = Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
            watchYaw = Mathf.SmoothDamp(watchYaw, targetYaw, ref yawSpeed, WatchSmoothSeconds);
            watchPitch = Mathf.SmoothDamp(watchPitch, targetPitch, ref pitchSpeed, WatchSmoothSeconds);
            AboutToSeeWatched = AboutToSeeWatched || Mathf.Abs(targetYaw - watchYaw) <= AboutToSeeDegrees;
            transform.localRotation = Quaternion.Euler(-watchPitch, watchYaw, 0f);
        }

        // Points the head straight at a yaw and pitch, degrees (tests: the road-yaw check, §2.8;
        // scares turning the driver's head to a scare head)
        internal void SetLook(float yawDegrees, float pitchDegrees) {
            yaw = Mathf.Clamp(yawDegrees, -yawLimit, yawLimit);
            pitch = Mathf.Clamp(pitchDegrees, pitchMin, pitchMax);
            transform.localRotation = Quaternion.Euler(-pitch, yaw, 0f);
        }

        void Update() {
            if (Held || input == null || watched != null || (pause != null && pause.IsPaused) || (cctv != null && cctv.IsViewingCCTV) || ResultsUp() || ScareUp()) {
                return;
            }
            Vector2 look = InputService.ReadLook(input.Actions.DrivingLook);
            float sens = Sensitivity;
            yaw = Mathf.Clamp(yaw + look.x * sens * sensScale, -yawLimit, yawLimit);
            // Positive pitch looks up
            pitch = Mathf.Clamp(pitch + look.y * PitchSign * sens * sensScale, pitchMin, pitchMax);
            transform.localRotation = Quaternion.Euler(-pitch, yaw, 0f);
        }

        bool ScareUp() {
            return scares != null && scares.FreezesLook;
        }

        bool ResultsUp() {
            if (director == null) {
                return false;
            }
            ShiftState state = director.State;
            return state == ShiftState.Summary || state == ShiftState.GameOver || state == ShiftState.RunWon;
        }
    }
}
