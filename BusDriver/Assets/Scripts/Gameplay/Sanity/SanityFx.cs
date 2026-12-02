using System.Collections;
using System.Collections.Generic;
using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Core.Util;
using BusDriver.Gameplay.Attention;
using BusDriver.Gameplay.Audio;
using BusDriver.Gameplay.Bus;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Player;
using BusDriver.Gameplay.Scares;
using BusDriver.Gameplay.Shift;
using BusDriver.Gameplay.Views;
using UnityEngine;

namespace BusDriver.Gameplay.Sanity {
    // Tier presentation for the simple sanity spiral. Crossing under 75 starts the sounds, the
    // CCTV flicker and the cabin-light flicker, and those keep going at every sanity below that.
    // Crossing under 50 adds the monster models on the road and a knock at the driver's window
    // or the door window, with one standing outside that glass. Footsteps under 50 can also
    // leave one standing behind the driver's seat. Those keep going below 50 too. Under 25
    // the fog turns red and blood falls around the bus. No HUD number.
    public sealed class SanityFx : MonoBehaviour {
        static readonly string[] AmbientSounds = {
            SoundIds.HalFootstepsBehind, SoundIds.HalDoorChime, SoundIds.HalStaticBurst, SoundIds.HalWhisperDriver,
        };

        [Header("T1 — sounds, camera flicker, cabin lights [TUNE]")]
        [SerializeField] FloatRange soundInterval = new FloatRange(10f, 22f);
        [SerializeField] FloatRange flickerInterval = new FloatRange(8f, 18f);
        [SerializeField] float flickerSeconds = 0.18f;
        [SerializeField] float flickerAmplitude = 0.55f;
        [SerializeField] float soundVolumeBoost = 1.6f;
        [Tooltip("Chance a due scare sound actually fires (rest reschedule quietly)")]
        [SerializeField] [Range(0.2f, 1f)] float soundFireChance = 0.55f;
        [SerializeField] float cabinFlickerSeconds = 0.7f;
        [SerializeField] FloatRange cabinFlickerGap = new FloatRange(3.5f, 10f);

        [Header("T2 — obstacles [TUNE]")]
        [SerializeField] FloatRange obstacleInterval = new FloatRange(36f, 62f);
        [SerializeField] float obstacleAheadMeters = 38f;
        [Tooltip("Metres of road kept clear between pictures")]
        [SerializeField] float obstacleSpacing = 18f;
        [Tooltip("Chance a picture spawns far up the road and walks back toward the bus")]
        [SerializeField] [Range(0f, 1f)] float walkerChance = 0.45f;
        [SerializeField] FloatRange walkerAhead = new FloatRange(80f, 120f);
        [SerializeField] float walkerMetresPerSecond = 3.4f;
        [Tooltip("How far above the road the bottom of the picture sits")]
        [SerializeField] float spriteLift = 0.05f;
        [Tooltip("Fraction of speed kept when the bus runs through a picture")]
        [SerializeField] [Range(0f, 1f)] float hitSpeedKeep = 0.4f;
        [Tooltip("Sanity lost when the bus runs through a picture")]
        [SerializeField] float obstacleSanityHit = -10f;
        [SerializeField] int maxObstacles = 3;

        [Header("Window knock, under 50 [TUNE]")]
        [SerializeField] FloatRange knockInterval = new FloatRange(22f, 48f);
        [SerializeField] float knockLookSeconds = 3.2f;
        [Tooltip("How far, in degrees, the driver can be off the figure and still set off the jumpscare")]
        [SerializeField] float knockLookYaw = 55f;
        [Tooltip("Seconds the figure stays in view after the driver looks, before the jumpscare")]
        [SerializeField] float knockScareDelay = 0.5f;
        [Tooltip("How long the view swims after the red flash")]
        [SerializeField] float nauseaSeconds = 4f;

        [Header("Behind the seat, under 50 [TUNE]")]
        [Tooltip("Seconds after the footsteps start before the figure appears behind the driver")]
        [SerializeField] float behindSeatDelay = 5f;
        [Tooltip("How long that figure stays before it is gone")]
        [SerializeField] float behindSeatSeconds = 5f;
        [Tooltip("How long the cabin camera must keep the figure in frame before the jumpscare")]
        [SerializeField] float behindSeatLookSeconds = 0.75f;
        [Tooltip("Sanity lost when the CCTV shows that figure")]
        [SerializeField] float behindSeatSanityHit = -10f;

        [Header("Heartbeat [TUNE]")]
        [Tooltip("A looping heartbeat while driving below this sanity")]
        [SerializeField] float heartbeatBelow = 25f;

        [Header("T3 — fog [TUNE]")]
        [SerializeField] float fogDensityAtT3 = 0.055f;
        // Pure dark red: as dim as the night fog, so the distance stays black, but the hue is red.
        [SerializeField] Color fogColorAtT3 = new Color(0.12f, 0f, 0f, 1f);
        [SerializeField] float fogFadeSeconds = 12f;

        ShiftServices shift;
        SanitySystem sanity;
        System.Random rng;
        readonly List<SanityObstacle> obstacles = new List<SanityObstacle>();
        readonly object lightOwner = new object();
        readonly object shakeOwner = new object();

        float soundTimer;
        float flickerTimer;
        float obstacleTimer;
        float cabinTimer;
        float knockTimer;
        bool knockActive;
        bool knockOnDoor;
        float knockLookUntil;
        float knockScareAt;
        GameObject knockFigure;
        SoundHandle knockSound;
        GameObject behindFigure;
        float behindUntil;
        float behindLooked;
        float behindSpawnAt;
        float baseFogDensity;
        Color baseFogColor;
        FogMode baseFogMode;
        bool baseFogEnabled;
        float driverFarClip;
        float onFootFarClip;
        bool clipsCaptured;
        bool fogCaptured;
        bool wantRedFog;
        float fogBlend;
        int lastSoundIndex = -1;
        bool cameraFlickerRunning;
        SoundHandle heartbeat;
        // Which bands are already scheduled, so falling further does not restart them
        bool under75;
        bool under50;
        BloodRain blood;

        public void Init(ShiftServices services, SanitySystem system) {
            shift = services;
            sanity = system;
            rng = services.Rng != null ? services.Rng.Get(RngStreams.Hallucination) : new System.Random(1);
            system.OnTierChanged += HandleTier;
            CaptureFog();
            ApplyBands(system.Tier);
            CabinShadow shadow = gameObject.GetComponent<CabinShadow>();
            if (shadow == null) {
                shadow = gameObject.AddComponent<CabinShadow>();
            }
            shadow.Init(services, system, heartbeatBelow);
            blood = GetComponent<BloodRain>();
            if (blood == null) {
                blood = gameObject.AddComponent<BloodRain>();
            }
            blood.Init(services);
        }

        void OnDestroy() {
            if (sanity != null) {
                sanity.OnTierChanged -= HandleTier;
            }
            if (shift != null && shift.CabinLights != null) {
                shift.CabinLights.Stop(lightOwner);
            }
            StopCameraFlicker();
            StopHeartbeat();
            RestoreFog();
            ClearAllHallucinations();
        }

        void HandleTier(SanityTier tier) {
            ApplyBands(tier);
        }

        void Update() {
            if (shift == null || sanity == null) {
                return;
            }
            // Fog keeps easing even outside Driving so a mid-fade exit doesn't snap
            TickFog(Time.deltaTime);
            bool driving = shift.Director != null && shift.Director.State == ShiftState.Driving;
            if (blood != null) {
                blood.SetRaining(driving && sanity.Value < SanityCore.Tier3Below);
            }
            if (!driving) {
                StopHeartbeat();
                return;
            }
            TickHeartbeat();
            // Under 75, and still under it at 50, 25 and 0
            float value = sanity.Value;
            if (value < SanityCore.Tier1Below) {
                TickSound();
                TickCabinFlicker();
                // Camera flicker is CCTV-only so the driver POV never flashes
                if (IsViewingCctv()) {
                    TickCameraFlicker();
                }else if (cameraFlickerRunning) {
                    StopCameraFlicker();
                }
            }
            // Standing up ends every hallucination, including one already behind the seat.
            if (IsOnFoot()) {
                ClearAllHallucinations();
            }
            // Under 50, and still under it at 25 and 0. The under-75 effects stay on as well.
            if (!IsOnFoot() && value < SanityCore.Tier2Below) {
                TickObstacles();
                TickKnock();
                TickBehindSeat();
            } else if (knockActive) {
                EndKnock();
                DropBehindSeat();
            } else {
                DropBehindSeat();
            }
        }

        bool IsOnFoot() {
            return shift.Mode != null && shift.Mode.Mode == PlayerMode.OnFoot;
        }

        void ClearAllHallucinations() {
            EndKnock();
            ClearObstacles();
            DropBehindSeat();
        }

        bool IsViewingCctv() {
            return shift.Cctv != null && shift.Cctv.IsViewingCCTV;
        }

        void TickSound() {
            soundTimer -= Time.deltaTime;
            if (soundTimer > 0f) {
                return;
            }
            soundTimer = Next(soundInterval);
            // Miss some rolls so timing feels less metronomic
            if (rng.NextDouble() > soundFireChance) {
                return;
            }
            if (shift.Game == null || shift.Game.Audio == null) {
                return;
            }
            int index = rng.Next(AmbientSounds.Length);
            if (AmbientSounds.Length > 1 && index == lastSoundIndex) {
                index = (index + 1 + rng.Next(AmbientSounds.Length - 1)) % AmbientSounds.Length;
            }
            lastSoundIndex = index;
            string id = AmbientSounds[index];
            SoundHandle handle = shift.Game.Audio.Play(id);
            if (!handle.IsNone) {
                shift.Game.Audio.SetVolume(handle, soundVolumeBoost);
            }
            if (id == SoundIds.HalFootstepsBehind && !handle.IsNone) {
                TryBehindSeat();
            }
        }

        // Under 50, footsteps always leave a standing model behind the driver, a few seconds after they start.
        void TryBehindSeat() {
            if (IsOnFoot() || sanity.Value >= SanityCore.Tier2Below) {
                return;
            }
            behindSpawnAt = Time.time + Mathf.Max(0f, behindSeatDelay);
        }

        void TickBehindSeat() {
            if (behindFigure == null) {
                if (behindSpawnAt <= 0f || Time.time < behindSpawnAt) {
                    return;
                }
                behindSpawnAt = 0f;
                // Already on the cabin camera: the figure would be in frame the moment it appeared.
                if (IsViewingCctv()) {
                    return;
                }
                ShowBehindSeat();
                return;
            }
            if (SeenOnCctv(behindFigure)) {
                behindLooked += Time.deltaTime;
                if (behindLooked >= behindSeatLookSeconds) {
                    ClearBehindSeat();
                    if (behindSeatSanityHit != 0f) {
                        sanity.Apply(behindSeatSanityHit, SanityReason.Scare);
                    }
                    PlayJumpScare();
                    return;
                }
            } else {
                behindLooked = 0f;
            }
            if (Time.time >= behindUntil) {
                ClearBehindSeat();
            }
        }

        // The live cabin camera has the figure in frame, past the seat partition.
        bool SeenOnCctv(GameObject figure) {
            if (!IsViewingCctv() || figure == null || shift.Cctv.ActiveCctv == null) {
                return false;
            }
            Camera camera = shift.Cctv.ActiveCamera;
            AnimatedPassengerView view = figure.GetComponentInChildren<AnimatedPassengerView>();
            Vector3 point = view != null && view.Head != null
                ? view.Head.position
                : figure.transform.position + Vector3.up * 1.6f;
            return PlayerAttention.Sees(camera, point, shift.Cctv.ActiveCctv.ObserveRange);
        }

        void ShowBehindSeat() {
            ClearBehindSeat();
            GameObject model = PickModel();
            Transform bus = shift.Bus != null ? shift.Bus.transform : null;
            if (model == null || bus == null) {
                return;
            }
            behindFigure = new GameObject("SanityBehindSeat");
            behindFigure.transform.SetParent(bus, false);
            behindFigure.transform.localPosition = BehindSeatLocal(bus);
            Camera cabin = CabinCamera();
            Vector3 face = cabin != null ? cabin.transform.position - behindFigure.transform.position : bus.forward;
            face.y = 0f;
            if (face.sqrMagnitude < 0.0001f) {
                face = bus.forward;
            }
            behindFigure.transform.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);
            PlaceModel(behindFigure.transform, model, false, false);
            if (cabin != null) {
                AnimatedPassengerView view = behindFigure.GetComponentInChildren<AnimatedPassengerView>();
                if (view != null) {
                    view.SetLookAt(cabin.transform, 1f);
                    view.SetTell(TellId.HeadTrack, 1f);
                    view.PlayReaction(ReactionId.TurnToCamera);
                }
            }
            behindUntil = Time.time + Mathf.Max(0.5f, behindSeatSeconds);
        }

        // Just behind the seat back, feet on the cabin floor, on the driver's side.
        Vector3 BehindSeatLocal(Transform bus) {
            float floor = shift.Cabin != null
                ? bus.InverseTransformPoint(shift.Cabin.StandPointWorld).y
                : 0.55f;
            DriverSeat seat = shift.Bus.GetComponentInChildren<DriverSeat>(true);
            Vector3 seatLocal = new Vector3(-0.7f, floor, 4.15f);
            float behind = 0.45f;
            if (seat != null) {
                BoxCollider box = seat.GetComponent<BoxCollider>();
                if (box != null) {
                    seatLocal = bus.InverseTransformPoint(seat.transform.TransformPoint(box.center));
                    behind = box.size.z * 0.5f + 0.45f;
                } else {
                    seatLocal = bus.InverseTransformPoint(seat.transform.position);
                }
            }
            return new Vector3(seatLocal.x, floor, seatLocal.z - behind);
        }

        Camera CabinCamera() {
            if (shift.Cctv == null || shift.Cctv.Cameras == null || shift.Cctv.Cameras.Count == 0) {
                return null;
            }
            CctvCamera cabin = shift.Cctv.Cameras[0];
            return cabin != null ? cabin.Camera : null;
        }

        // Standing up, or sanity climbing past 50, also drops a figure that has not appeared yet.
        void DropBehindSeat() {
            behindSpawnAt = 0f;
            ClearBehindSeat();
        }

        void ClearBehindSeat() {
            behindUntil = 0f;
            behindLooked = 0f;
            if (behindFigure != null) {
                Destroy(behindFigure);
                behindFigure = null;
            }
        }

        void TickHeartbeat() {
            if (sanity.Value < heartbeatBelow) {
                IAudioService audio = shift.Game != null ? shift.Game.Audio : null;
                if (audio != null && !audio.IsPlaying(heartbeat)) {
                    heartbeat = audio.Play(SoundIds.SanHeartbeatLoop);
                }
            } else {
                StopHeartbeat();
            }
        }

        void StopHeartbeat() {
            if (heartbeat.IsNone || shift == null || shift.Game == null || shift.Game.Audio == null) {
                heartbeat = SoundHandle.None;
                return;
            }
            shift.Game.Audio.Stop(heartbeat);
            heartbeat = SoundHandle.None;
        }

        void TickCameraFlicker() {
            flickerTimer -= Time.deltaTime;
            if (flickerTimer > 0f || cameraFlickerRunning) {
                return;
            }
            flickerTimer = Next(flickerInterval);
            StartCoroutine(CameraFlickerRoutine());
        }

        IEnumerator CameraFlickerRoutine() {
            cameraFlickerRunning = true;
            CameraShake shake = shift.Shake;
            ScreenFade fade = shift.Fade;
            if (shake != null) {
                shake.SetShake(shakeOwner, flickerAmplitude);
            }
            if (fade != null) {
                fade.Set(0.35f);
            }
            yield return new WaitForSeconds(flickerSeconds);
            // Only clear if we are still the active flicker (leaving CCTV calls StopCameraFlicker)
            if (cameraFlickerRunning) {
                StopCameraFlicker();
            }
        }

        void StopCameraFlicker() {
            cameraFlickerRunning = false;
            if (shift != null && shift.Shake != null) {
                shift.Shake.SetShake(shakeOwner, 0f);
            }
            if (shift != null && shift.Fade != null) {
                shift.Fade.Set(0f);
            }
        }

        void TickCabinFlicker() {
            cabinTimer -= Time.deltaTime;
            if (cabinTimer > 0f || shift.CabinLights == null) {
                return;
            }
            cabinTimer = Next(cabinFlickerGap);
            shift.CabinLights.Flicker(lightOwner, cabinFlickerSeconds);
            if (shift.Game != null && shift.Game.Audio != null) {
                shift.Game.Audio.Play(SoundIds.HalCabinFlicker);
            }
        }

        // A knock on the driver's window or the door window, only under 50 and while rolling with
        // the doors shut. The picture stands outside that pane, and the knock plays there. Looking
        // at it holds for half a second, then the jumpscare plays.
        void TickKnock() {
            if (knockActive) {
                if (knockScareAt > 0f) {
                    if (Time.time >= knockScareAt) {
                        EndKnock();
                        if (shift.Bus != null) {
                            shift.Bus.KnockSpeed(hitSpeedKeep);
                        }
                        if (sanity != null && obstacleSanityHit != 0f) {
                            sanity.Apply(obstacleSanityHit, SanityReason.Scare);
                        }
                        PlayJumpScare();
                    }
                    return;
                }
                if (LookingAtKnock()) {
                    knockScareAt = Time.time + knockScareDelay;
                    return;
                }
                // The figure stays for the whole knock. The sound is what guarantees it is there.
                if (Time.time >= knockLookUntil && !KnockAudible()) {
                    EndKnock();
                }
                return;
            }
            if (!RollingWithDoorsShut()) {
                return;
            }
            knockTimer -= Time.deltaTime;
            if (knockTimer > 0f) {
                return;
            }
            knockTimer = Next(knockInterval);
            knockOnDoor = rng.Next(2) == 0;
            knockActive = true;
            knockLookUntil = Time.time + knockLookSeconds;
            ShowKnockFigure();
            if (knockFigure == null) {
                knockActive = false;
                return;
            }
            if (shift.Game != null && shift.Game.Audio != null) {
                knockSound = shift.Game.Audio.PlayAt(SoundIds.HalWindowKnock, knockFigure.transform.position);
            }
        }

        bool KnockAudible() {
            return shift.Game != null && shift.Game.Audio != null && shift.Game.Audio.IsPlaying(knockSound);
        }

        void EndKnock() {
            knockActive = false;
            knockScareAt = 0f;
            knockSound = SoundHandle.None;
            ClearKnockFigure();
        }

        // A monster stands just outside the glass, face at the pane, looking in.
        void ShowKnockFigure() {
            ClearKnockFigure();
            GameObject model = PickModel();
            if (model == null || shift.Bus == null) {
                return;
            }
            Transform bus = shift.Bus.transform;
            Vector3 eye = EyeLocal(bus);
            Vector3 local;
            if (!PaneBesideDriver(knockOnDoor, eye, out local)) {
                local = knockOnDoor ? new Vector3(1.55f, 1.9f, 4.6f) : new Vector3(-1.55f, 1.9f, 4.6f);
            }
            float outward = local.x - eye.x;
            if (Mathf.Abs(outward) < 0.05f) {
                outward = knockOnDoor ? 1f : -1f;
            }
            outward = Mathf.Sign(outward);
            float paneX = local.x;
            float paneY = local.y;
            knockFigure = new GameObject("SanityKnock");
            knockFigure.transform.SetParent(bus, false);
            // Beside the glass, face turned in. The face is then lifted to the pane so it looks through it.
            knockFigure.transform.localRotation = Quaternion.LookRotation(new Vector3(-outward, 0f, 0f), Vector3.up);
            knockFigure.transform.localPosition = new Vector3(paneX + outward * 0.55f, 0f, local.z);
            PlaceModel(knockFigure.transform, model, true, false);
            PullFaceToGlass(knockFigure.transform, bus, paneX, outward);
            SeatOnGround(knockFigure.transform, bus);
            RaiseFaceToWindow(knockFigure.transform, bus, paneY);
        }

        // The side pane nearest the driver: the driver's window, or the door glass on the other side.
        bool PaneBesideDriver(bool right, Vector3 eye, out Vector3 localCenter) {
            localCenter = default;
            Renderer[] renderers = shift.Bus.GetComponentsInChildren<Renderer>(true);
            Transform bus = shift.Bus.transform;
            float best = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < renderers.Length; i++) {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled) {
                    continue;
                }
                string name = renderer.name;
                if (name.Contains("Front") || name.Contains("Strut")) {
                    continue;
                }
                bool pane = name.Contains("Window_Side") || name.Contains("WindowFrame_Driver") || name.Contains("DoorGlass");
                if (!pane) {
                    continue;
                }
                Vector3 center = bus.InverseTransformPoint(renderer.bounds.center);
                if ((center.x > eye.x) != right) {
                    continue;
                }
                float score = Mathf.Abs(center.z - eye.z) + Mathf.Abs(center.y - eye.y) * 0.15f;
                if (!right && name.Contains("Driver")) {
                    score -= 0.5f;
                }
                if (right && name.Contains("DoorGlass")) {
                    score -= 0.5f;
                }
                if (score < best) {
                    best = score;
                    localCenter = center;
                    found = true;
                }
            }
            return found;
        }

        Vector3 EyeLocal(Transform bus) {
            if (shift.DriverLook != null) {
                return bus.InverseTransformPoint(shift.DriverLook.transform.position);
            }
            return new Vector3(-0.7f, 1.9f, 4.6f);
        }

        void ClearKnockFigure() {
            if (knockFigure != null) {
                Destroy(knockFigure);
                knockFigure = null;
            }
        }

        bool RollingWithDoorsShut() {
            if (shift.Mode != null && shift.Mode.Mode == PlayerMode.OnFoot) {
                return false;
            }
            if (shift.Cctv != null && shift.Cctv.IsViewingCCTV) {
                return false;
            }
            if (shift.Doors != null && !shift.Doors.IsClosed) {
                return false;
            }
            return shift.Death == null || !shift.Death.IsDying;
        }

        bool LookingAtKnock() {
            if (knockFigure == null || shift.Bus == null) {
                return false;
            }
            float yaw = shift.Attention != null ? shift.Attention.DriverYaw
                : (shift.DriverLook != null ? shift.DriverLook.Yaw : 0f);
            Transform bus = shift.Bus.transform;
            Vector3 to = bus.InverseTransformPoint(knockFigure.transform.position) - EyeLocal(bus);
            float target = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            return Mathf.Abs(Mathf.DeltaAngle(yaw, target)) <= knockLookYaw;
        }

        void TickObstacles() {
            PruneObstacles();
            MoveApproaching();
            obstacleTimer -= Time.deltaTime;
            if (obstacleTimer > 0f || obstacles.Count >= maxObstacles) {
                return;
            }
            obstacleTimer = Next(obstacleInterval);
            SpawnObstacle();
        }

        void SpawnObstacle() {
            if (shift.Bus == null || shift.Tracker == null || shift.Tracker.Path == null) {
                return;
            }
            GameObject model = PickModel();
            if (model == null) {
                return;
            }
            bool approaches = rng.NextDouble() < walkerChance;
            float ahead = approaches ? Next(walkerAhead) : obstacleAheadMeters;
            float distance = shift.Tracker.DistanceAlong + ahead;
            RoutePath path = shift.Tracker.Path;
            if (distance > path.TotalLength - 4f || !HasGap(distance)) {
                return;
            }
            float lateral = LaneLateral(distance);

            GameObject root = new GameObject("SanityObstacle");
            SanityObstacle obstacle = root.AddComponent<SanityObstacle>();
            obstacle.Approaches = approaches;
            obstacle.RouteDistance = distance;
            obstacle.Lateral = lateral;
            PlaceOnRoad(obstacle);
            float height = PlaceModel(root.transform, model, false, approaches);

            BoxCollider box = root.AddComponent<BoxCollider>();
            box.isTrigger = true;
            height = Mathf.Max(0.2f, height);
            box.size = new Vector3(0.7f, height, 0.7f);
            box.center = new Vector3(0f, height * 0.5f, 0f);
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            obstacle.Init(shift, OnObstacleHit);
            obstacles.Add(obstacle);
        }

        // The view's root is the standing figure's feet. Drop it so the lowest foot sits on the root,
        // which the caller has already put on the road. A window figure also looks in at the driver.
        float PlaceModel(Transform root, GameObject prefab, bool faceAtWindow, bool walking) {
            GameObject body = Instantiate(prefab, root, false);
            body.name = "Monster";
            body.transform.localPosition = Vector3.zero;
            body.transform.localRotation = Quaternion.identity;
            AnimatedPassengerView view = body.GetComponent<AnimatedPassengerView>();
            if (view != null) {
                view.SetPose(PassengerPose.Standing);
                if (walking) {
                    view.SetLocomotion(WalkPlayback());
                }
                if (faceAtWindow && shift.DriverLook != null) {
                    view.SetLookAt(shift.DriverLook.transform, 1f);
                    view.SetTell(TellId.HeadTrack, 1f);
                    view.PlayReaction(ReactionId.TurnToCamera);
                }
            }
            float feet = LowestFoot(body.transform, root);
            Vector3 at = body.transform.localPosition;
            at.y -= feet;
            body.transform.localPosition = at;
            Transform head = view != null && view.Head != null ? view.Head : FindNamed(body.transform, "spine_006");
            float headY = head != null ? root.InverseTransformPoint(head.position).y : 1.7f;
            return Mathf.Max(0.6f, headY);
        }

        // Under the sprint cutoff, so a figure coming down the road plays its walk.
        float WalkPlayback() {
            return Mathf.Min(Mathf.Max(0.4f, walkerMetresPerSecond), 2.9f);
        }

        // The face ends just outside the pane. The feet stay where they are.
        void PullFaceToGlass(Transform figure, Transform bus, float paneX, float outward) {
            AnimatedPassengerView view = figure.GetComponentInChildren<AnimatedPassengerView>();
            Transform face = view != null && view.Face != null ? view.Face : (view != null ? view.Head : null);
            if (face == null) {
                return;
            }
            float faceX = bus.InverseTransformPoint(face.position).x;
            float goal = paneX + outward * 0.06f;
            Vector3 local = figure.localPosition;
            local.x += goal - faceX;
            figure.localPosition = local;
        }

        // A standing head is below the glass, so the figure looks up at the window. Raise it until the face is level with the pane.
        void RaiseFaceToWindow(Transform figure, Transform bus, float paneY) {
            AnimatedPassengerView view = figure.GetComponentInChildren<AnimatedPassengerView>();
            Transform face = view != null && view.Face != null ? view.Face : (view != null ? view.Head : null);
            if (face == null) {
                return;
            }
            float lift = paneY - bus.InverseTransformPoint(face.position).y;
            if (lift <= 0f) {
                return;
            }
            Vector3 local = figure.localPosition;
            local.y += lift;
            figure.localPosition = local;
        }

        void SeatOnGround(Transform figure, Transform bus) {
            Vector3 local = figure.localPosition;
            Vector3 world = bus.TransformPoint(new Vector3(local.x, 0f, local.z));
            float ground = RoadHeight(world) + spriteLift;
            Vector3 seated = bus.InverseTransformPoint(new Vector3(world.x, ground, world.z));
            local.y = seated.y;
            figure.localPosition = local;
        }

        float LowestFoot(Transform body, Transform space) {
            string[] names = { "toe_L", "toe_R", "foot_L", "foot_R" };
            float lowest = float.PositiveInfinity;
            for (int i = 0; i < names.Length; i++) {
                Transform bone = FindNamed(body, names[i]);
                if (bone == null) {
                    continue;
                }
                lowest = Mathf.Min(lowest, space.InverseTransformPoint(bone.position).y);
            }
            return float.IsPositiveInfinity(lowest) ? 0f : lowest;
        }

        static Transform FindNamed(Transform root, string boneName) {
            Transform[] bones = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < bones.Length; i++) {
                if (bones[i].name == boneName) {
                    return bones[i];
                }
            }
            return null;
        }

        // A monster's true form. The Guest stays out: it has no other model.
        GameObject PickModel() {
            GameRootConfig config = shift.Game != null ? shift.Game.Config : null;
            if (config == null || config.monsters == null) {
                return null;
            }
            int count = 0;
            for (int i = 0; i < config.monsters.Length; i++) {
                if (config.monsters[i] != null && config.monsters[i].artView != null) {
                    count++;
                }
            }
            if (count == 0) {
                return null;
            }
            int pick = rng.Next(count);
            for (int i = 0; i < config.monsters.Length; i++) {
                MonsterDefinition monster = config.monsters[i];
                if (monster == null || monster.artView == null) {
                    continue;
                }
                if (pick == 0) {
                    return monster.artView;
                }
                pick--;
            }
            return null;
        }


        // In the lane the bus is actually driving, kept on the pavement.
        float LaneLateral(float distance) {
            float lateral = shift.Tracker.Lateral;
            RouteDefinition route = shift.Tracker.Route;
            if (route == null) {
                return lateral;
            }
            float half = Mathf.Max(0.4f, route.RoadWidthAt(distance) * 0.5f - 0.8f);
            return Mathf.Clamp(lateral, -half, half);
        }

        bool HasGap(float distance) {
            float gap = Mathf.Max(1f, obstacleSpacing);
            for (int i = 0; i < obstacles.Count; i++) {
                SanityObstacle other = obstacles[i];
                if (other != null && Mathf.Abs(other.RouteDistance - distance) < gap) {
                    return false;
                }
            }
            return true;
        }

        void MoveApproaching() {
            if (shift.Tracker == null || shift.Tracker.Path == null) {
                return;
            }
            float step = Mathf.Max(0f, walkerMetresPerSecond) * Time.deltaTime;
            float gap = Mathf.Max(1f, obstacleSpacing);
            for (int i = 0; i < obstacles.Count; i++) {
                SanityObstacle obstacle = obstacles[i];
                if (obstacle == null || !obstacle.Approaches) {
                    continue;
                }
                float next = obstacle.RouteDistance - step;
                for (int j = 0; j < obstacles.Count; j++) {
                    SanityObstacle other = obstacles[j];
                    if (other == null || other == obstacle) {
                        continue;
                    }
                    float limit = other.RouteDistance + gap;
                    if (other.RouteDistance < obstacle.RouteDistance && next < limit) {
                        next = limit;
                    }
                }
                bool moving = next < obstacle.RouteDistance;
                if (moving) {
                    obstacle.RouteDistance = next;
                    PlaceOnRoad(obstacle);
                }
                AnimatedPassengerView view = obstacle.GetComponentInChildren<AnimatedPassengerView>();
                if (view != null) {
                    view.SetLocomotion(moving ? WalkPlayback() : 0f);
                }
            }
        }

        void PlaceOnRoad(SanityObstacle obstacle) {
            RoutePose pose = shift.Tracker.Path.Evaluate(obstacle.RouteDistance);
            Vector3 pos = pose.Offset(obstacle.Lateral, 0f);
            pos.y = RoadHeight(pos) + spriteLift;
            obstacle.transform.position = pos;
            Rigidbody body = obstacle.GetComponent<Rigidbody>();
            if (body != null) {
                body.position = pos;
            }
        }

        // The asphalt under the lane point. Only the world layer counts: a picture's own collider,
        // or the bus, would walk the sprite up off the road. A wild hit falls back to the path.
        float RoadHeight(Vector3 pos) {
            float pathY = pos.y;
            Vector3 origin = new Vector3(pos.x, pathY + 8f, pos.z);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 20f, Layers.Mask(Layers.World), QueryTriggerInteraction.Ignore)
                    && Mathf.Abs(hit.point.y - pathY) < 2f) {
                return hit.point.y;
            }
            return pathY;
        }

        void OnObstacleHit(SanityObstacle obstacle) {
            if (obstacle == null) {
                return;
            }
            obstacles.Remove(obstacle);
            Destroy(obstacle.gameObject);
            if (shift.Bus != null) {
                shift.Bus.KnockSpeed(hitSpeedKeep);
            }
            if (sanity != null && obstacleSanityHit != 0f) {
                sanity.Apply(obstacleSanityHit, SanityReason.Scare);
            }
            PlayJumpScare();
        }

        // A red flash, then the view swims. The picture stays out in the world.
        void PlayJumpScare() {
            if (shift.Game != null && shift.Game.Audio != null) {
                shift.Game.Audio.Play(SoundIds.ScareStartleSting);
            }
            StartCoroutine(NauseaRoutine());
        }

        IEnumerator NauseaRoutine() {
            ScareOverlayState overlay = shift.ScareOverlay;
            if (overlay != null) {
                overlay.Overlay = null;
                overlay.OverlayScale = 1f;
                overlay.OverlayColor = new Color(0.72f, 0.02f, 0.03f, 1f);
                overlay.OverlayAlpha = 0.82f;
            }
            yield return new WaitForSeconds(0.4f);
            float fade = 0.35f;
            for (float t = 0f; t < fade; t += Time.deltaTime) {
                if (overlay != null) {
                    overlay.OverlayAlpha = Mathf.Lerp(0.82f, 0f, t / fade);
                }
                yield return null;
            }
            if (overlay != null) {
                overlay.OverlayAlpha = 0f;
                overlay.Overlay = null;
                overlay.OverlayColor = Color.white;
                overlay.OverlayScale = 1f;
            }
            if (shift == null || shift.Shake == null) {
                yield break;
            }
            float seconds = Mathf.Max(0.5f, nauseaSeconds);
            for (float t = 0f; t < seconds; t += Time.deltaTime) {
                float ease = 1f;
                if (t > seconds - 1.2f) {
                    ease = Mathf.Clamp01((seconds - t) / 1.2f);
                }
                shift.Shake.SetNausea(ease);
                yield return null;
            }
            if (shift != null && shift.Shake != null) {
                shift.Shake.SetNausea(0f);
            }
        }

        void PruneObstacles() {
            Transform bus = shift.Bus != null ? shift.Bus.transform : null;
            for (int i = obstacles.Count - 1; i >= 0; i--) {
                SanityObstacle obstacle = obstacles[i];
                if (obstacle == null) {
                    obstacles.RemoveAt(i);
                    continue;
                }
                if (bus == null) {
                    continue;
                }
                // Despawn once the bus has driven past
                Vector3 toObstacle = obstacle.transform.position - bus.position;
                if (Vector3.Dot(bus.forward, toObstacle) < -8f) {
                    Destroy(obstacle.gameObject);
                    obstacles.RemoveAt(i);
                }
            }
        }

        void ClearObstacles() {
            for (int i = 0; i < obstacles.Count; i++) {
                if (obstacles[i] != null) {
                    Destroy(obstacles[i].gameObject);
                }
            }
            obstacles.Clear();
        }

        // Schedules a band only when it turns on. Dropping from under 75 to under 50 leaves the
        // sounds, the CCTV flicker and the cabin lights on their existing timers.
        void ApplyBands(SanityTier tier) {
            ApplyFogForTier(tier);
            bool sounds = tier >= SanityTier.T1;
            bool pictures = tier >= SanityTier.T2;
            if (sounds && !under75) {
                soundTimer = Next(soundInterval);
                flickerTimer = Next(flickerInterval);
                cabinTimer = Next(cabinFlickerGap);
            }
            if (!sounds && under75) {
                soundTimer = 9999f;
                flickerTimer = 9999f;
                cabinTimer = 9999f;
                if (shift != null && shift.CabinLights != null) {
                    shift.CabinLights.Stop(lightOwner);
                }
            }
            under75 = sounds;
            if (pictures && !under50) {
                obstacleTimer = Next(obstacleInterval);
                knockTimer = Next(knockInterval);
            }
            if (!pictures && under50) {
                obstacleTimer = 9999f;
                knockTimer = 9999f;
                knockActive = false;
                ClearKnockFigure();
                ClearObstacles();
                DropBehindSeat();
            }
            under50 = pictures;
        }

        void CaptureFog() {
            if (fogCaptured) {
                return;
            }
            baseFogDensity = RenderSettings.fogDensity;
            baseFogColor = RenderSettings.fogColor;
            baseFogMode = RenderSettings.fogMode;
            baseFogEnabled = RenderSettings.fog;
            fogCaptured = true;
        }

        void ApplyFogForTier(SanityTier tier) {
            CaptureFog();
            wantRedFog = tier >= SanityTier.T3;
            // Immediate apply of current blend so entering T3 starts from wherever we were
            ApplyFogBlend();
        }

        void TickFog(float dt) {
            if (!fogCaptured) {
                return;
            }
            float target = wantRedFog ? 1f : 0f;
            float speed = fogFadeSeconds > 0.01f ? 1f / fogFadeSeconds : 1f;
            fogBlend = Mathf.MoveTowards(fogBlend, target, speed * dt);
            ApplyFogBlend();
        }

        void ApplyFogBlend() {
            if (fogBlend <= 0.001f) {
                RestoreFog();
                return;
            }
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            // Never thinner than the night fog, so the red tint cannot open the view out.
            float thick = Mathf.Max(baseFogDensity, fogDensityAtT3);
            RenderSettings.fogDensity = Mathf.Lerp(Mathf.Max(baseFogDensity, 0.012f), thick, fogBlend);
            RenderSettings.fogColor = Color.Lerp(baseFogColor, fogColorAtT3, fogBlend);
            HoldViewRange();
        }

        // The night fog already hides the world past this distance. The cameras stop there too.
        void HoldViewRange() {
            CaptureClips();
            float limit = NightHideDistance();
            ClampFar(shift != null ? shift.DriverCamera : null, driverFarClip, limit);
            ClampFar(shift != null ? shift.OnFootCamera : null, onFootFarClip, limit);
        }

        void CaptureClips() {
            if (clipsCaptured || shift == null) {
                return;
            }
            if (shift.DriverCamera != null) {
                driverFarClip = shift.DriverCamera.farClipPlane;
            }
            if (shift.OnFootCamera != null) {
                onFootFarClip = shift.OnFootCamera.farClipPlane;
            }
            clipsCaptured = true;
        }

        static void ClampFar(Camera camera, float original, float limit) {
            if (camera == null || original <= 1f) {
                return;
            }
            camera.farClipPlane = Mathf.Min(original, limit);
        }

        // Where exponential-squared fog of the night density is already about 95% opaque.
        float NightHideDistance() {
            float density = Mathf.Max(0.004f, baseFogDensity);
            return 2.078f / (density * 1.201122f);
        }

        void RestoreClips() {
            if (!clipsCaptured || shift == null) {
                return;
            }
            if (shift.DriverCamera != null && driverFarClip > 1f) {
                shift.DriverCamera.farClipPlane = driverFarClip;
            }
            if (shift.OnFootCamera != null && onFootFarClip > 1f) {
                shift.OnFootCamera.farClipPlane = onFootFarClip;
            }
        }

        void RestoreFog() {
            if (!fogCaptured) {
                return;
            }
            RenderSettings.fog = baseFogEnabled;
            RenderSettings.fogMode = baseFogMode;
            RenderSettings.fogDensity = baseFogDensity;
            RenderSettings.fogColor = baseFogColor;
            RestoreClips();
        }

        float Next(FloatRange range) {
            float min = range.min;
            float max = range.max;
            if (max < min) {
                float swap = min;
                min = max;
                max = swap;
            }
            if (max <= min) {
                return min;
            }
            return min + (float)rng.NextDouble() * (max - min);
        }
    }
}
