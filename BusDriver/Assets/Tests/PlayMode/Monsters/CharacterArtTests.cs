using System.Collections;
using System.Collections.Generic;
using System.IO;
using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Gameplay.Bus;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Monsters;
using BusDriver.Gameplay.Passengers;
using BusDriver.Gameplay.Player;
using BusDriver.Gameplay.Shift;
using BusDriver.Gameplay.Views;
using BusDriver.Tests.PlayMode.Flow;
using BusDriver.Tests.PlayMode.Passengers;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace BusDriver.Tests.PlayMode.Monsters {
    // The delivered characters in a real night: humans dressed apart, monsters human until they
    // attack, and the sprint. With BUSDRIVER_CAPTURE=1 pictures land in Logs/smoke/art_*.png; off by
    // default, because rendering that often off screen crashes Unity 6000.6.0f1 in its GPU Resident
    // Drawer (8 runs of 8; without captures none of 8).
    public class CharacterArtTests {
        string saveRoot;

        [SetUp]
        public void SetUp() {
            saveRoot = FlowTestUtil.NewSaveRoot();
        }

        [TearDown]
        public void TearDown() {
            Time.timeScale = 1f;
            FlowTestUtil.DeleteSaveRoot(saveRoot);
        }

        static void Capture(string name, Camera camera) {
            if (System.Environment.GetEnvironmentVariable("BUSDRIVER_CAPTURE") != "1" || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || camera == null) {
                return;
            }
            RenderTexture rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            RenderPipeline.StandardRequest request = new RenderPipeline.StandardRequest { destination = rt };
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            image.Apply();
            RenderTexture.active = previous;
            Directory.CreateDirectory(CaptureUtil.Folder);
            File.WriteAllBytes(Path.Combine(CaptureUtil.Folder, "art_" + name + ".png"), image.EncodeToPNG());
            Object.Destroy(image);
            rt.Release();
        }

        static AnimatedPassengerView Art(Passenger passenger) {
            AnimatedPassengerView view = passenger.View as AnimatedPassengerView;
            Assert.IsNotNull(view, passenger.name + " isn't drawn by the art view");
            return view;
        }

        static bool IsHuman(Passenger passenger) {
            return Art(passenger).Wardrobe != null;
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator Humans_AreDressedApart_AndACopiedLookMatches() {
            ShiftServices[] started = new ShiftServices[1];
            yield return KillSequenceTests.StartNight(saveRoot, started);
            ShiftServices shift = started[0];
            HashSet<int> pairs = new HashSet<int>();
            List<Passenger> riders = new List<Passenger>();
            PassengerLookDefinition[] looks = shift.Game.Config.looks;
            for (int i = 0; i < looks.Length; i++) {
                BusSeat seat = KillSequenceTests.Seat(shift, 1 + i / 2, i % 2 == 0 ? 1 : 2);
                Passenger rider = shift.DebugRiders.SpawnSeated(new RiderSpec { lookId = looks[i].id }, seat);
                riders.Add(rider);
                Outfit outfit = Art(rider).Outfit;
                Assert.IsTrue(pairs.Add(outfit.Shirt * 100 + outfit.Pants), looks[i].id + " is dressed like another look");
            }
            yield return new WaitForSeconds(0.5f);
            Capture("humans_cctv", shift.Cctv.Cameras[0].Camera);
            Camera side = new GameObject("side").AddComponent<Camera>();
            side.enabled = false;
            side.transform.SetParent(shift.Cabin.PassengerRoot, false);
            side.transform.localPosition = new Vector3(0f, 1.9f, 3.6f);
            side.transform.localRotation = Quaternion.Euler(8f, 168f, 0f);
            side.nearClipPlane = 0.05f;
            side.fieldOfView = 75f;
            Capture("humans_aisle", side);
            for (int i = 0; i < riders.Count; i += 2) {
                riders[i].View.SetVisible(false);
            }
            side.transform.localPosition = new Vector3(-0.9f, 1.75f, 0.9f);
            side.transform.localRotation = Quaternion.Euler(14f, 90f, 0f);
            side.fieldOfView = 70f;
            Capture("humans_seat_side", side);

            Outfit worn = Art(riders[3]).Outfit;
            PassengerViewBase copy = shift.Views.Recreate(riders[4], looks[3]);
            Assert.AreEqual(worn, ((AnimatedPassengerView)copy).Outfit, "the Mimic's copy wears its victim's clothes");
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator Gazer_IsHumanUntilItRuns_ThenSprintsAsTheGlitcher() {
            ShiftServices[] started = new ShiftServices[1];
            yield return KillSequenceTests.StartNight(saveRoot, started);
            ShiftServices shift = started[0];
            MonsterBrain brain = KillSequenceTests.SpawnSeated(shift, "gazer", KillSequenceTests.Seat(shift, 9, 1), "look06", requireKillSequence: false);
            GazerRush rush = brain.GetComponent<GazerRush>();
            Assert.IsTrue(IsHuman(brain.Passenger), "it boards looking human");
            Assert.IsFalse(brain.Revealed);
            shift.Cctv.Show(0);
            yield return new WaitForSeconds(0.5f);
            Capture("gazer_before", shift.Cctv.Cameras[0].Camera);
            yield return FlowTestUtil.WaitFor(() => rush.IsRushing, 20f, "the rush");
            Assert.IsTrue(brain.Revealed);
            Assert.IsFalse(IsHuman(brain.Passenger), "it runs as the Glitcher");
            bool sprinted = false;
            int frame = 0;
            float until = Time.time + 0.9f;
            while (Time.time < until && !shift.ScarePlayer.IsPlaying) {
                yield return null;
                AnimatedPassengerView view = Art(brain.Passenger);
                Animator animator = view.GetComponentInChildren<Animator>();
                if (view.IsSprinting && animator.GetCurrentAnimatorStateInfo(0).IsName(AnimatedPassengerView.SprintState)) {
                    sprinted = true;
                }
                if (frame++ % 4 == 0) {
                    Capture("gazer_sprint_" + (frame / 4), shift.Cctv.Cameras[0].Camera);
                }
            }
            Assert.IsTrue(sprinted, "the delivered sprint clip played");
            yield return FlowTestUtil.WaitFor(() => shift.ScarePlayer.IsPlaying, 10f, "the kill scare");
            yield return new WaitForSeconds(0.3f);
            Capture("gazer_kill", shift.Cctv.ActiveCamera);
            Assert.IsFalse(Art(brain.Passenger).IsSprinting, "it stops once it has reached the driver");
            yield return FlowTestUtil.WaitFor(() => shift.Death.IsDying, 15f, "the death");
        }

        // SKM_Bus_00: the cabin floor and the step well, bus-local
        const float CabinFloor = 0.839f;
        const float StepWell = 0.539f;

        // The lowest toe or ankle bone, less the height it has above the sole when standing flat
        static float Sole(Passenger rider, Transform bus) {
            float lowest = float.MaxValue;
            foreach (Transform bone in rider.View.GetComponentsInChildren<Transform>()) {
                if (bone.name.StartsWith("toe_")) {
                    lowest = Mathf.Min(lowest, bus.InverseTransformPoint(bone.position).y - 0.017f);
                }
            }
            return lowest;
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator SeatedRiders_FaceAwayFromTheirBackrest_WithSolesOnTheFloor() {
            ShiftServices[] started = new ShiftServices[1];
            yield return KillSequenceTests.StartNight(saveRoot, started);
            ShiftServices shift = started[0];
            Transform bus = shift.Bus.transform;
            PassengerLookDefinition[] looks = shift.Game.Config.looks;
            List<Passenger> riders = new List<Passenger>();
            List<BusSeat> seats = new List<BusSeat>();
            int benches = 0;
            for (int row = 1; row <= 9; row++) {
                foreach (int column in new[] { 1, 2 }) {
                    BusSeat seat = KillSequenceTests.Seat(shift, row, column);
                    Passenger rider = shift.DebugRiders.SpawnSeated(new RiderSpec { lookId = looks[riders.Count % looks.Length].id }, seat);
                    riders.Add(rider);
                    seats.Add(seat);
                }
            }
            yield return new WaitForSeconds(0.5f);
            for (int i = 0; i < riders.Count; i++) {
                Vector3 facing = bus.InverseTransformDirection(riders[i].transform.forward);
                bool bench = seats[i].Row <= 2 || seats[i].Row == 7 || seats[i].Row == 8;
                // Rows face the windscreen; the wall benches face the aisle, which is at x 0.1
                float side = bus.InverseTransformPoint(seats[i].transform.position).x < 0.1f ? 1f : -1f;
                Vector3 expected = bench ? new Vector3(side, 0f, 0f) : Vector3.forward;
                Assert.Less(Vector3.Angle(facing, expected), 1f, $"R{seats[i].Row} C{seats[i].Column} faces {facing}");
                float sole = Sole(riders[i], bus);
                Assert.That(sole, Is.InRange(CabinFloor - 0.02f, CabinFloor + 0.12f), $"R{seats[i].Row} C{seats[i].Column} sole height");
                if (bench) {
                    benches++;
                }
            }
            Assert.AreEqual(8, benches);
            Camera eye = new GameObject("eye").AddComponent<Camera>();
            eye.enabled = false;
            eye.nearClipPlane = 0.05f;
            eye.fieldOfView = 75f;
            eye.transform.SetParent(bus, false);
            eye.transform.localPosition = new Vector3(0.1f, 2.2f, 4.9f);
            eye.transform.localRotation = Quaternion.Euler(24f, 180f, 0f);
            Capture("benches_front", eye);
            eye.transform.localPosition = new Vector3(0.1f, 2.2f, -1.3f);
            Capture("benches_rear", eye);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator BoardingRider_WalksOnTheStepAndTheFloor_NotThroughThem() {
            ShiftServices[] started = new ShiftServices[1];
            yield return KillSequenceTests.StartNight(saveRoot, started);
            ShiftServices shift = started[0];
            Transform bus = shift.Bus.transform;
            Camera eye = new GameObject("eye").AddComponent<Camera>();
            eye.enabled = false;
            eye.nearClipPlane = 0.05f;
            eye.fieldOfView = 70f;
            Time.timeScale = 3f;
            yield return NightDrive.ArriveAt(Object.FindAnyObjectByType<ShiftContext>(), "farm_gate");
            Time.timeScale = 1f;
            Assert.IsTrue(shift.Doors.TryOpen());
            Passenger first = null;
            yield return FlowTestUtil.WaitFor(() => {
                first = shift.Cabin.PassengerAtDoor ?? first;
                for (int i = 0; first == null && i < shift.Riders.Aboard.Count; i++) {
                    first = shift.Riders.Aboard[i].Passenger;
                }
                foreach (RiderRecord record in shift.Riders.All) {
                    if (first == null && record.Passenger != null && record.Passenger.IsAboard) {
                        first = record.Passenger;
                    }
                }
                return first != null;
            }, 30f, "the first rider on the step");
            float deadline = Time.time + 40f;
            float worst = 0f;
            string where = "";
            float nextShot = 0f;
            int shot = 0;
            while (first.State != PassengerState.Seated && Time.time < deadline) {
                yield return null;
                Vector3 at = bus.InverseTransformPoint(first.transform.position);
                // Wherever a rider is inside the bus, the surface under their root
                if (first.IsAboard && at.x < 1.4f) {
                    float surface = at.x > 1.1f ? StepWell : (at.x < 1.0f ? CabinFloor : Mathf.Min(at.y, CabinFloor));
                    if (at.y - surface < worst) {
                        worst = at.y - surface;
                        where = at.ToString("F3");
                    }
                }
                if (Time.time > nextShot && shot < 4 && first.IsAboard) {
                    nextShot = Time.time + 1.1f;
                    eye.transform.SetParent(bus, false);
                    eye.transform.localPosition = new Vector3(0.1f, 2.3f, at.z - 2.4f);
                    eye.transform.localRotation = Quaternion.LookRotation(new Vector3(at.x, 1.3f, at.z) - eye.transform.localPosition);
                    Capture("walk_" + shot++, eye);
                }
            }
            Assert.AreEqual(PassengerState.Seated, first.State);
            Assert.Greater(worst, -0.06f, "a rider's root was inside the floor at " + where);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator PlayerOnFoot_StandsOnTheSameFloor() {
            ShiftServices[] started = new ShiftServices[1];
            yield return KillSequenceTests.StartNight(saveRoot, started);
            ShiftServices shift = started[0];
            Assert.IsTrue(shift.Mode.TryLeaveSeat());
            yield return new WaitForSeconds(0.6f);
            float feet = shift.Bus.transform.InverseTransformPoint(shift.OnFootCamera.transform.root.position).y;
            Assert.That(feet, Is.InRange(CabinFloor - 0.03f, CabinFloor + 0.1f));
            Capture("on_foot", shift.OnFootCamera);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator EveryMonster_RevealsItsOwnForm() {
            ShiftServices[] started = new ShiftServices[1];
            yield return KillSequenceTests.StartNight(saveRoot, started);
            ShiftServices shift = started[0];
            Time.timeScale = 1f;
            string[] ids = { "gazer", "starer", "mimic", "whisperer" };
            for (int i = 0; i < ids.Length; i++) {
                MonsterBrain brain = KillSequenceTests.SpawnSeated(shift, ids[i], KillSequenceTests.Seat(shift, 3 + i, i % 2 == 0 ? 1 : 2), "look0" + (i + 1), requireKillSequence: false);
                string look = brain.Passenger.LookId;
                Assert.IsTrue(IsHuman(brain.Passenger), ids[i] + " starts human");
                brain.Reveal();
                Assert.IsTrue(brain.Revealed, ids[i]);
                Assert.IsFalse(IsHuman(brain.Passenger), ids[i]);
                Assert.AreEqual(look, brain.Passenger.LookId, "the look id stays");
            }
            MonsterBrain guest = KillSequenceTests.SpawnSeated(shift, "guest", KillSequenceTests.Seat(shift, 2, 1), "look09", requireKillSequence: false);
            guest.Reveal();
            Assert.IsTrue(IsHuman(guest.Passenger), "the Guest has no other form");
            yield return new WaitForSeconds(0.4f);
            Capture("monsters_cctv", shift.Cctv.Cameras[0].Camera);
        }
    }
}
