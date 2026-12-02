using System;
using System.Collections.Generic;
using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Core.Util;
using BusDriver.Gameplay.Bus;
using BusDriver.Gameplay.Economy;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Passengers;
using BusDriver.Gameplay.Player;
using BusDriver.Gameplay.Route;
using UnityEngine;

namespace BusDriver.Gameplay.Shift {
    // The shift states of §2.1. Explicit values, append-only.
    public enum ShiftState : int {
        None = 0, Depot = 1, Intro = 2, Driving = 3, Summary = 4, Dying = 5, GameOver = 6, RunWon = 7
    }

    // The night's state machine (§2.1, §4.6): Depot → Intro → Driving → Summary, or
    // Driving → Dying → GameOver; night 5's Summary leads to RunWon. It owns DriveLock.Scripted (the
    // bus only moves in Driving), decides when pausing is allowed (§4.11) and pushes the input
    // context for its states. DeathDirector moves it to Dying, then to GameOver once the death
    // presenter is done.
    public sealed class ShiftDirector : MonoBehaviour {
        public const int LastNight = 5;

        [Tooltip("How long the intro card holds before the bus is released, in seconds (§2.1) [TUNE]")]
        [SerializeField] float introSeconds = 3f;

        ShiftServices shift;
        GameServices game;
        BusController bus;
        PlayerModeController mode;
        RouteProgress progress;
        float stateTime;
        // Depot, the night-complete screen, and game over are menus: scaled time stays at 0
        bool worldHeld;
        bool endScreenAudio;

        public ShiftState State { get; private set; } = ShiftState.None;
        public float IntroSeconds { get { return introSeconds; } }
        public int NightIndex { get; private set; }
        // Seconds spent in the current state (scaled time)
        public float StateTime { get { return stateTime; } }
        // The completed night, from the moment the Summary opens
        public NightResult Result { get; private set; }
        // Scaled seconds from the intro card to now, or to the Summary once the night is done: the
        // night's length (D43 aims night 1 at about 5 minutes; reported, never enforced)
        public float NightSeconds { get; private set; }
        public bool IsLastNight { get { return NightIndex >= LastNight; } }

        public event Action<ShiftState> OnStateChanged;
        // End stop served and the cabin empty; RunFlow applies the result to the run (§4.4)
        public event Action<NightResult> OnNightCompleted;
        // End stop served but the night net missed the quota; RunFlow wipes the run
        public event Action<NightResult> OnNightFailed;
        // The Summary's Continue on nights 1–4: RunFlow saves and loads the next night
        public event Action OnSummaryConfirmed;
        // The Summary's Continue on night 5: the run is won
        public event Action OnRunWon;

        // ShiftContext, before any other Init: the bus stays locked and pausing stays off until
        // Begin puts the night into its first state
        public void Init(ShiftServices services) {
            shift = services;
            game = services.Game;
            bus = services.Bus;
            mode = services.Mode;
            progress = services.Progress;
            NightIndex = services.Setup.NightIndex;
            bus.SetDriveLock(DriveLock.Scripted, true);
            game.Pause.CanPause = CanPause;
        }

        void OnDestroy() {
            if (progress != null) {
                progress.OnTerminus -= HandleTerminus;
            }
            ReleaseWorld();
            ApplyEndScreenAudio(ShiftState.None);
            // The next scene's root decides again
            if (game != null && game.Pause.CanPause == (Func<bool>)CanPause) {
                game.Pause.CanPause = null;
            }
        }

        // §4.5 step 16, the last Init step. The end stop is watched from here so the riders and the
        // ledger (earlier Init steps) have handled it before the night's result is taken.
        public void Begin() {
            if (State != ShiftState.None) {
                Log.Warn(LogCat.Flow, "ShiftDirector.Begin called twice; ignored");
                return;
            }
            if (progress != null) {
                progress.OnTerminus += HandleTerminus;
            }
            // The depot shop opens before every night, so last night's wallet can be spent
            SetState(ShiftState.Depot);
        }

        // The depot's Start shift (§2.18)
        public void ConfirmDepot() {
            if (State == ShiftState.Depot) {
                SetState(ShiftState.Intro);
            }
        }

        // The Summary's Continue (§2.21). A failed quota night never advances.
        public void ConfirmSummary() {
            if (State != ShiftState.Summary) {
                return;
            }
            if (Result != null && !Result.quotaMet) {
                return;
            }
            if (IsLastNight) {
                SetState(ShiftState.RunWon);
                if (OnRunWon != null) {
                    OnRunWon();
                }
            }else if (OnSummaryConfirmed != null) {
                OnSummaryConfirmed();
            }
        }

        // DeathDirector (T-M4-06): the run is lost; the death presenter plays
        public void EnterDying() {
            if (State == ShiftState.Driving) {
                SetState(ShiftState.Dying);
            }
        }

        // DeathDirector (T-M4-06): the presenter is done
        public void EnterGameOver() {
            if (State == ShiftState.Dying || State == ShiftState.Driving) {
                SetState(ShiftState.GameOver);
            }
        }

        // §4.11: pausing is allowed in Driving (which includes on foot) and Dying. The depot is a
        // menu, like the intro card: Esc does nothing there.
        public bool CanPause() {
            return State == ShiftState.Driving || State == ShiftState.Dying;
        }

        void Update() {
            if (State == ShiftState.None) {
                return;
            }
            stateTime += Time.deltaTime;
            if (State == ShiftState.Intro || State == ShiftState.Driving) {
                NightSeconds += Time.deltaTime;
            }
            if (State == ShiftState.Intro && stateTime >= introSeconds) {
                SetState(ShiftState.Driving);
            }else if (State == ShiftState.Driving) {
                // End stop served earlier while someone was still walking off: finish once empty
                TryFinishNight();
            }
        }

        // The F1 "Win the night" cheat (T-M4-10): jump straight to the Summary
        internal void WinNightForDebug() {
            FinishNight();
        }

        // Doors fully open at the end stop: riders start walking off, monsters included. The night
        // finishes once they have left the bus, including the walk away from the door. A guest
        // still aboard does not walk off.
        void HandleTerminus() {
            TryFinishNight();
        }

        void TryFinishNight() {
            if (State != ShiftState.Driving || progress == null || !progress.TerminusReached) {
                return;
            }
            BusCabin cabin = shift != null ? shift.Cabin : null;
            if (cabin != null && !cabin.IsEmpty) {
                return;
            }
            FinishNight();
        }

        void FinishNight() {
            if (State != ShiftState.Driving) {
                return;
            }
            Result = BuildResult();
            int quota = shift.Night != null ? shift.Night.quotaCents : 0;
            Result.quotaCents = quota;
            Result.quotaMet = quota <= 0 || Result.NetCents >= quota;
            Log.Info(LogCat.Flow, $"night {NightIndex} complete: {Money.FormatDelta(Result.NetCents)}, quota {Money.Format(quota)}, "
                + (Result.quotaMet ? "met" : "FAILED") + $", {Result.stats.ridersDelivered} delivered");
            Log.Info(LogCat.Flow, $"[NIGHT{NightIndex}] duration={NightSeconds:0.0}s");
            if (Result.quotaMet) {
                if (OnNightCompleted != null) {
                    OnNightCompleted(Result);
                }
            }else if (OnNightFailed != null) {
                OnNightFailed(Result);
            }
            SetState(ShiftState.Summary);
        }

        // Everything the Summary shows is here: the ledger totals, each stop's arrival and the counts
        NightResult BuildResult() {
            NightResult result = new NightResult { nightIndex = NightIndex };
            ShiftLedger ledger = shift.Ledger;
            if (ledger != null) {
                result.totals = ledger.Totals.Clone();
                result.walletBeforeCents = ledger.WalletBeforeCents;
                result.spentCents = ledger.SpentCents;
            }else {
                result.walletBeforeCents = shift.Setup.Run.walletCents;
            }
            result.FillMoneyStats();
            result.sanityEnd = shift.Sanity != null ? shift.Sanity.Value : shift.Setup.Run.sanity;
            if (progress != null) {
                IReadOnlyList<StopRecord> stops = progress.Stops;
                for (int i = 0; i < stops.Count; i++) {
                    StopRecord stop = stops[i];
                    if (!stop.InNight) {
                        continue;
                    }
                    result.arrivals.Add(new NightArrival {
                        stopId = stop.StopId,
                        displayName = stop.DisplayName,
                        scheduledGameSeconds = stop.ScheduledGameSeconds,
                        arrivalGameSeconds = stop.ArrivalGameSeconds,
                        rating = stop.Rating,
                    });
                }
            }
            if (shift.Riders != null) {
                IReadOnlyList<RiderRecord> riders = shift.Riders.All;
                for (int i = 0; i < riders.Count; i++) {
                    RiderRecord record = riders[i];
                    switch (record.Status) {
                        case RiderStatus.Delivered:
                            if (!record.IsMonster) {
                                result.stats.ridersDelivered++;
                            }
                            break;
                        case RiderStatus.Kicked:
                            if (record.IsMonster) {
                                result.stats.monstersKicked++;
                            }else {
                                result.stats.innocentsKicked++;
                            }
                            break;
                        case RiderStatus.Died:
                            result.stats.passengersLost++;
                            break;
                    }
                }
            }
            return result;
        }

        void SetState(ShiftState next) {
            if (State == next) {
                return;
            }
            ShiftState previous = State;
            State = next;
            stateTime = 0f;
            if (HoldsWorld(next)) {
                HoldWorld();
            }else if (HoldsWorld(previous)) {
                ReleaseWorld();
            }
            ApplyEndScreenAudio(next);
            // The bus is only released while driving (§2.3)
            bus.SetDriveLock(DriveLock.Scripted, next != ShiftState.Driving);
            ApplyInputContext(next);
            Log.Info(LogCat.Flow, $"shift {previous} -> {next}");
            if (OnStateChanged != null) {
                OnStateChanged(next);
            }
        }

        // The depot shop, the night-complete screen, game over, and the run-won beat
        static bool HoldsWorld(ShiftState state) {
            return state == ShiftState.Depot || state == ShiftState.Summary
                || state == ShiftState.GameOver || state == ShiftState.RunWon;
        }

        void HoldWorld() {
            if (worldHeld) {
                return;
            }
            worldHeld = true;
            Time.timeScale = 0f;
        }

        void ReleaseWorld() {
            if (!worldHeld) {
                return;
            }
            worldHeld = false;
            if (game == null || !game.Pause.IsPaused) {
                Time.timeScale = 1f;
            }
        }

        // The end screens quiet the bus. UI and music (the Game Over stinger) ignore the listener pause.
        void ApplyEndScreenAudio(ShiftState state) {
            bool end = state == ShiftState.Summary || state == ShiftState.GameOver || state == ShiftState.RunWon;
            if (end == endScreenAudio) {
                return;
            }
            endScreenAudio = end;
            if (game != null && game.Pause.IsPaused) {
                return;
            }
            AudioListener.pause = end;
        }

        // §4.10: screens take UI input; driving hands the context to the mode switch's body; the
        // dying presenter only listens for Pause; Game Over is a screen.
        void ApplyInputContext(ShiftState state) {
            switch (state) {
                case ShiftState.Driving:
                    game.Input.SetContext(mode != null && mode.Mode == PlayerMode.OnFoot ? InputContext.OnFoot : InputContext.Driving);
                    break;
                case ShiftState.Dying:
                    game.Input.SetContext(InputContext.Cinematic);
                    break;
                default:
                    game.Input.SetContext(InputContext.Screen);
                    break;
            }
        }
    }
}
