using System.Collections;
using BusDriver.Core.Data;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Input;
using BusDriver.UI.Hud;
using BusDriver.UI.Screens;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XInput;
using UnityEngine.TestTools;

namespace BusDriver.Tests.PlayMode.Flow {
    // The prompts show the buttons of whichever pad was touched last (§4.13)
    public class PromptGlyphTests {
        string saveRoot;
        Gamepad xbox;
        Gamepad dualSense;
        GameServices game;

        [SetUp]
        public void SetUp() {
            saveRoot = FlowTestUtil.NewSaveRoot();
        }

        [TearDown]
        public void TearDown() {
            if (game != null) {
                game.Input.SetFamily(DeviceFamily.KeyboardMouse);
            }
            foreach (Gamepad pad in new[] { xbox, dualSense }) {
                if (pad != null && pad.added) {
                    InputSystem.RemoveDevice(pad);
                }
            }
            FlowTestUtil.DeleteSaveRoot(saveRoot);
        }

        static TMP_Text Text(string name) {
            foreach (TMP_Text text in Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include)) {
                if (text.name == name && text.GetComponentInParent<HudView>(true) != null) {
                    return text;
                }
            }
            return null;
        }

        static TMP_Text SlotsText() {
            foreach (TMP_Text text in Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include)) {
                if (text.text.Contains("dpad_left") && text.GetComponentInParent<HudView>(true) != null) {
                    return text;
                }
            }
            return null;
        }

        static int Sprites(TMP_Text text) {
            text.ForceMeshUpdate();
            int count = 0;
            for (int i = 0; i < text.textInfo.characterCount; i++) {
                if (text.textInfo.characterInfo[i].elementType == TMP_TextElementType.Sprite) {
                    count++;
                }
            }
            return count;
        }

        static void Capture(string name) {
            if (System.Environment.GetEnvironmentVariable("BUSDRIVER_CAPTURE") != "1") {
                return;
            }
            HudView hud = Object.FindAnyObjectByType<HudView>();
            CaptureUtil.CaptureWithCanvas("prompts_" + name, Object.FindAnyObjectByType<ShiftContext>().Shift.Mode.DriverCamera, hud.GetComponentInParent<Canvas>());
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator PromptsFollowThePad() {
            game = FlowTestUtil.Reboot(saveRoot).Services;
            game.Flow.NewRun();
            yield return FlowTestUtil.WaitForDriving(game);
            game.Input.SetFamily(DeviceFamily.KeyboardMouse);
            yield return null;
            ShiftServices shift = Object.FindAnyObjectByType<ShiftContext>().Shift;
            TMP_Text prompt = Text("PromptText");
            TMP_Text hint = Text("ControlsText");
            Assert.IsNotNull(prompt);
            yield return FlowTestUtil.WaitFor(() => prompt.text != "", 10f, "a prompt");
            StringAssert.Contains("E   Leave seat", prompt.text);
            Assert.AreEqual(0, Sprites(prompt), "the keyboard's prompts are text");
            Capture("keyboard");

            xbox = InputSystem.AddDevice<XInputController>();
            dualSense = InputSystem.AddDevice<DualShockGamepad>();
            yield return null;
            InputSystem.QueueStateEvent(xbox, new GamepadState { rightStick = new Vector2(0.5f, 0f) });
            yield return null;
            InputSystem.QueueStateEvent(xbox, new GamepadState());
            yield return null;
            yield return null;
            Assert.AreEqual(DeviceFamily.Xbox, game.Input.ActiveFamily);
            StringAssert.Contains("<sprite name=\"xb_lb\">   Leave seat", prompt.text);
            StringAssert.Contains("<sprite name=\"xb_rb\">   Open doors", prompt.text);
            Assert.AreEqual(2, Sprites(prompt), "both are drawn as icons");
            if (hint != null) {
                Assert.AreEqual(2, Sprites(hint), "brake and camera");
                StringAssert.Contains("<sprite name=\"xb_lt\">  Brake", hint.text);
                StringAssert.Contains("<sprite name=\"xb_y\">  Hold for camera", hint.text);
            }
            Capture("xbox");

            ControlsScreen controls = Object.FindAnyObjectByType<ControlsScreen>(FindObjectsInactive.Include);
            ScreenRouter router = controls.GetComponentInParent<ScreenRouter>(true);
            Assert.IsNotNull(router);
            router.Push(controls);
            yield return null;
            int withIcon = 0;
            foreach (TMP_Text text in controls.GetComponentsInChildren<TMP_Text>()) {
                if (text.text.Contains("<sprite")) {
                    withIcon++;
                    Assert.Greater(Sprites(text), 0, text.text + " isn't drawn as an icon");
                }
            }
            Assert.AreEqual(8, withIcon, "each rebindable row but the keyboard-only handbrake shows the pad's button beside its key");
            if (System.Environment.GetEnvironmentVariable("BUSDRIVER_CAPTURE") == "1") {
                CaptureUtil.CaptureWithCanvas("prompts_controls", shift.Mode.DriverCamera, controls.GetComponentInParent<Canvas>().rootCanvas);
            }
            router.Pop();
            yield return null;

            // A resting second pad changes nothing; touching it does
            Assert.AreEqual(DeviceFamily.Xbox, game.Input.ActiveFamily);
            InputSystem.QueueStateEvent(dualSense, new GamepadState { rightStick = new Vector2(-0.5f, 0f) });
            yield return null;
            InputSystem.QueueStateEvent(dualSense, new GamepadState());
            yield return null;
            yield return null;
            Assert.AreEqual(DeviceFamily.PlayStation, game.Input.ActiveFamily);
            StringAssert.Contains("<sprite name=\"ps_l1\">   Leave seat", prompt.text);
            Assert.AreEqual(2, Sprites(prompt));
            Capture("playstation");

            // The carried items, top left
            for (int i = 0; i < 2; i++) {
                shift.Items.Slots[i] = "coffee";
            }
            game.Input.SetFamily(DeviceFamily.KeyboardMouse);
            game.Input.SetFamily(DeviceFamily.Xbox);
            yield return null;
            TMP_Text slots = SlotsText();
            Assert.IsNotNull(slots, "no item slots text");
            Assert.AreEqual(2, Sprites(slots), slots.text);
            Capture("items");

            game.Input.SetFamily(DeviceFamily.KeyboardMouse);
            yield return null;
            StringAssert.Contains("E   Leave seat", prompt.text);
        }
    }
}
