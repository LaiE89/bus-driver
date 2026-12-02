using System.Collections.Generic;
using System.IO;
using BusDriver.Editor.Art;
using BusDriver.Gameplay.Input;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.InputSystem.XInput;

namespace BusDriver.Tests.EditMode.Input {
    // Pads are recognised by family, and prompts show the buttons the way the pad prints them
    public class DeviceFamilyTests {
        const string AssetPath = "Assets/Input/BusDriver.inputactions";

        static readonly string[] Controls = {
            "buttonSouth", "buttonEast", "buttonWest", "buttonNorth", "leftShoulder", "rightShoulder",
            "leftTrigger", "rightTrigger", "start", "select", "leftStickPress", "rightStickPress",
            "leftStick", "leftStick/x", "leftStick/y", "rightStick", "rightStick/x", "rightStick/y",
            "dpad", "dpad/up", "dpad/down", "dpad/left", "dpad/right",
        };

        InputActionAsset copy;

        [SetUp]
        public void SetUp() {
            copy = InputActionAsset.FromJson(File.ReadAllText(AssetPath));
        }

        [TearDown]
        public void TearDown() {
            copy.Disable();
            Object.DestroyImmediate(copy);
        }

        [Test]
        public void DevicesMapToTheirFamily() {
            InputDevice dualSense = InputSystem.AddDevice<DualSenseGamepadHID>();
            InputDevice xbox = InputSystem.AddDevice<XInputController>();
            InputDevice generic = InputSystem.AddDevice<Gamepad>();
            try {
                Assert.AreEqual(DeviceFamily.PlayStation, DeviceFamilies.Of(dualSense));
                Assert.AreEqual(DeviceFamily.Xbox, DeviceFamilies.Of(xbox));
                Assert.AreEqual(DeviceFamily.Gamepad, DeviceFamilies.Of(generic));
                Assert.AreEqual(DeviceFamily.KeyboardMouse, DeviceFamilies.Of(null));
            }finally {
                InputSystem.RemoveDevice(dualSense);
                InputSystem.RemoveDevice(xbox);
                InputSystem.RemoveDevice(generic);
            }
        }

        [Test]
        public void PadPromptsUseButtonGlyphs() {
            InputService input = new InputService(copy, null);
            System.Predicate<string> all = name => true;
            Assert.AreEqual("<sprite name=\"ps_l1\">", input.GetPromptString(input.Actions.LeaveSeat, DeviceFamily.PlayStation, all));
            Assert.AreEqual("<sprite name=\"ps_l2\"> <sprite name=\"ps_r2\">", input.GetPromptString(input.Actions.Throttle, DeviceFamily.PlayStation, all));
            Assert.AreEqual("<sprite name=\"ps_l2\">", input.GetPromptString(input.Actions.Throttle, DeviceFamily.PlayStation, all, "negative"));
            Assert.AreEqual("<sprite name=\"xb_rb\">", input.GetPromptString(input.Actions.Doors, DeviceFamily.Xbox, all));
            Assert.AreEqual("<sprite name=\"xb_a\">", input.GetPromptString(input.Actions.AcceptRider, DeviceFamily.Gamepad, all));
            Assert.AreEqual("<sprite name=\"ps_circle\">", input.GetPromptString(input.Actions.Kick, DeviceFamily.PlayStation, all));
            // Keyboard stays text; so does an action with no button, and a glyph nobody drew is its name
            Assert.AreEqual("E", input.GetPromptString(input.Actions.LeaveSeat, DeviceFamily.KeyboardMouse, all));
            Assert.AreEqual("F1", input.GetPromptString(input.Actions.DebugOverlay, DeviceFamily.PlayStation, all));
            Assert.AreEqual("L1", input.GetPromptString(input.Actions.LeaveSeat, DeviceFamily.PlayStation, name => false));
            Assert.AreEqual("L1", input.GetPromptString(input.Actions.LeaveSeat, DeviceFamily.PlayStation, null));
        }

        // Every glyph the prompts can ask for has a source image and is in the asset TMP falls back to
        [Test]
        public void EveryButtonHasAGlyph() {
            TMP_SpriteAsset glyphs = TMP_Settings.defaultSpriteAsset;
            Assert.IsNotNull(glyphs, "TMP Settings has no default sprite asset");
            foreach (DeviceFamily family in new[] { DeviceFamily.PlayStation, DeviceFamily.Xbox }) {
                foreach (string control in Controls) {
                    string glyph = DeviceFamilies.GamepadGlyphName("<Gamepad>/" + control, family);
                    Assert.IsNotNull(glyph, control);
                    Assert.IsTrue(File.Exists(InputPromptImport.SourceFolder + "/" + glyph + ".png"), glyph);
                    Assert.GreaterOrEqual(glyphs.GetSpriteIndexFromName(glyph), 0, glyph + " isn't in " + glyphs.name);
                }
            }
            Assert.IsNull(DeviceFamilies.GamepadGlyphName("<Keyboard>/e", DeviceFamily.PlayStation));
        }

        [Test]
        public void GlyphsAreBlackAndWhite() {
            Texture2D atlas = new Texture2D(2, 2);
            atlas.LoadImage(File.ReadAllBytes(InputPromptImport.AtlasPath));
            int black = 0;
            foreach (Color32 pixel in atlas.GetPixels32()) {
                if (pixel.a == 0) {
                    continue;
                }
                Assert.IsTrue(pixel.r == pixel.g && pixel.g == pixel.b, "a coloured pixel: " + pixel);
                if (pixel.a == 255 && pixel.r == 0) {
                    black++;
                }
            }
            Object.DestroyImmediate(atlas);
            Assert.Greater(black, 10000, "the letters are solid black, not holes");
        }

        [Test]
        public void HolesFillBlack_TheOutsideStaysClear() {
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 clear = new Color32(0, 0, 0, 0);
            Color32[] ring = new Color32[25];
            for (int i = 0; i < ring.Length; i++) {
                int x = i % 5;
                int y = i / 5;
                bool edge = x == 0 || y == 0 || x == 4 || y == 4;
                ring[i] = edge || (x == 2 && y == 2) ? clear : white;
            }
            InputPromptImport.FillHoles(ring, 5, 5);
            Assert.AreEqual(new Color32(0, 0, 0, 255), ring[12]);
            Assert.AreEqual(clear, ring[0]);
            Assert.AreEqual(white, ring[6]);
        }
    }
}
