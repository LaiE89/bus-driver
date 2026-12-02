using System;
using System.Collections.Generic;
using BusDriver.Core.Rules;
using NUnit.Framework;

namespace BusDriver.Tests.EditMode.Core {
    public class OutfitDealerTests {
        const int Looks = 12;

        static Outfit[] Deal(int seed) {
            return OutfitDealer.Deal(Looks, 4, 7, 7, new Random(seed));
        }

        // Two riders dressed alike must always mean the Mimic (D34)
        [Test]
        public void NoTwoLooksShareAShirtAndPants() {
            for (int seed = 0; seed < 200; seed++) {
                HashSet<int> pairs = new HashSet<int>();
                foreach (Outfit outfit in Deal(seed)) {
                    Assert.IsTrue(pairs.Add(outfit.Shirt * 100 + outfit.Pants), $"seed {seed} repeats shirt {outfit.Shirt} with pants {outfit.Pants}");
                }
            }
        }

        [Test]
        public void EveryPieceIsInRangeAndWornAboutEquallyOften() {
            int[] shirts = new int[7];
            int[] skins = new int[4];
            foreach (Outfit outfit in Deal(5)) {
                Assert.That(outfit.Pants, Is.InRange(0, 6));
                shirts[outfit.Shirt]++;
                skins[outfit.Skin]++;
            }
            foreach (int count in shirts) {
                Assert.That(count, Is.InRange(1, 2));
            }
            foreach (int count in skins) {
                Assert.That(count, Is.InRange(2, 4));
            }
        }

        [Test]
        public void SameSeedDealsTheSame_OtherSeedsDoNot() {
            CollectionAssert.AreEqual(Deal(42), Deal(42));
            CollectionAssert.AreNotEqual(Deal(42), Deal(43));
        }

        [Test]
        public void AnEmptyWardrobeDoesNotThrow() {
            Assert.AreEqual(3, OutfitDealer.Deal(3, 0, 0, 0, new Random(1)).Length);
        }
    }
}
