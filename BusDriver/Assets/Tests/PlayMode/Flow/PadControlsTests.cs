using System.Collections;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Player;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace BusDriver.Tests.PlayMode.Flow {
    // The pad layout, pressed for real (PlayStation names; every pad is the same): R2 drives,
    // L2 brakes, the stick only steers, X hurries a line along, Triangle is held for the camera,
    // R1 is the doors and L1 leaves the seat.
    public class PadControlsTests {
        string saveRoot;
        Gamepad pad;

        [SetUp]
        public void SetUp() {
            saveRoot = FlowTestUtil.NewSaveRoot();
        }

        [TearDown]
        public void TearDown() {
            if (pad != null && pad.added) {
                InputSystem.RemoveDevice(pad);
            }
            FlowTestUtil.DeleteSaveRoot(saveRoot);
        }

        IEnumerator Hold(GamepadState state) {
            InputSystem.QueueStateEvent(pad, state);
            yield return null;
        }

        IEnumerator Tap(GamepadButton button) {
            yield return Hold(new GamepadState().WithButton(button));
            yield return Hold(new GamepadState());
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator EachButtonDoesItsJob() {
            GameServices game = FlowTestUtil.Reboot(saveRoot).Services;
            game.Flow.NewRun();
            yield return FlowTestUtil.WaitForDriving(game);
            ShiftServices shift = Object.FindAnyObjectByType<ShiftContext>().Shift;
            pad = InputSystem.AddDevice<DualShockGamepad>();
            yield return null;

            // Only the triggers drive; pushing the stick forward does nothing
            yield return Hold(new GamepadState { leftStick = new Vector2(0f, 1f) });
            Assert.AreEqual(0f, game.Input.Actions.Throttle.ReadValue<float>(), 0.001f, "the stick no longer accelerates");
            Assert.AreEqual(0f, game.Input.Actions.Steer.ReadValue<float>(), 0.001f);
            yield return Hold(new GamepadState { leftStick = new Vector2(-1f, 0f) });
            Assert.Less(game.Input.Actions.Steer.ReadValue<float>(), -0.5f, "the stick steers");
            yield return Hold(new GamepadState { rightTrigger = 1f });
            Assert.Greater(game.Input.Actions.Throttle.ReadValue<float>(), 0.5f, "R2 drives");
            yield return Hold(new GamepadState { leftTrigger = 1f });
            Assert.Less(game.Input.Actions.Throttle.ReadValue<float>(), -0.5f, "L2 brakes and reverses");
            yield return Hold(new GamepadState());

            // X finishes a line that's still typing, then sends it away. Left alone, this line
            // types for about 0.7 s and then holds for 1 s; the waits are far shorter than either.
            string line = "This is a long enough line that it is still typing out on the very next frame, surely.";
            shift.Dialogue.Say("Rider", line);
            yield return null;
            Assert.IsTrue(shift.Dialogue.IsTyping);
            yield return Tap(GamepadButton.South);
            yield return FlowTestUtil.WaitFor(() => shift.Dialogue.VisibleText == line, 0.15f, "the first press to show the whole line");
            Assert.IsFalse(shift.Dialogue.IsTyping);
            Assert.IsTrue(shift.Dialogue.IsShowing, "the finished line stays up to be read");
            yield return Tap(GamepadButton.South);
            yield return FlowTestUtil.WaitFor(() => !shift.Dialogue.IsShowing, 0.3f, "the second press to move on");

            // Triangle shows the camera only while it's held
            yield return Hold(new GamepadState().WithButton(GamepadButton.North));
            Assert.IsTrue(shift.Cctv.IsViewingCCTV, "holding Triangle shows the camera");
            yield return Hold(new GamepadState().WithButton(GamepadButton.North));
            Assert.IsTrue(shift.Cctv.IsViewingCCTV, "still held");
            yield return Hold(new GamepadState());
            Assert.IsFalse(shift.Cctv.IsViewingCCTV, "letting go is the driver's view");

            // R1 is the doors
            bool open = shift.Doors.IsOpenWanted;
            yield return Tap(GamepadButton.RightShoulder);
            Assert.AreNotEqual(open, shift.Doors.IsOpenWanted, "R1 toggles the doors");
            yield return Tap(GamepadButton.RightShoulder);
            Assert.AreEqual(open, shift.Doors.IsOpenWanted);

            // Nothing left on Square or Circle in the seat
            yield return Tap(GamepadButton.West);
            yield return Tap(GamepadButton.East);
            Assert.AreEqual(open, shift.Doors.IsOpenWanted);
            Assert.AreEqual(PlayerMode.Driving, shift.Mode.Mode);

            // L1 leaves the seat
            yield return Tap(GamepadButton.LeftShoulder);
            Assert.AreEqual(PlayerMode.OnFoot, shift.Mode.Mode, "L1 leaves the seat");
        }
    }
}
