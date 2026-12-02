using System;
using System.IO;
using BusDriver.Editor.Build;
using BusDriver.Editor.Builders;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace BusDriver.Tests.EditMode.Builders {
    // T-M1-18: the menu's release options still omit BUSDRIVER_DEV. The F1 overlay and the
    // sanity keys are compiled into every player anyway, so a build matches the editor.
    public class BuildScriptsTests {
        static readonly string[] Scenes = { "Assets/Generated/Scenes/Menu.unity" };

        [Test]
        public void ReleaseBuild_HasNoDevDefineOrDevelopmentFlag() {
            BuildPlayerOptions options = BuildScripts.OptionsFor(BuildTarget.StandaloneOSX, "out", Scenes, false);
            Assert.AreEqual(BuildOptions.None, options.options & BuildOptions.Development);
            Assert.IsFalse(Array.IndexOf(options.extraScriptingDefines ?? new string[0], BuildScripts.DevDefine) >= 0,
                "a release build must not define " + BuildScripts.DevDefine);
        }

        [Test]
        public void DevelopmentBuild_DefinesBusDriverDev() {
            BuildPlayerOptions options = BuildScripts.OptionsFor(BuildTarget.StandaloneOSX, "out", Scenes, true);
            Assert.AreEqual(BuildOptions.Development, options.options & BuildOptions.Development);
            CollectionAssert.Contains(options.extraScriptingDefines, BuildScripts.DevDefine);
        }

        // F1 and the sanity keys are in the player, not compiled out behind BUSDRIVER_DEV
        [Test]
        public void DevKeys_StayInPlayerBuilds() {
            string registry = Source("DebugRegistry.cs");
            StringAssert.Contains("public const bool Enabled = true", registry);
            Assert.IsFalse(registry.Contains("#if UNITY_EDITOR || " + BuildScripts.DevDefine));
            string sanity = Source("SanitySystem.cs");
            StringAssert.Contains("keyboard.f3Key", sanity);
            StringAssert.Contains("keyboard.f4Key", sanity);
            StringAssert.Contains("keyboard.f5Key", sanity);
            Assert.IsFalse(sanity.Contains("#if UNITY_EDITOR || " + BuildScripts.DevDefine));
            string context = Source("ShiftContext.cs");
            StringAssert.Contains("DevCheats.Register", context);
            Assert.IsFalse(context.Contains("#if UNITY_EDITOR || " + BuildScripts.DevDefine));
        }

        static string Source(string fileName) {
            string[] found = Directory.GetFiles("Assets/Scripts", fileName, SearchOption.AllDirectories);
            Assert.AreEqual(1, found.Length, "expected exactly one " + fileName);
            return File.ReadAllText(found[0]);
        }

        [Test]
        public void NightSystems_HasTheOverlay() {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(UIPrefabBuilder.DebugOverlayPath);
            Assert.IsNotNull(prefab, "run Build All: " + UIPrefabBuilder.DebugOverlayPath + " is missing");
            Assert.IsNotNull(prefab.GetComponent<BusDriver.UI.Debug.DebugOverlay>());
        }
    }
}
