using System;
using Android.App;
using Android.Widget;
using Recompiled;

namespace RecompOne.SoTN.Android
{
    /// <summary>
    /// Android front end for MottZilla's integrated randomizer (patches/rando). The desktop
    /// build draws it as an ImGui panel (RandoPanel), which Android never shows; this sheet
    /// exposes the same options and the same rules: options can only be applied at the title
    /// screen of an unrandomized game, and an applied seed is stamped into the save it creates.
    /// </summary>
    internal static class RandomizerMenu
    {
        const uint PresetAddr = 0x8000C000;
        const uint StageAddr = 0x800974A0;
        const byte TitleStage = 0x45;

        /// <summary>Desktop does this in RandoMenu.Register(); it re-applies a seed when a stamped save loads.</summary>
        public static void Register() => SaveLoadManager.Register();

        static byte Preset() => RecompOne.Runtime.Runtime.Mem?.ReadU8(PresetAddr) ?? 0;

        public static string Summary()
        {
            try
            {
                if (RecompOne.Runtime.Runtime.Mem == null) return "Off";
                Randomizer.EnsureSeedLoaded();
                byte preset = Preset();
                if (preset == (byte)PresetId.Integrated) return $"Seed {Randomizer.SeedNumber}";
                if (preset != (byte)PresetId.None) return "External preset";
                return "Off";
            }
            catch { return "Off"; }
        }

        public static void Show(Activity activity, Action back)
        {
            Randomizer.EnsureSeedLoaded();

            var mem = RecompOne.Runtime.Runtime.Mem;
            if (mem == null)
            {
                new MenuSheet(activity, "Randomizer", "The game has not started yet")
                    .Back("Back", back)
                    .Show();
                return;
            }

            byte preset = mem.ReadU8(PresetAddr);
            byte stage = mem.ReadU8(StageAddr);

            if (preset != (byte)PresetId.None && preset != (byte)PresetId.Integrated)
            {
                new MenuSheet(activity, "Randomizer", "This disc was randomized by an external tool")
                    .Back("Back", back)
                    .Show();
                return;
            }

            if (preset == (byte)PresetId.Integrated)
            {
                new MenuSheet(activity, "Randomizer", "Applied to this game")
                    .Section("Current seed")
                    .Item("Seed", Randomizer.SeedNumber.ToString(), () => { })
                    .Item("Items", OnOff(Randomizer.RandomizeItems), () => { })
                    .Item("Enemy drops", OnOff(Randomizer.RandomizeDrops), () => { })
                    .Item("Relics", OnOff(Randomizer.RandomizeRelics), () => { })
                    .Item("Starting gear", OnOff(Randomizer.RandomizeStartingGear), () => { })
                    .Section("To change it")
                    .Item("Return to the title screen and reset", () => { })
                    .Back("Back", back)
                    .Show();
                return;
            }

            bool atTitle = stage == TitleStage;
            void Reopen() => Show(activity, back);

            var sheet = new MenuSheet(activity, "Randomizer",
                    atTitle ? "Apply, then start a NEW game" : "Options can be applied at the title screen only")
                .Section("Shuffle")
                .Toggle("Items", Randomizer.RandomizeItems, v => { Randomizer.RandomizeItems = v; Randomizer.SaveOptions(); })
                .Toggle("Enemy drops", Randomizer.RandomizeDrops, v => { Randomizer.RandomizeDrops = v; Randomizer.SaveOptions(); })
                .Toggle("Relics", Randomizer.RandomizeRelics, v => { Randomizer.RandomizeRelics = v; Randomizer.SaveOptions(); })
                .Toggle("Starting gear", Randomizer.RandomizeStartingGear, v => { Randomizer.RandomizeStartingGear = v; Randomizer.SaveOptions(); })
                .Section("Tweaks")
                .Toggle("Remove Death from the entrance", Randomizer.RemoveDeathFromEntrance, v => { Randomizer.RemoveDeathFromEntrance = v; Randomizer.SaveOptions(); })
                .Toggle("Skip the prologue", Randomizer.SkipPrologue, v => { Randomizer.SkipPrologue = v; Randomizer.SaveOptions(); })
                .Section("Seed")
                .Item("Seed number", Randomizer.SeedNumber.ToString(), () =>
                    MenuSheet.PromptNumber(activity, "Seed number", Randomizer.SeedNumber, 0, int.MaxValue, v =>
                    {
                        Randomizer.SeedNumber = v;
                        Randomizer.SaveOptions();
                        Reopen();
                    }))
                .Item("New random seed", () => { Randomizer.RandomizeSeedNumber(); Reopen(); });

            if (atTitle)
            {
                sheet.Section("Apply").Item("Randomize this game", "Then choose an empty file", () =>
                {
                    if (!(Randomizer.RandomizeItems || Randomizer.RandomizeDrops || Randomizer.RandomizeRelics))
                    {
                        Toast.MakeText(activity, "Turn on items, drops or relics first", ToastLength.Short)?.Show();
                        Reopen();
                        return;
                    }
                    try
                    {
                        Randomizer.RandomizeSeed(notify: false);
                        bool applied = Preset() == (byte)PresetId.Integrated;
                        Toast.MakeText(activity, applied
                                ? $"Randomized with seed {Randomizer.SeedNumber}. Start a new game."
                                : "Could not apply the randomizer", ToastLength.Long)?.Show();
                    }
                    catch (Exception ex)
                    {
                        Toast.MakeText(activity, $"Randomizer failed: {ex.Message}", ToastLength.Long)?.Show();
                    }
                    Reopen();
                });
            }

            sheet.Back("Back", back).Show();
        }

        static string OnOff(bool v) => v ? "On" : "Off";
    }
}
