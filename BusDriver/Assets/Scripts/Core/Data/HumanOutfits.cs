using UnityEngine;

namespace BusDriver.Core.Data {
    // The materials a human rider is dressed from (BusDriverAssets/Materials/Humans). ViewFactory
    // deals one skin, shirt and pants to each look every night (OutfitDealer).
    public sealed class HumanOutfits : ScriptableObject {
        public Material[] skins = new Material[0];
        public Material[] shirts = new Material[0];
        public Material[] pants = new Material[0];
    }
}
