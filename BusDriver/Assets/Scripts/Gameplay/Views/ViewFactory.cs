using System.Collections.Generic;
using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Core.Util;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Passengers;
using UnityEngine;

namespace BusDriver.Gameplay.Views {
    // Creates passenger views from looks (§4.6, §4.14): the look's art view when it has one and
    // UseArt is on, otherwise the generated greybox view coloured from the look. Every view gets a
    // RendererFlicker. Changing a rider's look (the Mimic) recreates its view.
    public sealed class ViewFactory : MonoBehaviour {
        [Tooltip("Generated/Prefabs/Views/View_GreyboxPassenger (PrefabBuilder)")]
        [SerializeField] GreyboxPassengerView greyboxView;

        ShiftServices shift;
        System.Random flickerSeeds;
        readonly Dictionary<string, Outfit> outfits = new Dictionary<string, Outfit>();

        // F2 flips it in development builds (Phase B, T-M10); art views are used whenever assigned
        public bool UseArt { get; set; } = true;
        public GreyboxPassengerView GreyboxPrefab { get { return greyboxView; } }

        // ShiftContext, step 5 of the Init order (§4.5)
        public void Init(ShiftServices services) {
            shift = services;
            flickerSeeds = services.Rng.Get(RngStreams.Mimic);
            DealOutfits();
        }

        // Each look wears one outfit all night, so the Mimic's copy of a look matches its victim
        void DealOutfits() {
            outfits.Clear();
            GameRootConfig config = shift.Game != null ? shift.Game.Config : null;
            if (config == null || config.looks == null) {
                return;
            }
            HumanOutfits wardrobe = null;
            for (int i = 0; i < config.looks.Length && wardrobe == null; i++) {
                AnimatedPassengerView art = ArtOf(config.looks[i]);
                wardrobe = art != null ? art.Wardrobe : null;
            }
            if (wardrobe == null) {
                return;
            }
            Outfit[] dealt = OutfitDealer.Deal(config.looks.Length, wardrobe.skins.Length, wardrobe.shirts.Length,
                wardrobe.pants.Length, shift.Rng.Get(RngStreams.Outfit));
            for (int i = 0; i < config.looks.Length; i++) {
                if (config.looks[i] != null) {
                    outfits[config.looks[i].id] = dealt[i];
                }
            }
        }

        static AnimatedPassengerView ArtOf(PassengerLookDefinition look) {
            return look != null && look.artView != null ? look.artView.GetComponent<AnimatedPassengerView>() : null;
        }

        public PassengerLookDefinition Look(string lookId) {
            GameRootConfig config = shift != null && shift.Game != null ? shift.Game.Config : null;
            return config != null ? config.Look(lookId) : null;
        }

        public PassengerViewBase Create(PassengerLookDefinition look, Transform parent) {
            PassengerViewBase prefab = null;
            if (UseArt && look != null && look.artView != null) {
                prefab = look.artView.GetComponent<PassengerViewBase>();
                if (prefab == null) {
                    Log.Warn(LogCat.Content, $"look '{look.id}' has an art view without a PassengerViewBase; using the greybox");
                }
            }
            PassengerViewBase view;
            if (prefab != null) {
                view = Instantiate(prefab, parent, false);
                AnimatedPassengerView art = view as AnimatedPassengerView;
                if (art != null) {
                    Outfit outfit;
                    outfits.TryGetValue(look.id, out outfit);
                    art.Configure(look, outfit);
                }
            }else {
                GreyboxPassengerView greybox = Instantiate(greyboxView, parent, false);
                greybox.Configure(look);
                view = greybox;
            }
            return Place(view, flickerSeeds != null ? flickerSeeds.Next() : 0);
        }

        static PassengerViewBase Place(PassengerViewBase view, int flickerSeed) {
            view.name = "View";
            view.transform.localPosition = Vector3.zero;
            view.transform.localRotation = Quaternion.identity;
            AttachFlicker(view, flickerSeed);
            return view;
        }

        // Swaps a monster's human view for its true form. Its look id stays. False when it has no
        // true form or art is off; it then keeps the view it has.
        public bool ShowTrueForm(Passenger passenger, MonsterDefinition monster) {
            if (!UseArt || passenger == null || monster == null || monster.artView == null) {
                return false;
            }
            PassengerViewBase prefab = monster.artView.GetComponent<PassengerViewBase>();
            if (prefab == null) {
                Log.Warn(LogCat.Content, $"monster '{monster.id}' has an art view without a PassengerViewBase");
                return false;
            }
            PassengerViewBase view = Place(Instantiate(prefab, passenger.transform, false), 0);
            passenger.AttachView(view, passenger.LookId);
            return true;
        }

        // Replaces the rider's view with one for this look (first dressing, or the Mimic's copy)
        public PassengerViewBase Recreate(Passenger passenger, PassengerLookDefinition look) {
            PassengerViewBase view = Create(look, passenger.transform);
            passenger.AttachView(view, look != null ? look.id : "");
            return view;
        }

        // Also used by builders for view-only figures (the menu diorama)
        public static RendererFlicker AttachFlicker(PassengerViewBase view, int seed) {
            RendererFlicker flicker = view.GetComponent<RendererFlicker>();
            if (flicker == null) {
                flicker = view.gameObject.AddComponent<RendererFlicker>();
            }
            flicker.Init(seed);
            return flicker;
        }
    }
}
