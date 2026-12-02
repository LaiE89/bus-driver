using BusDriver.Gameplay.Bus;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Passengers;
using UnityEngine;

namespace BusDriver.Gameplay.Monsters {
    // A sprint up the aisle, seen by the driver (the Guest and the Mimic; the Gazer's is watched on
    // the camera that set it off): the view goes to the driver's eyes and stays there,
    // and their head turns round to whatever is coming until the kill scare takes over. Nobody sees
    // it leave its seat: while the driver still faces the road it is put at the back of the aisle,
    // already sprinting on the spot, and it starts to cover ground just before it comes into view.
    sealed class RushWatch {
        // In front of the rearmost row, in metres
        const float FromRearRow = 0.5f;
        // It goes anyway after this long, whatever the head is doing
        const float LongestWait = 1f;
        // How far outside the picture still counts as seen
        const float SeenMargin = 0.1f;

        ShiftServices shift;
        Passenger runner;
        float waited;
        bool going;

        public bool IsOn { get { return shift != null; } }
        public bool Going {
            get { return !IsOn || going; }
        }

        public void Begin(ShiftServices services, Passenger rider, float metresPerSecond) {
            if (IsOn || services == null || rider == null) {
                return;
            }
            shift = services;
            runner = rider;
            waited = 0f;
            going = false;
            if (shift.Cctv != null) {
                shift.Cctv.LockHome();
            }
            PutInAisle(metresPerSecond);
            if (shift.DriverLook != null) {
                shift.DriverLook.Watch(runner.Head != null ? runner.Head : runner.transform);
            }
        }

        public void Tick() {
            if (!IsOn || going) {
                return;
            }
            waited += Time.deltaTime;
            going = shift.DriverLook == null || shift.DriverLook.AboutToSeeWatched || waited >= LongestWait;
        }

        // At the back, so that there is a run to see whichever seat it had. A driver already looking
        // over their shoulder at it would see it jump there, so then it starts beside its own seat.
        void PutInAisle(float metresPerSecond) {
            BusCabin cabin = shift.Cabin;
            if (cabin == null || cabin.PassengerRoot == null) {
                return;
            }
            Vector3 aisle = cabin.AisleAtDoorLocal;
            Vector3 driver = cabin.StandPointLocal;
            float z = cabin.PassengerRoot.InverseTransformPoint(runner.transform.position).z;
            if (!Seen()) {
                for (int i = 0; i < cabin.Seats.Count; i++) {
                    z = Mathf.Min(z, cabin.PassengerRoot.InverseTransformPoint(cabin.Seats[i].transform.position).z + FromRearRow);
                }
            }
            runner.RushFrom(new Vector3(aisle.x, aisle.y, z), new Vector3(0f, 0f, driver.z - z), metresPerSecond);
        }

        bool Seen() {
            Camera eyes = shift.Mode != null ? shift.Mode.DriverCamera : null;
            if (eyes == null) {
                return false;
            }
            Vector3 at = eyes.WorldToViewportPoint(runner.Head != null ? runner.Head.position : runner.transform.position);
            return at.z > 0f && at.x > -SeenMargin && at.x < 1f + SeenMargin;
        }

        public void End() {
            if (!IsOn) {
                return;
            }
            if (shift.Cctv != null) {
                shift.Cctv.UnlockHome();
            }
            if (shift.DriverLook != null) {
                shift.DriverLook.StopWatching();
            }
            shift = null;
            runner = null;
        }
    }
}
