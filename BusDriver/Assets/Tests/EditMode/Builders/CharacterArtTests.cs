using System.Collections.Generic;
using BusDriver.Core.Data;
using BusDriver.Editor.Art;
using BusDriver.Gameplay.Views;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace BusDriver.Tests.EditMode.Builders {
    // The delivered characters are wired in: URP materials, a complete view per character, the
    // human view on every look and a true form on every monster that has one
    public class CharacterArtTests {
        static GameRootConfig Config {
            get { return AssetDatabase.LoadAssetAtPath<GameRootConfig>(GameRootConfig.AssetPath); }
        }

        static IEnumerable<GameObject> Views() {
            yield return AssetDatabase.LoadAssetAtPath<GameObject>(CharacterArtBuilder.HumanViewPath);
            foreach (KeyValuePair<string, string> pair in CharacterArtBuilder.MonsterArt) {
                yield return AssetDatabase.LoadAssetAtPath<GameObject>(CharacterArtBuilder.ViewPath(pair.Value));
            }
        }

        [Test]
        public void DeliveredMaterials_AreUrpLitWithTheirTexture() {
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { CharacterArtBuilder.Delivered + "/Materials" });
            Assert.GreaterOrEqual(guids.Length, 38);
            foreach (string guid in guids) {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                Assert.AreEqual("Universal Render Pipeline/Lit", material.shader.name, AssetDatabase.GUIDToAssetPath(guid));
                Assert.IsNotNull(material.GetTexture("_BaseMap"), AssetDatabase.GUIDToAssetPath(guid) + " lost its texture");
            }
        }

        [Test]
        public void EveryLook_HasTheHumanView_AndTheWardrobeIsFull() {
            GameObject human = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterArtBuilder.HumanViewPath);
            Assert.IsNotNull(human);
            foreach (PassengerLookDefinition look in Config.looks) {
                Assert.AreSame(human, look.artView, look.id);
            }
            HumanOutfits outfits = human.GetComponent<AnimatedPassengerView>().Wardrobe;
            Assert.AreEqual(4, outfits.skins.Length);
            Assert.AreEqual(7, outfits.shirts.Length);
            Assert.AreEqual(7, outfits.pants.Length);
        }

        [Test]
        public void Views_AreSkinnedDressedAndAnimated() {
            foreach (GameObject view in Views()) {
                Assert.IsNotNull(view);
                AnimatedPassengerView art = view.GetComponent<AnimatedPassengerView>();
                Assert.IsNotNull(art, view.name);
                Assert.IsNotNull(art.Head, view.name);
                Assert.IsNotNull(art.Face, view.name);
                SkinnedMeshRenderer[] parts = view.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.GreaterOrEqual(parts.Length, 5, view.name);
                foreach (SkinnedMeshRenderer part in parts) {
                    Assert.IsNotNull(part.sharedMesh, view.name + "/" + part.name);
                    Assert.IsNotNull(part.sharedMaterial, view.name + "/" + part.name);
                    Assert.Greater(part.bones.Length, 50, view.name + "/" + part.name);
                }
                Animator animator = view.GetComponentInChildren<Animator>(true);
                Assert.AreEqual(AnimatorCullingMode.AlwaysAnimate, animator.cullingMode, view.name);
                Assert.IsNotNull(animator.runtimeAnimatorController, view.name);
            }
        }

        // Every bone a clip moves must exist in every character, or it would silently not animate
        [Test]
        public void EveryClip_BindsToEveryCharacter() {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(CharacterArtBuilder.ControllerPath);
            HashSet<string> states = new HashSet<string>();
            foreach (ChildAnimatorState child in controller.layers[0].stateMachine.states) {
                AnimationClip clip = child.state.motion as AnimationClip;
                Assert.IsNotNull(clip, child.state.name);
                states.Add(child.state.name);
                foreach (GameObject view in Views()) {
                    Transform model = view.GetComponentInChildren<Animator>(true).transform;
                    foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip)) {
                        if (binding.path != "Reference") {
                            Assert.IsNotNull(model.Find(binding.path), $"{view.name} has no '{binding.path}' for {clip.name}");
                        }
                    }
                }
            }
            CollectionAssert.IsSupersetOf(states, new[] {
                AnimatedPassengerView.StandState, AnimatedPassengerView.WalkState, AnimatedPassengerView.SprintState,
                AnimatedPassengerView.SitDownState, AnimatedPassengerView.SeatedState,
            });
        }

        [Test]
        public void Monsters_HaveTheirTrueFormAndScareHead() {
            foreach (KeyValuePair<string, string> pair in CharacterArtBuilder.MonsterArt) {
                MonsterDefinition monster = Config.Monster(pair.Key);
                Assert.AreEqual("View_" + pair.Value, monster.artView != null ? monster.artView.name : "", pair.Key);
                Assert.AreEqual("ScareHead_" + pair.Value, monster.scareHead != null ? monster.scareHead.name : "", pair.Key);
                Assert.IsNull(monster.scareHead.GetComponentInChildren<Collider>(true), pair.Key);
            }
            Assert.IsNull(Config.Monster(MonsterIds.Guest).artView, "the Guest passes for human");
        }
    }
}
