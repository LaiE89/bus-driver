using System;
using System.Collections;
using System.Collections.Generic;
using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Gameplay.Views;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace BusDriver.Tests.PlayMode.Views {
    // The art view keeps the greybox's promises: every tell shows, and its motion follows the
    // pose and the speed
    public class AnimatedPassengerViewTests {
        const string ViewPath = "Assets/Art/Characters/Prefabs/View_Human.prefab";

        AnimatedPassengerView view;
        GameObject target;

        [SetUp]
        public void SetUp() {
            Time.timeScale = 1f;
#if UNITY_EDITOR
            GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(ViewPath);
            Assert.IsNotNull(prefab, ViewPath + " is missing; run Tools/Bus Driver/Art/Build Character Art");
            view = UnityEngine.Object.Instantiate(prefab).GetComponent<AnimatedPassengerView>();
#endif
            view.Configure(null, new Outfit(1, 2, 3));
            ViewFactory.AttachFlicker(view, 7);
            view.SetPose(PassengerPose.Standing);
            view.SetTell(TellId.Stillness, 1f);
            target = new GameObject("Look Target");
            target.transform.position = new Vector3(3f, 1.2f, 2f);
        }

        [TearDown]
        public void TearDown() {
            UnityEngine.Object.Destroy(view.gameObject);
            UnityEngine.Object.Destroy(target);
        }

        static IEnumerator Frames(float seconds) {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) {
                yield return null;
            }
        }

        struct Pose {
            public bool Active;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
        }

        List<Pose> Snapshot() {
            List<Pose> poses = new List<Pose>();
            foreach (Transform node in view.GetComponentsInChildren<Transform>(true)) {
                poses.Add(new Pose { Active = node.gameObject.activeInHierarchy, Position = node.localPosition, Rotation = node.localRotation, Scale = node.localScale });
            }
            return poses;
        }

        static bool Differs(List<Pose> a, List<Pose> b) {
            for (int i = 0; i < a.Count; i++) {
                if (a[i].Active != b[i].Active || (a[i].Position - b[i].Position).sqrMagnitude > 1e-8f
                    || Quaternion.Angle(a[i].Rotation, b[i].Rotation) > 0.05f || (a[i].Scale - b[i].Scale).sqrMagnitude > 1e-8f) {
                    return true;
                }
            }
            return false;
        }

        [UnityTest]
        public IEnumerator EveryTell_ChangesSomethingVisible() {
            yield return Frames(0.2f);
            List<string> unchanged = new List<string>();
            foreach (TellId tell in (TellId[])Enum.GetValues(typeof(TellId))) {
                if (tell == TellId.None || tell == TellId.MimicFlicker || tell == TellId.MimicReveal) {
                    continue;
                }
                if (tell == TellId.Stillness) {
                    List<Pose> still = Snapshot();
                    yield return Frames(0.4f);
                    bool movedStill = Differs(still, Snapshot());
                    view.SetTell(TellId.Stillness, 0f);
                    yield return Frames(0.6f);
                    bool movedIdle = Differs(still, Snapshot());
                    view.SetTell(TellId.Stillness, 1f);
                    yield return Frames(0.1f);
                    if (movedStill || !movedIdle) {
                        unchanged.Add($"Stillness (still moved {movedStill}, idle moved {movedIdle})");
                    }
                    continue;
                }
                view.SetLookAt(target.transform, 0f);
                yield return Frames(0.1f);
                List<Pose> before = Snapshot();
                view.SetTell(tell, 1f);
                yield return Frames(tell == TellId.HeadTrack ? 1f : 0.3f);
                if (!Differs(before, Snapshot())) {
                    unchanged.Add(tell.ToString());
                }
                view.SetTell(tell, 0f);
                view.SetLookAt(null, 0f);
                yield return Frames(tell == TellId.HeadTrack ? 4f : 0.1f);
            }
            Assert.IsEmpty(unchanged, "tells with no visible change: " + string.Join(", ", unchanged));
        }

        [UnityTest]
        public IEnumerator HeadTrack_TurnsTheFaceTowardTheTarget_WithoutSpinning() {
            view.SetLookAt(target.transform, 1f);
            yield return Frames(4f);
            Vector3 gaze = view.Face.position - view.Head.position;
            gaze.y = 0f;
            Vector3 to = target.transform.position - view.Head.position;
            to.y = 0f;
            Assert.Less(Vector3.Angle(gaze, to), 12f, "the face should point at the target");
            Quaternion settled = view.Head.rotation;
            yield return Frames(1f);
            Assert.Less(Quaternion.Angle(settled, view.Head.rotation), 2f, "the turn must not accumulate");
        }

        [UnityTest]
        public IEnumerator SprintClip_OnlyPlaysAtSprintSpeed() {
            view.SetLocomotion(1.3f);
            yield return Frames(0.4f);
            Assert.IsFalse(view.IsSprinting);
            Assert.IsTrue(Playing(AnimatedPassengerView.WalkState));
            view.SetLocomotion(8f);
            yield return Frames(0.4f);
            Assert.IsTrue(view.IsSprinting);
            Assert.IsTrue(Playing(AnimatedPassengerView.SprintState));
            view.SetLocomotion(0f);
            yield return Frames(0.5f);
            Assert.IsTrue(Playing(AnimatedPassengerView.StandState));
        }

        bool Playing(string state) {
            return view.GetComponentInChildren<Animator>().GetCurrentAnimatorStateInfo(0).IsName(state);
        }

        // Seated, the pelvis rests on the root (the cushion) and the feet hang below it
        [UnityTest]
        public IEnumerator Seated_SitsOnTheRoot() {
            yield return Frames(0.2f);
            view.SetPose(PassengerPose.Seated);
            yield return Frames(1.2f);
            Assert.IsTrue(Playing(AnimatedPassengerView.SeatedState));
            Transform hips = Find("spine");
            Transform foot = Find("foot_L");
            Assert.That(hips.position.y, Is.InRange(0f, 0.15f), "hips just above the cushion");
            Assert.That(foot.position.y, Is.InRange(-0.6f, -0.3f), "feet on the floor below it");
            Assert.That(view.Head.position.y, Is.InRange(0.6f, 0.85f));
        }

        // As ViewFactory and PlaceSeated do it: attached standing, seated before the first frame
        [UnityTest]
        public IEnumerator PlacedStraightIntoASeat_DoesNotPlaySittingDown() {
            AnimatedPassengerView placed = UnityEngine.Object.Instantiate(view);
            placed.SetTell(TellId.Stillness, 1f);
            placed.SetPose(PassengerPose.Standing);
            placed.SetPose(PassengerPose.Seated);
            yield return null;
            yield return null;
            AnimatorStateInfo now = placed.GetComponentInChildren<Animator>().GetCurrentAnimatorStateInfo(0);
            Assert.IsTrue(now.IsName(AnimatedPassengerView.SeatedState));
            Assert.IsFalse(placed.GetComponentInChildren<Animator>().IsInTransition(0));
            UnityEngine.Object.Destroy(placed.gameObject);
        }

        Transform Find(string name) {
            foreach (Transform node in view.GetComponentsInChildren<Transform>()) {
                if (node.name == name) {
                    return node;
                }
            }
            return null;
        }

        [Test]
        public void Configure_WearsTheOutfit() {
            HumanOutfits wardrobe = view.Wardrobe;
            foreach (SkinnedMeshRenderer part in view.GetComponentsInChildren<SkinnedMeshRenderer>()) {
                Material expected = part.name.Contains("Shirt") ? wardrobe.shirts[2] : part.name.Contains("Pants") ? wardrobe.pants[3] : wardrobe.skins[1];
                Assert.AreSame(expected, part.sharedMaterial, part.name);
            }
        }
    }
}
