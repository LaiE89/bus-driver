using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BusDriver.Core.Data;
using BusDriver.Gameplay.Flow;

namespace BusDriver.Gameplay.Bus {
    // Fullscreen camera switching: exactly one camera renders at a time, so checking
    // the cabin hides the road completely while the bus keeps moving.
    public class CCTVSystem : MonoBehaviour {
        [SerializeField] Camera homeCamera;
        [Tooltip("Holding the camera button shows CAM 1; letting go is Home (§2.2). One front cabin camera.")]
        [SerializeField] CctvCamera[] cameras = new CctvCamera[0];

        // -1 is the home (driver) view
        public int ActiveIndex { get; private set; } = -1;
        public bool IsViewingCCTV { get { return ActiveIndex >= 0; } }
        public string ActiveLabel {
            get {
                if (!IsViewingCCTV) {
                    return "";
                }
                return cameras[ActiveIndex].Label;
            }
        }
        // Whichever camera is rendering right now
        public Camera ActiveCamera { get { return IsViewingCCTV ? cameras[ActiveIndex].Camera : homeCamera; } }
        public Camera HomeCamera { get { return homeCamera; } }
        public CctvCamera ActiveCctv { get { return IsViewingCCTV ? cameras[ActiveIndex] : null; } }
        public IReadOnlyList<CctvCamera> Cameras { get { return cameras; } }
        // CCTV cameras plus the home view, one full cycle
        public int ViewCount { get { return cameras.Length + 1; } }
        public event Action<int> OnViewChanged;

        Volume cctvVolume;
        FilmGrain grain;
        GameServices game;
        int homeLocks;
        // The feed is up because the camera button is down, so letting go of it closes the feed
        bool heldOpen;

        // The feed's film grain; the tunnel turns it up to 1.0 (§3.3)
        public float DefaultGrain { get { return 0.8f; } }
        public float GrainIntensity { get { return grain != null ? grain.intensity.value : 0f; } }

        public void SetGrainIntensity(float intensity01) {
            if (grain != null) {
                grain.intensity.Override(Mathf.Clamp01(intensity01));
            }
        }

        public void Init(ShiftServices shift) {
            game = shift.Game;
        }

        void Awake() {
            CreateVolume();
            Apply();
        }

        // Hold to watch: the feed is up only while the camera button is held, and letting go puts the
        // driver's eyes back on the road. Released during a pause, or when the seat is left and the
        // Driving map goes quiet, it closes on the next frame that reads input.
        void Update() {
            if (game == null || game.Pause.IsPaused) {
                return;
            }
            InputAction view = game.Input.Actions.CycleCamera;
            if (view.WasPressedThisFrame() && !IsViewingCCTV) {
                heldOpen = !IsHomeLocked;
                Cycle();
            }else if (heldOpen && !view.IsPressed()) {
                heldOpen = false;
                if (IsViewingCCTV) {
                    game.Audio.Play(SoundIds.CctvSwitch);
                    ShowHome();
                }
            }
        }

        void OnDisable() {
            heldOpen = false;
            ShowHome();
        }

        // Something holds the driver's eyes off the feed (a monster's sprint): the home view comes up
        // and the cycle key does nothing until it lets go. A scare's Show still works.
        public bool IsHomeLocked { get { return homeLocks > 0; } }

        public void LockHome() {
            homeLocks++;
            ShowHome();
        }

        public void UnlockHome() {
            if (homeLocks > 0) {
                homeLocks--;
            }
        }

        public void Cycle() {
            if (IsHomeLocked) {
                return;
            }
            ActiveIndex++;
            if (ActiveIndex >= cameras.Length) {
                ActiveIndex = -1;
            }
            if (game != null) {
                game.Audio.Play(SoundIds.CctvSwitch);
            }
            Apply();
        }

        public void ShowHome() {
            if (ActiveIndex == -1) {
                return;
            }
            ActiveIndex = -1;
            Apply();
        }

        // Straight to a view (−1 = home) without the switch sound: a scare cutting the feed (§2.17)
        public void Show(int index) {
            index = Mathf.Clamp(index, -1, cameras.Length - 1);
            if (index == ActiveIndex) {
                return;
            }
            ActiveIndex = index;
            Apply();
        }

        // For swapping in the on foot camera later
        public void SetHomeCamera(Camera newHomeCamera) {
            if (homeCamera != null) {
                homeCamera.enabled = false;
            }
            homeCamera = newHomeCamera;
            Apply();
        }

        void Apply() {
            if (homeCamera != null) {
                homeCamera.enabled = !IsViewingCCTV;
            }
            for (int i = 0; i < cameras.Length; i++) {
                // Cameras can already be gone when this runs from OnDisable during scene unload
                if (cameras[i] != null && cameras[i].Camera != null) {
                    cameras[i].Camera.enabled = i == ActiveIndex;
                }
            }
            if (cctvVolume != null) {
                cctvVolume.weight = IsViewingCCTV ? 1f : 0f;
            }
            OnViewChanged?.Invoke(ActiveIndex);
        }

        // Built at runtime so there is no profile asset to keep in sync. Only one camera
        // ever renders, so a global volume toggled by weight is enough.
        void CreateVolume() {
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();

            ColorAdjustments color = profile.Add<ColorAdjustments>();
            color.saturation.Override(-100f);
            color.contrast.Override(25f);
            color.postExposure.Override(0.7f);

            grain = profile.Add<FilmGrain>();
            grain.intensity.Override(DefaultGrain);
            grain.response.Override(0.2f);

            Vignette vignette = profile.Add<Vignette>();
            vignette.intensity.Override(0.45f);

            GameObject volumeObject = new GameObject("CCTV Volume");
            volumeObject.transform.SetParent(transform, false);
            cctvVolume = volumeObject.AddComponent<Volume>();
            cctvVolume.isGlobal = true;
            cctvVolume.priority = 10;
            cctvVolume.weight = 0f;
            cctvVolume.profile = profile;
        }
    }
}
