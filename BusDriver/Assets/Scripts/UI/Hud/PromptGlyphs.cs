using BusDriver.Gameplay.Input;
using TMPro;
using UnityEngine.InputSystem;

namespace BusDriver.UI.Hud {
    // Button glyphs for text (§4.13): the sprite asset TMP falls back to for every text without its
    // own, which InputPromptImport builds. A glyph it doesn't have shows as the button's name.
    public static class PromptGlyphs {
        public static string Key(InputService input, string actionId) {
            return input.GetPromptString(actionId, Has);
        }

        public static string Key(InputService input, InputAction action) {
            return input.GetPromptString(action, input.ActiveFamily, Has);
        }

        // One end of an axis, like the brake trigger of Throttle
        public static string Key(InputService input, InputAction action, string compositePart) {
            return input.GetPromptString(action, input.ActiveFamily, Has, compositePart);
        }

        // Prompt lines one under the other: icons are taller than the words, so they need the room
        public static string Lines(InputService input, string lines) {
            return DeviceFamilies.IsGamepad(input.ActiveFamily) && lines != "" ? "<line-height=150%>" + lines : lines;
        }

        static bool Has(string name) {
            TMP_SpriteAsset glyphs = TMP_Settings.defaultSpriteAsset;
            return glyphs != null && glyphs.GetSpriteIndexFromName(name) >= 0;
        }
    }
}
