using System;
using UnityEngine;

namespace BusDriver.Core.Data {
    // How a kill sequence's telegraph is escaped (§2.14, D31): observed continuously for the
    // seconds (the Starer), unobserved for them (the Mimic), or not at all (the Whisperer never
    // starts one). The threat is then set to resetThreat.
    [Serializable]
    public struct MonsterEscape {
        public EscapeKind kind;
        public float seconds;
        public float resetThreat;

        public MonsterEscape(EscapeKind kind, float seconds, float resetThreat = 60f) {
            this.kind = kind;
            this.seconds = seconds;
            this.resetThreat = resetThreat;
        }
    }

    // The monster's journal page (§2.20): Sighting, Tells and Weakness sections
    [Serializable]
    public sealed class MonsterJournal {
        [Tooltip("The Sighting section's one-line description")]
        public string sightingText = "";
        [Tooltip("The Tells section's bullet list")]
        public string[] tellsText = new string[0];
        [Tooltip("The Weakness section, and the Game Over hint when it kills (§2.21)")]
        public string hint = "";
        [Tooltip("The silhouette icon (IconBuilder, T-M7-06)")]
        public Sprite icon;
    }

    // A monster's ability numbers (§4.8 [SerializeReference]). One subclass per ability; the
    // abilities themselves arrive with their monsters (the Starer T-M4-08, the Whisperer T-M5-06,
    // the Mimic T-M6-02). Data only: nothing writes these during play.
    [Serializable]
    public abstract class MonsterAbilityConfig { }

    // §2.10: silent one-row teleports while unwatched; a hop from the near-front row kills
    [Serializable]
    public sealed class StarerAdvanceConfig : MonsterAbilityConfig {
        [Tooltip("Seconds looking away between each silent seat hop (after grace)")]
        public float advanceIntervalSeconds = 3f;
        [Tooltip("Sitting in this row or closer, the next hop jumpscares and kills (while driving)")]
        public int killFromRow = 2;
        [Tooltip("The head-track turn rate, degrees per second (the MVP StaringMonster number)")]
        public float headTrackDegreesPerSecond = 25f;
        public float headTrackYawLimit = 110f;
        public float headTrackPitchLimit = 35f;
        [Tooltip("The lens scare waits at most this long for the next CCTV cycle after it first turns Aggressive")]
        public float lensScareWindowSeconds = 20f;
    }

    // §2.11: sanity drain per second by stage, and the whisper loop's volume by stage
    [Serializable]
    public sealed class WhispererDrainConfig : MonsterAbilityConfig {
        [Tooltip("Dormant, Unsettled, Aggressive, Lethal — positive = sanity lost per second")]
        public float[] drainPerSecondByStage = { 0.4f, 0.8f, 1.4f, 2.2f };
        [Tooltip("Dormant, Unsettled, Aggressive, Lethal — whisper bed volume. Quiet, then louder at each stage")]
        public float[] whisperVolumeByStage = { 0.08f, 0.22f, 0.5f, 1f };
        [Tooltip("How fast volume eases toward the current stage target, per second")]
        public float whisperVolumeLerpPerSecond = 0.12f;
    }

    // After it sits, a long look through the cabin camera — or a long stare on foot — makes it sprint and kill.
    [Serializable]
    public sealed class GazerRushConfig : MonsterAbilityConfig {
        [Tooltip("Continuous seconds of camera view, or of being stared at on foot, before it runs")]
        public float lookSeconds = 3f;
        [Tooltip("Sprint speed toward the driver, metres per second")]
        public float rushMetresPerSecond = 8f;
        [Tooltip("It kills once it is this close to the driver, metres")]
        public float reachMetres = 0.9f;
    }

    // Talking to it while it sits kills immediately. Reaching the last stop while it sits
    // makes it sprint the aisle. Kicking it off does not.
    [Serializable]
    public sealed class GuestStrikeConfig : MonsterAbilityConfig {
        [Tooltip("Sprint speed toward the driver at the last stop, metres per second")]
        public float rushMetresPerSecond = 8f;
        [Tooltip("It kills once it is this close to the driver, metres")]
        public float reachMetres = 0.9f;
    }

    // It boards and sits. Every interval it takes a seated human's seat and look. The interval
    // pauses on foot and while a camera is up. With nobody left, and after at least one take, it
    // sprints the aisle.
    [Serializable]
    public sealed class MimicCopyConfig : MonsterAbilityConfig {
        [Tooltip("Seconds between takes, while the driver is seated and not on a camera")]
        public float replaceIntervalSeconds = 30f;
        [Tooltip("The threat after a replace")]
        public float threatAfterReplace = 20f;
        [Tooltip("The cabin lights flicker this long on a replace")]
        public float replaceFlickerSeconds = 0.6f;
        [Tooltip("Blink gap at threat 0 and at threat 100, seconds (lerped by threat)")]
        public float flickerGapAtZero = 8f;
        public float flickerGapAtMax = 2f;
        [Tooltip("One blink's length, seconds")]
        public float blinkMin = 0.05f;
        public float blinkMax = 0.1f;
        [Tooltip("The flashlight reveal: focus this long on foot, then MimicReveal for revealSeconds")]
        public float revealFocusSeconds = 0.75f;
        public float revealSeconds = 2f;
    }

    // One monster type (§2.9–§2.12, §4.8). Seeded once from §2 by DataSeeder, then the source of
    // truth (§0.1); nothing writes it during play (§4.1 rule 2). logicPrefab is the one field the
    // builder owns: PrefabBuilder generates the monster's prefab variant and points it here (D98).
    public sealed class MonsterDefinition : ScriptableObject {
        [Tooltip("lower_snake_case: starer, whisperer, mimic")]
        public string id = "";
        [Tooltip("As the Game Over screen names it: \"The Starer\" → THE STARER GOT YOU (§2.21)")]
        public string displayName = "";

        [Header("Threat (§2.9)")]
        [Tooltip("Ordered: the first rule whose condition holds sets the rate for the frame")]
        public ThreatRule[] rules = new ThreatRule[0];
        [Tooltip("Which observer kinds count as watching it (§2.8, D35)")]
        public ObserverKinds observerKinds = ObserverKinds.Cctv | ObserverKinds.Driver | ObserverKinds.OnFoot | ObserverKinds.Mirror;
        [Tooltip("The meter doesn't move for this long after it sits down, seconds")]
        public float graceSeconds = 10f;

        [Header("Seating (§2.6)")]
        public SeatZone seatZonePreference = SeatZone.Any;
        [Tooltip("Tried when the preferred zone is full, before any seat")]
        public SeatZone seatZoneFallback = SeatZone.Any;

        [Header("Kill sequence (§2.14)")]
        public float killTelegraphSeconds = 4f;
        public MonsterEscape escape = new MonsterEscape(EscapeKind.ObserveFor, 1.5f);

        [Header("Scares (§2.10–§2.12b)")]
        [Tooltip("Its monster-tier scare (the Starer's lens scare, …)")]
        public ScareDefinition monsterScare;
        [Tooltip("The kill scare its kill sequence plays before the death (§2.14)")]
        public ScareDefinition killScare;

        [Header("Money (§2.7), cents")]
        public int bountyCents = 500;

        [Header("Ability")]
        [SerializeReference] public MonsterAbilityConfig ability;

        [Header("Journal (§2.20)")]
        public MonsterJournal journal = new MonsterJournal();

        [Header("Art (CharacterArtBuilder)")]
        [Tooltip("The true form it takes when it attacks (a PassengerViewBase at its root). Until then it wears a "
            + "human look. Empty = it stays human. Typed as a GameObject because Core can't see Gameplay's view types (§4.2).")]
        public GameObject artView;
        [Tooltip("Its face in its own scares (ShowScareHead), +Z facing the viewer. Empty = the shared scare head.")]
        public GameObject scareHead;

        [Header("Generated")]
        [Tooltip("Generated/Prefabs/Monsters/Monster_<id>.prefab, written by PrefabBuilder")]
        public GameObject logicPrefab;

        // Whether the monster counts this observer kind as watching it
        public bool Counts(ObserverKinds kinds) {
            return (observerKinds & kinds) != 0;
        }

        public T Ability<T>() where T : MonsterAbilityConfig {
            return ability as T;
        }
    }
}
