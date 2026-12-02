using System;
using System.Collections;
using UnityEngine;
using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Core.Util;
using BusDriver.Gameplay.Bus;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Player;
using BusDriver.Gameplay.Views;
using BusDriver.Gameplay.World;

namespace BusDriver.Gameplay.Passengers {
    // Greeting: standing on the step, waiting for the driver to wave them on or turn them away
    public enum PassengerState { Waiting, Boarding, Greeting, Seated, Leaving, Gone }

    // Everyone who rides the bus. A monster is a Passenger plus components (MonsterBrain,
    // ThreatMeter, its ability, §4.1 rule 4), which listen to its events and answer IKickHandler.
    // Virtual hooks remain for monster subclasses / future content.
    // Movement is plain waypoint walking in bus-local space: the bus moves, so no NavMesh,
    // and passengers have no physics.
    // Logic only (§4.14): the root owns Anchor_Head (observation) and the interact collider; the
    // visuals are a PassengerViewBase child that ViewFactory creates at spawn.
    public class Passenger : MonoBehaviour, IInteractable {
        // Anchor_Head's local height, standing and seated (the MVP numbers, §4.14)
        public const float StandingHeadHeight = 1.62f;
        public const float SeatedHeadHeight = 0.94f;

        [Tooltip("Anchor_Head: what observers look at (§2.8)")]
        [SerializeField] Transform anchorHead;
        [SerializeField] Collider interactCollider;
        [SerializeField] float walkSpeed = 1.3f;
        [SerializeField] float turnSpeed = 360f;
        [SerializeField] float exitWalkDistance = 2.5f;
        [Tooltip("How far a rider walks off when the bus misses their stop (§2.4), in metres")]
        [SerializeField] float walkAwayDistance = 8f;
        [SerializeField] float sitTime = 0.4f;
        [SerializeField] string displayName = "Passenger";

        public PassengerState State { get; private set; }
        public BusSeat Seat { get; private set; }
        public BusCabin Cabin { get; private set; }
        public bool IsAboard { get; private set; }
        public bool WasKicked { get; private set; }
        // Rang for their stop: the HUD's STOP REQUESTED line counts these (same as the MVP)
        public bool HasRequestedStop { get; private set; }
        // Set once they leave the cabin list and start the walk away from the bus
        bool departing;
        public string DisplayName { get { return displayName; } }
        // The logic head, for observation linecasts and "is it on camera"
        public Transform Head { get { return anchorHead; } }
        public PassengerViewBase View { get { return view; } }
        // Sat down after boarding, or was placed straight into a seat (a monster's grace starts, §2.9)
        public event Action<Passenger> Seated;
        // The driver kicked them out (the kick went through, and they're about to walk off)
        public event Action<Passenger> Kicked;
        // Seat zone preference (§2.6, §2.9): a monster may prefer a zone, and a second one after it
        public SeatZone PreferredZone { get; private set; } = SeatZone.Any;
        public SeatZone FallbackZone { get; private set; } = SeatZone.Any;
        public string LookId { get; private set; } = "";
        // The night this rider belongs to; null for one placed by hand (tests)
        protected ShiftServices Shift { get; private set; }

        // Standing in the stairwell with the doors held open, waiting on the driver (§2.4)
        public bool AwaitingBoardingDecision {
            get { return State == PassengerState.Greeting && decision == BoardingDecision.Pending; }
        }

        enum BoardingDecision { Pending, Accepted, Refused }

        PassengerViewBase view;
        bool seatedPose;
        BusStop homeStop;
        Vector3 waitPosition;
        Quaternion waitRotation;
        bool abortRequested;
        bool killedAtDoor;
        BoardingDecision decision;

        protected virtual void Awake() {
            State = PassengerState.Waiting;
            SetSeatedPose(false);
            RefreshInteractable();
        }

        void Update() {
            if (State == PassengerState.Gone) {
                return;
            }
            Tick(Time.deltaTime);
            UpdateRide();
        }

        // ------------------------------------------------------------ hooks

        // Which seat to head for: a random free seat, in the preferred zones first (§2.6)
        protected virtual BusSeat ChooseSeat(BusCabin cabin) { return cabin.FindFreeSeat(PreferredZone, FallbackZone); }
        // Through the door and standing in the aisle
        protected virtual void OnBoarded() { }
        protected virtual void OnSeated() { }
        // The driver told this passenger to get off. Return false to refuse.
        protected virtual bool OnKickRequested() { return true; }
        protected virtual void OnLeaving(bool kicked) { }
        // Off the bus
        protected virtual void OnLeft() { }
        // Every frame in every state except Gone
        protected virtual void Tick(float deltaTime) { }
        // Said something because the driver came back for a chat
        protected virtual void OnChatted() { }
        // The driver, on foot, started or stopped looking straight at this passenger
        public virtual void SetFocused(bool focused) { }

        public virtual string Prompt { get { return "Talk"; } }
        public virtual bool CanInteract { get { return State == PassengerState.Seated; } }
        public virtual string AltPrompt { get { return "Kick out"; } }

        public void Interact() {
            Chat();
        }

        public void AltInteract() {
            Kick();
        }

        // ---------------------------------------------------------- dialogue

        // This rider's night record, or null for one placed by hand (tests)
        RiderRecord Record { get { return Shift != null && Shift.Riders != null ? Shift.Riders.For(this) : null; } }

        // A rider with no night behind them says nothing at all, rather than guessing a kind
        void Speak(string line, bool sticky = false) {
            if (Shift != null && Shift.Dialogue != null) {
                Shift.Dialogue.Say(DisplayName, line, sticky);
            }
        }

        // Set the first time a human speaks, then reused so the greeting, the chat and the
        // goodbye all come from the same kind of person.
        int voice = -1;

        DialogueKind Kind(RiderRecord record) {
            return PassengerDialogue.KindFor(record != null ? record.MonsterId : "");
        }

        int VoiceFor(RiderRecord record) {
            if (record != null && record.IsMonster) {
                return -1;
            }
            if (voice < 0) {
                voice = PassengerDialogue.RollVoice(DialogueRng());
            }
            return voice;
        }

        System.Random DialogueRng() {
            return Shift != null && Shift.Rng != null ? Shift.Rng.Get(RngStreams.Dialogue) : null;
        }

        // They only ring once the next stop on the night is theirs (§2.4), and only after the
        // bus has left the stop before it. Serving a stop makes the following one "next" while
        // the door is still in that zone, which used to ring the bell at the kerb.
        void BeginStopWatch() {
            HasRequestedStop = false;
        }

        void UpdateRide() {
            if (State != PassengerState.Seated) {
                return;
            }
            if (StepOffAtEnd()) {
                return;
            }
            if (HasRequestedStop) {
                return;
            }
            RiderRecord record = Record;
            if (record == null || record.IsMonster || string.IsNullOrEmpty(record.DestinationStopId)
                    || Shift == null || Shift.Tracker == null) {
                return;
            }
            if (Shift.Cabin != null && Shift.Cabin.CurrentStop != null) {
                return;
            }
            RouteStop next = Shift.Tracker.NextStop;
            if (next == null || next.stopId != record.DestinationStopId) {
                return;
            }
            HasRequestedStop = true;
            if (Shift.Game != null && Shift.Game.Audio != null) {
                // 2D cabin ding: a 3D one-shot at the world origin is inaudible on the route
                Shift.Game.Audio.Play(SoundIds.BusStopRequest);
            }
        }

        // A monster already aboard when the last stop's doors are open walks off. The guest stays.
        // A sprint in the aisle holds this until the aisle is free again.
        bool StepOffAtEnd() {
            RiderRecord record = Record;
            if (record == null || !record.IsMonster || record.MonsterId == MonsterIds.Guest) {
                return false;
            }
            if (Shift == null || Shift.Progress == null || Shift.Progress.EndStop == null || Cabin == null || Cabin.CurrentStop == null) {
                return false;
            }
            if (Cabin.CurrentStop.StopId != Shift.Progress.EndStop.StopId || Cabin.Doors == null || !Cabin.Doors.OpenedByDriver) {
                return false;
            }
            if (Cabin.MotionHeld) {
                return true;
            }
            Leave();
            return true;
        }

        // Stepping aboard: humans name the stop they want, monsters say whatever they say.
        // Sticky so the box stays up until Accept / Refuse at the door.
        void SayGreeting() {
            RiderRecord record = Record;
            StopRecord destination = record != null && Shift.Progress != null
                ? Shift.Progress.Find(record.DestinationStopId)
                : null;
            Speak(PassengerDialogue.Greeting(Kind(record), destination != null ? destination.DisplayName : "", DialogueRng(), VoiceFor(record)), sticky: true);
            RestoreChatSanity();
        }

        // Stepping off. A rider the bus carried past their stop complains about that instead of
        // reviewing the stop they ended up at (§2.4). Tip / missed-stop refund settle with the line.
        void SayFarewell(bool kicked) {
            RiderRecord record = Record;
            ArrivalRating rating = ArrivalRating.None;
            if (record != null && record.Retargeted) {
                rating = ArrivalRating.Missed;
            }else if (Shift != null && Shift.Progress != null && Cabin != null && Cabin.CurrentStop != null) {
                StopRecord stop = Shift.Progress.Find(Cabin.CurrentStop.StopId);
                rating = stop != null ? stop.Rating : ArrivalRating.None;
            }
            Speak(PassengerDialogue.Farewell(Kind(record), rating, kicked, DialogueRng(), VoiceFor(record)));
            if (!kicked && Cabin != null) {
                Cabin.NotifyDropOff(this);
            }
        }

        // The driver walked back for a chat. While seated, a line already on screen has to finish.
        // On foot, talking to someone cuts that line off and starts the new one immediately.
        // Talking to a human restores a little sanity.
        public bool Chat() {
            if (State != PassengerState.Seated || Shift == null) {
                return false;
            }
            if (ConsumedByChat()) {
                return true;
            }
            if (Shift.Dialogue == null) {
                return false;
            }
            bool onFoot = Shift.Mode != null && Shift.Mode.Mode == PlayerMode.OnFoot;
            if (!onFoot && Shift.Dialogue.IsShowing) {
                return false;
            }
            string line = PassengerDialogue.Seated(Kind(Record), DialogueRng(), VoiceFor(Record));
            if (onFoot) {
                Shift.Dialogue.SayImmediate(DisplayName, line);
            } else {
                Speak(line);
            }
            OnChatted();
            RestoreChatSanity();
            return true;
        }

        // A monster that kills on a conversation takes the talk and says nothing.
        bool ConsumedByChat() {
            IChatHandler[] handlers = GetComponents<IChatHandler>();
            for (int i = 0; i < handlers.Length; i++) {
                if (handlers[i].OnChat(this)) {
                    return true;
                }
            }
            return false;
        }

        // Pulled off the bus without walking out. A stop request is cleared, and the night
        // records them as died. Their seat is free the same frame.
        public void VanishFromBus() {
            if (State == PassengerState.Gone) {
                return;
            }
            StopAllCoroutines();
            HasRequestedStop = false;
            State = PassengerState.Gone;
            IsAboard = false;
            RefreshInteractable();
            if (Seat != null) {
                Seat.Release(this);
                Seat = null;
            }
            if (Shift != null && Shift.Riders != null) {
                RiderRecord record = Shift.Riders.For(this);
                if (record != null && record.Status == RiderStatus.Aboard) {
                    Shift.Riders.SetStatus(record, RiderStatus.Died);
                }
            }
            if (Cabin != null) {
                if (Cabin.Doors != null) {
                    Cabin.Doors.Exit(this);
                    Cabin.Doors.Release(this);
                }
                Cabin.LeaveDoorQueue(this);
                Cabin.LeaveExitQueue(this);
                Cabin.Unregister(this);
                Cabin = null;
            }
            Destroy(gameObject);
        }

        // Humans only. Monsters can talk, and that does not help.
        void RestoreChatSanity() {
            RiderRecord record = Record;
            if (record != null && !record.IsMonster && Shift != null && Shift.Sanity != null && Shift.Balance != null) {
                Shift.Sanity.Apply(Shift.Balance.chatSanityRestore, SanityReason.Chat);
            }
        }

        // Rough visibility test with no occlusion, enough for "am I on camera right now"
        protected bool IsSeenBy(Camera cam) {
            if (cam == null || !cam.enabled || anchorHead == null) {
                return false;
            }
            Vector3 viewport = cam.WorldToViewportPoint(anchorHead.position);
            return viewport.z > 0f && viewport.x > 0f && viewport.x < 1f && viewport.y > 0f && viewport.y < 1f;
        }

        // -------------------------------------------------------------- API

        // From the spawner, before the rider does anything (§4.5)
        public virtual void Bind(ShiftServices shift) {
            Shift = shift;
        }

        public void SetSeatPreference(SeatZone preferred, SeatZone fallback = SeatZone.Any) {
            PreferredZone = preferred;
            FallbackZone = fallback;
        }

        // ViewFactory: the rider's visuals, replacing any previous view (the Mimic changes looks)
        public void AttachView(PassengerViewBase newView, string lookId) {
            if (view != null && view != newView) {
                Destroy(view.gameObject);
            }
            view = newView;
            LookId = lookId ?? "";
            if (view != null) {
                view.SetPose(seatedPose ? PassengerPose.Seated : PassengerPose.Standing);
            }
        }

        // Walk from a stop onto the bus. False when there is no free seat.
        public bool Board(BusCabin cabin, BusStop stop) {
            if (State != PassengerState.Waiting) {
                return false;
            }
            BusSeat seat = ChooseSeat(cabin);
            if (seat == null || !seat.Reserve(this)) {
                return false;
            }
            Cabin = cabin;
            Seat = seat;
            homeStop = stop;
            waitPosition = transform.position;
            waitRotation = transform.rotation;
            abortRequested = false;
            decision = BoardingDecision.Pending;
            State = PassengerState.Boarding;
            StartCoroutine(BoardRoutine());
            return true;
        }

        // The driver waves them aboard. A handler that returns true kills on the step, and the
        // rider never walks to a seat.
        public void AcceptAboard() {
            if (!AwaitingBoardingDecision) {
                return;
            }
            // Cut the greeting short so the next line (or silence) isn't queued behind it
            StopDoorDialogue();
            killedAtDoor = StrikeOnAccept();
            decision = BoardingDecision.Accepted;
        }

        bool StrikeOnAccept() {
            IAcceptHandler[] handlers = GetComponents<IAcceptHandler>();
            for (int i = 0; i < handlers.Length; i++) {
                if (handlers[i].OnAccept(this)) {
                    return true;
                }
            }
            return false;
        }

        // Turned away at the door. No fare and no review: refusing is the driver's call (§2.7).
        public void RefuseAtDoor() {
            if (!AwaitingBoardingDecision) {
                return;
            }
            StopDoorDialogue();
            decision = BoardingDecision.Refused;
        }

        void StopDoorDialogue() {
            if (Shift != null && Shift.Dialogue != null) {
                Shift.Dialogue.Clear();
            }
        }

        // Already riding when the scene starts
        public void PlaceSeated(BusCabin cabin, BusSeat seat) {
            if (!seat.Reserve(this)) {
                return;
            }
            Cabin = cabin;
            Seat = seat;
            IsAboard = true;
            cabin.Register(this);
            transform.SetParent(cabin.PassengerRoot, true);
            transform.localPosition = cabin.SeatLocal(seat);
            transform.localRotation = cabin.SeatLocalRotation(seat);
            SetSeatedPose(true);
            State = PassengerState.Seated;
            BeginStopWatch();
            RefreshInteractable();
            OnBoarded();
            OnSeated();
            RaiseSeated();
        }

        public bool Kick() {
            if (State != PassengerState.Seated || !OnKickRequested() || !KickAllowed()) {
                return false;
            }
            WasKicked = true;
            Cabin.NotifyKicked(this);
            if (Kicked != null) {
                Kicked(this);
            }
            StartCoroutine(LeaveRoutine(true));
            return true;
        }

        // Every IKickHandler on the rider gets a say (§2.13). Kicks are rare, so the lookup may allocate.
        bool KickAllowed() {
            IKickHandler[] handlers = GetComponents<IKickHandler>();
            for (int i = 0; i < handlers.Length; i++) {
                if (!handlers[i].AllowKick(this)) {
                    return false;
                }
            }
            return true;
        }

        // Getting off by choice, same walk as being kicked
        public bool Leave() {
            if (State != PassengerState.Seated) {
                return false;
            }
            // Set before the coroutine runs, so a second check this frame does not start another walk
            State = PassengerState.Leaving;
            StartCoroutine(LeaveRoutine(false));
            return true;
        }

        // The bus missed this rider's stop (§2.4): they give up, walk away from the road and are gone.
        // Only a rider still waiting can.
        public bool WalkAway(Vector3 worldDirection) {
            if (State != PassengerState.Waiting) {
                return false;
            }
            State = PassengerState.Leaving;
            RefreshInteractable();
            worldDirection.y = 0f;
            Vector3 away = transform.position + worldDirection.normalized * walkAwayDistance;
            StartCoroutine(WalkAwayRoutine(away));
            return true;
        }

        IEnumerator WalkAwayRoutine(Vector3 away) {
            yield return WalkWorld(() => away, null);
            State = PassengerState.Gone;
            Destroy(gameObject);
        }

        // Doors are closing. Ignored once aboard.
        public void AbortBoarding() {
            if (State == PassengerState.Boarding && !IsAboard) {
                abortRequested = true;
            }
        }

        public void RefreshInteractable() {
            if (interactCollider != null) {
                // Never a live collider while the bus is driving
                interactCollider.enabled = State == PassengerState.Seated && Cabin != null && Cabin.IsWalkable;
            }
        }

        // --------------------------------------------------------- routines

        IEnumerator BoardRoutine() {
            BusDoors doors = Cabin.Doors;
            Cabin.JoinDoorQueue(this);
            // Shuffle up the kerb in single file. Only the front of the line takes the door, and
            // never while somebody is still on their way off.
            yield return QueueWorld(
                () => Cabin.DoorQueueWorld(this),
                () => Cabin.IsDoorQueueHead(this) && !Cabin.AnyLeaving && doors.TryEnter(this),
                () => abortRequested);
            if (!abortRequested) {
                yield return WalkWorld(() => Cabin.DoorOutsideWorld, () => abortRequested);
            }
            if (abortRequested) {
                Cabin.LeaveDoorQueue(this);
                doors.Exit(this);
                yield return ReturnToStop();
                yield break;
            }

            transform.SetParent(Cabin.PassengerRoot, true);
            IsAboard = true;
            Cabin.Register(this);
            yield return WalkLocal(Cabin.DoorSillLocal);
            yield return WalkLocal(Cabin.DoorStepLocal);
            yield return WalkLocal(Cabin.DoorEdgeLocal);
            yield return WalkLocal(Cabin.AisleAtDoorLocal);

            // Stand in the stairwell, say where they're going and wait for the driver to decide.
            // The hold keeps the bus parked while somebody is still on the step (§2.4).
            State = PassengerState.Greeting;
            decision = BoardingDecision.Pending;
            doors.Hold(this);
            SayGreeting();
            while (decision == BoardingDecision.Pending) {
                FaceDriver();
                yield return null;
            }

            // Decided either way, so the next in line can start walking up. The doorway token
            // still keeps them off the step until this one is out of it.
            Cabin.LeaveDoorQueue(this);
            if (decision == BoardingDecision.Refused) {
                yield return RefusedRoutine(doors);
                yield break;
            }

            // Only now does the fare go in the box: EconomyRules charges on this event (§2.7)
            doors.Release(this);
            doors.Exit(this);
            if (killedAtDoor) {
                yield break;
            }
            OnBoarded();
            Cabin.NotifyBoarded(this);

            yield return WalkLocal(Cabin.SeatAisleLocal(Seat));
            // The view starts sitting down as the slide starts; the logic pose follows when it lands
            if (view != null) {
                view.SetPose(PassengerPose.Seated);
            }
            yield return Slide(Cabin.SeatLocal(Seat), Cabin.SeatLocalRotation(Seat));
            SetSeatedPose(true);
            State = PassengerState.Seated;
            BeginStopWatch();
            RefreshInteractable();
            OnSeated();
            RaiseSeated();
            Cabin.NotifySeated(this);
        }

        void RaiseSeated() {
            if (Seated != null) {
                Seated(this);
            }
        }

        // Turned away on the step: back down it and off into the night. They never counted as
        // aboard, so no fare was charged and they leave no review.
        IEnumerator RefusedRoutine(BusDoors doors) {
            State = PassengerState.Leaving;
            if (Seat != null) {
                Seat.Release(this);
                Seat = null;
            }
            RefreshInteractable();
            if (Shift != null && Shift.Riders != null) {
                Shift.Riders.MarkRefused(this);
            }
            yield return WalkLocal(Cabin.DoorEdgeLocal);
            yield return WalkLocal(Cabin.DoorStepLocal);
            yield return StepOffAndVanish(doors);
        }

        // Turns to look at whoever is driving, so a rider on the step addresses the player
        void FaceDriver() {
            if (Shift == null || Shift.Mode == null || Cabin == null) {
                return;
            }
            Transform space = Cabin.PassengerRoot != null ? Cabin.PassengerRoot : Cabin.transform;
            Vector3 driverLocal = space.InverseTransformPoint(Shift.Mode.PlayerPosition);
            Face(driverLocal - transform.localPosition, true);
        }

        IEnumerator ReturnToStop() {
            Seat.Release(this);
            Seat = null;
            yield return WalkWorld(() => waitPosition, null);
            transform.rotation = waitRotation;
            State = PassengerState.Waiting;
            BusStop stop = homeStop;
            Cabin = null;
            if (stop != null) {
                stop.AddWaiting(this);
            }
        }

        IEnumerator LeaveRoutine(bool kicked) {
            BusDoors doors = Cabin.Doors;
            State = PassengerState.Leaving;
            HasRequestedStop = false;
            RefreshInteractable();
            OnLeaving(kicked);
            // The bus stays put from now until this passenger is off
            doors.Hold(this);
            // Stay in the seat while anyone is still coming through the door: the aisle is one
            // person wide, so the two groups never share it.
            while (Cabin.AnyBoarding) {
                yield return null;
            }
            // Hunting monsters may already have vacated their seat
            Vector3 row = Seat != null
                ? Cabin.SeatAisleLocal(Seat)
                : new Vector3(Cabin.AisleAtDoorLocal.x, transform.localPosition.y, transform.localPosition.z);
            if (Seat != null) {
                Seat.Release(this);
                Seat = null;
            }
            Cabin.JoinExitQueue(this);

            SetSeatedPose(false);
            yield return Slide(Cabin.ExitStepOutLocal(this, row), transform.localRotation);
            // Follow the person in front down the aisle until the doorway is ours
            yield return QueueLocal(
                () => Cabin.ExitQueueLocal(this),
                () => Cabin.IsExitQueueHead(this) && doors.TryEnter(this));
            yield return WalkLocal(Cabin.DoorEdgeLocal);
            yield return WalkLocal(Cabin.DoorStepLocal);
            // They have their say from the step, where the driver can still hear them
            FaceDriver();
            SayFarewell(kicked);
            yield return StepOffAndVanish(doors);
        }

        // Shared tail of every exit, refused or delivered: off the step, clear of the bus, gone
        IEnumerator StepOffAndVanish(BusDoors doors) {
            yield return WalkLocal(Cabin.DoorSillLocal);
            transform.SetParent(null, true);
            yield return WalkWorld(() => Cabin.DoorOutsideWorld, null);

            Vector3 away = transform.position + Cabin.ExitDirection * exitWalkDistance;
            BusCabin cabin = Cabin;
            IsAboard = false;
            // Clear of the doorway, so both queues behind can move up
            doors.Exit(this);
            doors.Release(this);
            cabin.LeaveDoorQueue(this);
            cabin.LeaveExitQueue(this);
            cabin.Unregister(this);
            OnLeft();
            cabin.NotifyLeft(this);
            if (!departing) {
                departing = true;
                cabin.BeginDeparture();
            }

            yield return WalkWorld(() => away, null);
            State = PassengerState.Gone;
            // Nights reload their scenes, so nothing is pooled; kicked riders never come back (D50)
            Destroy(gameObject);
        }

        IEnumerator WalkWorld(Func<Vector3> target, Func<bool> cancel) {
            SetLocomotion(walkSpeed);
            while (cancel == null || !cancel()) {
                if (MotionHeld()) {
                    SetLocomotion(0f);
                    yield return null;
                    continue;
                }
                Vector3 goal = target();
                if ((goal - transform.position).sqrMagnitude < 0.0004f) {
                    break;
                }
                Face(goal - transform.position, false);
                transform.position = Vector3.MoveTowards(transform.position, goal, walkSpeed * Time.deltaTime);
                yield return null;
            }
            SetLocomotion(0f);
        }

        // Standing in a queue: the spot keeps moving as the line shuffles forward, and we only
        // leave once we are standing on it and `claim` succeeds.
        IEnumerator QueueWorld(Func<Vector3> spot, Func<bool> claim, Func<bool> cancel) {
            while (cancel == null || !cancel()) {
                if (MotionHeld()) {
                    SetLocomotion(0f);
                    yield return null;
                    continue;
                }
                Vector3 goal = spot();
                Vector3 offset = goal - transform.position;
                offset.y = 0f;
                if (offset.sqrMagnitude >= 0.0004f) {
                    SetLocomotion(walkSpeed);
                    Face(offset, false);
                    transform.position = Vector3.MoveTowards(transform.position, goal, walkSpeed * Time.deltaTime);
                }else {
                    SetLocomotion(0f);
                    if (claim()) {
                        yield break;
                    }
                }
                yield return null;
            }
            SetLocomotion(0f);
        }

        IEnumerator QueueLocal(Func<Vector3> spot, Func<bool> claim) {
            while (true) {
                if (MotionHeld()) {
                    SetLocomotion(0f);
                    yield return null;
                    continue;
                }
                Vector3 goal = spot();
                Vector3 offset = goal - transform.localPosition;
                offset.y = 0f;
                if (offset.sqrMagnitude >= 0.0004f) {
                    SetLocomotion(walkSpeed);
                    Face(offset, true);
                    transform.localPosition = Vector3.MoveTowards(transform.localPosition, goal, walkSpeed * Time.deltaTime);
                }else {
                    SetLocomotion(0f);
                    if (claim()) {
                        yield break;
                    }
                }
                yield return null;
            }
        }

        // Bus-local, so it stays right even if the bus drives off mid-walk
        IEnumerator WalkLocal(Vector3 goal) {
            SetLocomotion(walkSpeed);
            while ((goal - transform.localPosition).sqrMagnitude >= 0.0004f) {
                if (MotionHeld()) {
                    SetLocomotion(0f);
                    yield return null;
                    continue;
                }
                Face(goal - transform.localPosition, true);
                transform.localPosition = Vector3.MoveTowards(transform.localPosition, goal, walkSpeed * Time.deltaTime);
                yield return null;
            }
            SetLocomotion(0f);
        }

        void SetLocomotion(float metresPerSecond) {
            if (view != null) {
                view.SetLocomotion(metresPerSecond);
            }
        }

        // Sitting down and standing up
        bool MotionHeld() {
            return Cabin != null && Cabin.MotionHeld;
        }

        IEnumerator Slide(Vector3 localGoal, Quaternion localRotation) {
            Vector3 from = transform.localPosition;
            Quaternion fromRotation = transform.localRotation;
            for (float t = 0f; t < 1f;) {
                if (MotionHeld()) {
                    yield return null;
                    continue;
                }
                t += Time.deltaTime / sitTime;
                transform.localPosition = Vector3.Lerp(from, localGoal, t);
                transform.localRotation = Quaternion.Slerp(fromRotation, localRotation, t);
                yield return null;
            }
            transform.localPosition = localGoal;
            transform.localRotation = localRotation;
        }

        void Face(Vector3 direction, bool local) {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) {
                return;
            }
            Quaternion look = Quaternion.LookRotation(direction);
            float step = turnSpeed * Time.deltaTime;
            if (local) {
                transform.localRotation = Quaternion.RotateTowards(transform.localRotation, look, step);
            }else {
                transform.rotation = Quaternion.RotateTowards(transform.rotation, look, step);
            }
        }

        // Seated, the root sits on the cushion; the logic head moves with the pose and the view
        // draws it (§4.14)
        protected void SetSeatedPose(bool seated) {
            seatedPose = seated;
            if (anchorHead != null) {
                anchorHead.localPosition = new Vector3(0f, seated ? SeatedHeadHeight : StandingHeadHeight, 0f);
            }
            if (view != null) {
                view.SetPose(seated ? PassengerPose.Seated : PassengerPose.Standing);
            }
        }

        // A seated monster moving itself (the Starer's silent hop): straight into another free seat,
        // no walk and no FX. False when it isn't sitting aboard or the seat is taken.
        public bool MoveToSeat(BusSeat seat) {
            if (!IsAboard || State != PassengerState.Seated || seat == null || Cabin == null || !seat.Reserve(this)) {
                return false;
            }
            if (Seat != null && Seat != seat) {
                Seat.Release(this);
            }
            Seat = seat;
            transform.localPosition = Cabin.SeatLocal(seat);
            transform.localRotation = Cabin.SeatLocalRotation(seat);
            SetSeatedPose(true);
            RefreshInteractable();
            return true;
        }

        // A seated monster standing up where it is told (a kill-sequence telegraph, §2.14): its seat
        // is freed and it stays kickable (State stays Seated, as it counts as riding)
        public void StandAt(Vector3 cabinLocal, Quaternion localRotation) {
            if (!IsAboard || State != PassengerState.Seated) {
                return;
            }
            VacateSeat();
            transform.localPosition = cabinLocal;
            transform.localRotation = localRotation;
        }

        // Stand up and free the seat so a stalking monster can walk the aisle.
        // A seated monster sprinting out of its seat toward a cabin-local point. The seat frees on the first step.
        public void RushStep(Vector3 cabinLocal, float metresPerSecond) {
            if (!IsAboard || Cabin == null || State != PassengerState.Seated) {
                return;
            }
            if (Seat != null) {
                VacateSeat();
            }
            float step = Mathf.Max(0f, metresPerSecond) * Time.deltaTime;
            Vector3 offset = cabinLocal - transform.localPosition;
            if (offset.sqrMagnitude > 0.0001f) {
                Face(offset, true);
                transform.localPosition = Vector3.MoveTowards(transform.localPosition, cabinLocal, step);
                SetLocomotion(metresPerSecond);
            } else {
                SetLocomotion(0f);
            }
        }

        // Out of the seat and onto a mark in the cabin at once, sprinting on the spot: for when nobody
        // is looking
        public void RushFrom(Vector3 cabinLocal, Vector3 facing, float metresPerSecond) {
            if (!IsAboard || Cabin == null || State != PassengerState.Seated) {
                return;
            }
            if (Seat != null) {
                VacateSeat();
            }
            transform.localPosition = cabinLocal;
            if (facing.sqrMagnitude > 0.0001f) {
                transform.localRotation = Quaternion.LookRotation(facing);
            }
            SetLocomotion(metresPerSecond);
        }

        // A sprint that got where it was going: it stands there while the kill plays
        public void StopRush() {
            SetLocomotion(0f);
        }

        protected void VacateSeat() {
            if (Seat != null) {
                Seat.Release(this);
                Seat = null;
            }
            SetSeatedPose(false);
            RefreshInteractable();
        }

        protected virtual void OnDestroy() {
            if (departing && Cabin != null) {
                Cabin.EndDeparture();
                departing = false;
            }
            if (Seat != null) {
                Seat.Release(this);
            }
            if (Cabin != null) {
                if (Cabin.Doors != null) {
                    Cabin.Doors.Exit(this);
                    Cabin.Doors.Release(this);
                }
                Cabin.LeaveDoorQueue(this);
                Cabin.LeaveExitQueue(this);
                Cabin.Unregister(this);
            }
        }
    }
}
