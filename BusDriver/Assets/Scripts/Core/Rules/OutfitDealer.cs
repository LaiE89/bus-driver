using System;

namespace BusDriver.Core.Rules {
    // Indices into HumanOutfits
    public readonly struct Outfit {
        public readonly int Skin;
        public readonly int Shirt;
        public readonly int Pants;

        public Outfit(int skin, int shirt, int pants) {
            Skin = skin;
            Shirt = shirt;
            Pants = pants;
        }
    }

    // One outfit per look, random every night. No two looks share a shirt and pants pair while
    // there are enough of them, because two riders dressed alike must always mean the Mimic (D34).
    // Every shirt, pants and skin is used about equally often.
    public static class OutfitDealer {
        public static Outfit[] Deal(int looks, int skins, int shirts, int pants, Random rng) {
            Outfit[] dealt = new Outfit[Math.Max(0, looks)];
            int[] skinOrder = Shuffled(skins, rng);
            int[] shirtOrder = Shuffled(shirts, rng);
            int[] pantsOrder = Shuffled(pants, rng);
            for (int i = 0; i < dealt.Length; i++) {
                int round = shirts > 0 ? i / shirts : 0;
                dealt[i] = new Outfit(Pick(skinOrder, i + round), Pick(shirtOrder, i), Pick(pantsOrder, i + round));
            }
            // Which look gets which outfit is part of the shuffle
            for (int i = dealt.Length - 1; i > 0; i--) {
                int j = rng.Next(i + 1);
                Outfit swap = dealt[i];
                dealt[i] = dealt[j];
                dealt[j] = swap;
            }
            return dealt;
        }

        static int Pick(int[] order, int i) {
            return order.Length > 0 ? order[i % order.Length] : 0;
        }

        static int[] Shuffled(int count, Random rng) {
            int[] order = new int[Math.Max(0, count)];
            for (int i = 0; i < order.Length; i++) {
                int j = rng.Next(i + 1);
                order[i] = order[j];
                order[j] = i;
            }
            return order;
        }
    }
}
